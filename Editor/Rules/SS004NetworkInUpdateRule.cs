using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Rules
{
    public sealed class SS004NetworkInUpdateRule : ISyncRule
    {
        public string RuleId => "SS004";

        private const string IntervalConstName = "SyncSentryMinInterval";
        private const string NextSendFieldName = "_syncSentryNextSendTime";

        private static readonly HashSet<string> FrameLoopMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "Update",
            "LateUpdate",
            "FixedUpdate"
        };

        private static readonly string[] TimerTokens =
        {
            "time", "timer", "interval", "cooldown", "delay", "next", "last", "elapsed", "tick", "rate"
        };

        private static readonly string[] DirtyFlagTokens =
        {
            "dirty", "changed", "pending", "needssync", "needsserialization", "shouldsync", "haschanged"
        };

        public IEnumerable<SyncFinding> Analyze(SourceDocument doc, ClassInfo cls, ProjectTypeIndex index)
        {
            HashSet<string> senderHelpers = BuildNetworkSenderHelpers(cls, index);

            foreach (MethodDeclarationSyntax method in cls.Methods)
            {
                string methodName = method.Identifier.ValueText;
                if (!FrameLoopMethods.Contains(methodName)) continue;

                MethodAnalysis analysis = AnalyzeMethod(method, senderHelpers);
                if (!analysis.HasUnguardedSend) continue;

                FixSafety safety = analysis.IsAmbiguous ? FixSafety.Manual : FixSafety.RequiresApproval;
                string sends = string.Join(", ", analysis.SendCalls);

                string reason = $"Network send ({sends}) called inside {methodName}() without a value-change check or minimum send interval, risking network congestion and bandwidth waste.";
                string suggestedFix = analysis.IsAmbiguous
                    ? "Gate the network call with a value-change check (if (value != lastValue)) or throttle with a minimum interval (e.g. Time.time >= _nextSyncTime)."
                    : "Option 1 (recommended): send only when the value changes. Option 2 (auto-fix): throttle sends with a minimum interval (0.2s) using Time.time >= _syncSentryNextSendTime.";

                yield return new SyncFinding
                {
                    RuleId = RuleId,
                    Severity = FindingSeverity.Warning,
                    Safety = safety,
                    FilePath = doc.FilePath,
                    Line = analysis.FirstLine > 0 ? analysis.FirstLine : method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    ClassName = cls.Name,
                    MemberName = methodName,
                    Reason = reason,
                    SuggestedFix = suggestedFix,
                    DiagnosticKey = $"{RuleId}:{cls.Name}.{methodName}"
                };
            }
        }

        public FixPreview BuildFix(SourceDocument doc, SyncFinding finding, ProjectTypeIndex index)
        {
            if (doc == null || finding == null || finding.Safety == FixSafety.Manual)
            {
                return FixPreview.NoChange(doc?.FilePath ?? string.Empty, doc?.Content ?? string.Empty);
            }

            ClassInfo cls = index.GetClassesInDocument(doc)
                .FirstOrDefault(c => string.Equals(c.Name, finding.ClassName, StringComparison.Ordinal));
            if (cls == null) return FixPreview.NoChange(doc.FilePath, doc.Content);

            MethodDeclarationSyntax targetMethod = cls.Methods
                .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, finding.MemberName, StringComparison.Ordinal));
            if (targetMethod == null || targetMethod.Body == null)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            HashSet<string> senderHelpers = BuildNetworkSenderHelpers(cls, index);
            MethodAnalysis analysis = AnalyzeMethod(targetMethod, senderHelpers);
            if (!analysis.HasUnguardedSend || analysis.IsAmbiguous || analysis.Targets.Count == 0)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            string eol = SyncSyntaxHelper.DetectEol(doc.Content);
            var rewriter = new ThrottleRewriter(targetMethod, analysis.Targets, eol);

            CompilationUnitSyntax root = (CompilationUnitSyntax)doc.Tree.GetRoot();
            ClassDeclarationSyntax updatedClass = (ClassDeclarationSyntax)rewriter.Visit(cls.Declaration);
            updatedClass = EnsureThrottleFields(updatedClass, eol);

            CompilationUnitSyntax updatedRoot = root.ReplaceNode(cls.Declaration, updatedClass);
            updatedRoot = SyncSyntaxHelper.EnsureUsingDirective(updatedRoot, "UnityEngine", eol);

            return FixPreview.FromUpdated(doc.FilePath, doc.Content, updatedRoot.ToFullString());
        }

        private sealed class MethodAnalysis
        {
            public bool HasUnguardedSend;
            public bool IsAmbiguous;
            public int FirstLine;
            public HashSet<string> SendCalls { get; } = new HashSet<string>(StringComparer.Ordinal);
            public List<StatementSyntax> Targets { get; } = new List<StatementSyntax>();
        }

        private static MethodAnalysis AnalyzeMethod(MethodDeclarationSyntax method, HashSet<string> senderHelpers)
        {
            var result = new MethodAnalysis();
            if (method.Body == null)
            {
                if (method.ExpressionBody != null && TryGetSendName(method.ExpressionBody.Expression, senderHelpers, out string call))
                {
                    result.HasUnguardedSend = true;
                    result.IsAmbiguous = true;
                    result.SendCalls.Add(call);
                }
                return result;
            }

            AnalyzeBlock(method.Body, false, senderHelpers, result);
            return result;
        }

        private static bool AnalyzeBlock(BlockSyntax block, bool guardedIn, HashSet<string> senderHelpers, MethodAnalysis result)
        {
            bool guarded = guardedIn;
            foreach (StatementSyntax stmt in block.Statements)
            {
                guarded = AnalyzeStatement(stmt, guarded, senderHelpers, result);
            }
            return guarded;
        }

        private static bool AnalyzeStatement(StatementSyntax stmt, bool guardedIn, HashSet<string> senderHelpers, MethodAnalysis result)
        {
            if (stmt is BlockSyntax block)
            {
                return AnalyzeBlock(block, guardedIn, senderHelpers, result);
            }

            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                if (!guardedIn && TryGetSendName(exprStmt.Expression, senderHelpers, out string callName))
                {
                    RecordTarget(exprStmt, callName, false, result);
                }
                return guardedIn;
            }

            if (stmt is IfStatementSyntax ifStmt)
            {
                bool condGuards = IsValidRateOrChangeGuard(ifStmt.Condition);
                bool thenGuarded = guardedIn || condGuards;

                AnalyzeStatement(ifStmt.Statement, thenGuarded, senderHelpers, result);
                if (ifStmt.Else != null)
                {
                    AnalyzeStatement(ifStmt.Else.Statement, guardedIn, senderHelpers, result);
                }

                // A guard early-return like `if (Time.time < _nextSync) return;` protects subsequent statements.
                if (condGuards && StatementAlwaysReturns(ifStmt.Statement) && ifStmt.Else == null)
                {
                    return true;
                }
                return guardedIn;
            }

            if (stmt is ForStatementSyntax || stmt is ForEachStatementSyntax || stmt is WhileStatementSyntax ||
                stmt is DoStatementSyntax || stmt is TryStatementSyntax || stmt is SwitchStatementSyntax)
            {
                if (!guardedIn)
                {
                    foreach (InvocationExpressionSyntax inv in stmt.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        if (TryGetSendName(inv, senderHelpers, out string callName))
                        {
                            RecordTarget(inv, callName, true, result);
                        }
                    }
                }
                return guardedIn;
            }

            if (!guardedIn)
            {
                foreach (InvocationExpressionSyntax inv in stmt.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (TryGetSendName(inv, senderHelpers, out string callName))
                    {
                        RecordTarget(inv, callName, true, result);
                    }
                }
            }
            return guardedIn;
        }

        private static void RecordTarget(SyntaxNode node, string callName, bool ambiguous, MethodAnalysis result)
        {
            result.HasUnguardedSend = true;
            if (ambiguous) result.IsAmbiguous = true;
            result.SendCalls.Add(callName);

            int line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (result.FirstLine == 0 || line < result.FirstLine)
            {
                result.FirstLine = line;
            }

            if (!ambiguous && node is StatementSyntax stmt)
            {
                result.Targets.Add(stmt);
            }
        }

        private static bool StatementAlwaysReturns(StatementSyntax stmt)
        {
            if (stmt is ReturnStatementSyntax) return true;
            if (stmt is BlockSyntax block) return block.Statements.Any(StatementAlwaysReturns);
            return false;
        }

        private static bool TryGetSendName(SyntaxNode node, HashSet<string> senderHelpers, out string callName)
        {
            callName = null;
            if (node == null) return false;

            foreach (InvocationExpressionSyntax inv in node.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                string name = SyncSyntaxHelper.ExtractSelfMethodName(inv);
                if (string.IsNullOrEmpty(name)) continue;
                if (string.Equals(name, "RequestSerialization", StringComparison.Ordinal) ||
                    string.Equals(name, "SendCustomNetworkEvent", StringComparison.Ordinal) ||
                    senderHelpers.Contains(name))
                {
                    callName = name + "()";
                    return true;
                }
            }
            return false;
        }

        private static bool IsValidRateOrChangeGuard(ExpressionSyntax condition)
        {
            if (condition == null) return false;

            // Time / Unity frame delta / VRChat server time checks.
            foreach (MemberAccessExpressionSyntax ma in condition.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>())
            {
                string full = ma.ToString();
                if (full.StartsWith("Time.time", StringComparison.Ordinal) ||
                    full.StartsWith("Time.unscaledTime", StringComparison.Ordinal) ||
                    full.StartsWith("Time.fixedTime", StringComparison.Ordinal) ||
                    full.StartsWith("Time.deltaTime", StringComparison.Ordinal) ||
                    full.StartsWith("Time.fixedDeltaTime", StringComparison.Ordinal) ||
                    full.Contains("GetServerTimeInSeconds", StringComparison.Ordinal) ||
                    full.Contains("GetServerTimeInMilliseconds", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            // Input edge triggers or Mathf.Approximately / Distance.
            foreach (InvocationExpressionSyntax inv in condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                string exprText = inv.Expression.ToString();
                if (exprText.EndsWith("Approximately", StringComparison.Ordinal) ||
                    exprText.EndsWith("Distance", StringComparison.Ordinal) ||
                    exprText.EndsWith("GetKeyDown", StringComparison.Ordinal) ||
                    exprText.EndsWith("GetButtonDown", StringComparison.Ordinal) ||
                    exprText.EndsWith("GetMouseButtonDown", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            // Value-change comparisons (ignoring null checks, ownership checks, and IsClogged).
            foreach (BinaryExpressionSyntax bin in condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>())
            {
                if (bin.IsKind(SyntaxKind.NotEqualsExpression) || bin.IsKind(SyntaxKind.EqualsExpression))
                {
                    if (IsNullLiteral(bin.Left) || IsNullLiteral(bin.Right)) continue;
                    return true;
                }

                if (bin.IsKind(SyntaxKind.LessThanExpression) ||
                    bin.IsKind(SyntaxKind.LessThanOrEqualExpression) ||
                    bin.IsKind(SyntaxKind.GreaterThanExpression) ||
                    bin.IsKind(SyntaxKind.GreaterThanOrEqualExpression))
                {
                    string text = bin.ToString().ToLowerInvariant();
                    if (TimerTokens.Any(t => text.Contains(t)) || text.Contains("sqrmagnitude") || text.Contains("distance"))
                    {
                        return true;
                    }
                }
            }

            // Explicit dirty/changed boolean flag identifiers.
            foreach (IdentifierNameSyntax id in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            {
                string lower = id.Identifier.ValueText.ToLowerInvariant();
                if (DirtyFlagTokens.Any(tok => lower.Contains(tok)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsNullLiteral(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax p) expr = p.Expression;
            return expr.IsKind(SyntaxKind.NullLiteralExpression);
        }

        private static HashSet<string> BuildNetworkSenderHelpers(ClassInfo cls, ProjectTypeIndex index)
        {
            var helpers = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<MethodDeclarationSyntax> allMethods = index.GetAllMethods(cls);
            bool changed = true;
            int guard = 0;

            while (changed && guard++ < 16)
            {
                changed = false;
                foreach (MethodDeclarationSyntax m in allMethods)
                {
                    string name = m.Identifier.ValueText;
                    if (helpers.Contains(name) || FrameLoopMethods.Contains(name)) continue;
                    if (m.Body != null && StatementAlwaysSendsNetwork(m.Body, helpers))
                    {
                        helpers.Add(name);
                        changed = true;
                    }
                }
            }

            return helpers;
        }

        private static bool StatementAlwaysSendsNetwork(StatementSyntax stmt, HashSet<string> helpers)
        {
            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                return TryGetSendName(exprStmt.Expression, helpers, out _);
            }
            if (stmt is BlockSyntax block)
            {
                foreach (StatementSyntax s in block.Statements)
                {
                    if (s is ReturnStatementSyntax) return false;
                    if (StatementAlwaysSendsNetwork(s, helpers)) return true;
                }
                return false;
            }
            if (stmt is IfStatementSyntax ifStmt)
            {
                return ifStmt.Else != null &&
                       StatementAlwaysSendsNetwork(ifStmt.Statement, helpers) &&
                       StatementAlwaysSendsNetwork(ifStmt.Else.Statement, helpers);
            }
            return false;
        }

        private static ClassDeclarationSyntax EnsureThrottleFields(ClassDeclarationSyntax clsDecl, string eol)
        {
            var declared = new HashSet<string>(
                clsDecl.Members.OfType<FieldDeclarationSyntax>()
                    .SelectMany(f => f.Declaration.Variables)
                    .Select(v => v.Identifier.ValueText),
                StringComparer.Ordinal);

            string indent = DetectMemberIndent(clsDecl);
            var toInsert = new List<MemberDeclarationSyntax>();

            if (!declared.Contains(IntervalConstName))
            {
                toInsert.Add(SyntaxFactory.ParseMemberDeclaration($"{indent}private const float {IntervalConstName} = 0.2f;{eol}"));
            }
            if (!declared.Contains(NextSendFieldName))
            {
                toInsert.Add(SyntaxFactory.ParseMemberDeclaration($"{indent}private float {NextSendFieldName};{eol}"));
            }

            if (toInsert.Count == 0) return clsDecl;

            var members = clsDecl.Members.ToList();
            int insertIndex = 0;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] is FieldDeclarationSyntax)
                {
                    insertIndex = i + 1;
                }
                else
                {
                    break;
                }
            }

            if (insertIndex > 0)
            {
                int prev = insertIndex - 1;
                SyntaxTriviaList trailing = members[prev].GetTrailingTrivia();
                if (!SyncSyntaxHelper.EndsWithEol(trailing))
                {
                    members[prev] = members[prev].WithTrailingTrivia(trailing.Add(SyntaxFactory.EndOfLine(eol)));
                }
            }

            members.InsertRange(insertIndex, toInsert);
            return clsDecl.WithMembers(SyntaxFactory.List(members));
        }

        private static string DetectMemberIndent(ClassDeclarationSyntax clsDecl)
        {
            if (clsDecl.Members.Count > 0)
            {
                string indent = SyncSyntaxHelper.ExtractIndent(clsDecl.Members[0].GetLeadingTrivia());
                if (!string.IsNullOrEmpty(indent)) return indent;
            }
            return SyncSyntaxHelper.ExtractIndent(clsDecl.CloseBraceToken.LeadingTrivia) + "    ";
        }

        private sealed class ThrottleRewriter : CSharpSyntaxRewriter
        {
            private readonly MethodDeclarationSyntax _targetMethod;
            private readonly HashSet<StatementSyntax> _targets;
            private readonly string _eol;

            public ThrottleRewriter(MethodDeclarationSyntax targetMethod, List<StatementSyntax> targets, string eol)
            {
                _targetMethod = targetMethod;
                _targets = new HashSet<StatementSyntax>(targets);
                _eol = eol;
            }

            public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node)
            {
                if (node != _targetMethod) return node;
                return base.VisitMethodDeclaration(node);
            }

            public override SyntaxNode VisitBlock(BlockSyntax node)
            {
                BlockSyntax visited = (BlockSyntax)base.VisitBlock(node);
                var result = new List<StatementSyntax>();

                for (int i = 0; i < node.Statements.Count; i++)
                {
                    StatementSyntax origStmt = node.Statements[i];
                    StatementSyntax updatedStmt = visited.Statements[i];

                    if (_targets.Contains(origStmt))
                    {
                        string indent = SyncSyntaxHelper.ExtractIndent(origStmt.GetLeadingTrivia());
                        SyntaxTriviaList leadingComments = SyncSyntaxHelper.StripTrailingIndent(origStmt.GetLeadingTrivia());
                        result.Add(WrapInIntervalIf(updatedStmt, leadingComments, indent));
                    }
                    else
                    {
                        result.Add(updatedStmt);
                    }
                }

                return visited.WithStatements(SyntaxFactory.List(result));
            }

            public override SyntaxNode VisitIfStatement(IfStatementSyntax node)
            {
                IfStatementSyntax visited = (IfStatementSyntax)base.VisitIfStatement(node);

                if (node.Statement != null && !(node.Statement is BlockSyntax) && _targets.Contains(node.Statement))
                {
                    BlockSyntax wrapped = WrapBracelessWithThrottle(node.Statement, visited.Statement, node.IfKeyword.LeadingTrivia);
                    visited = visited.WithStatement(wrapped);
                    if (!SyncSyntaxHelper.EndsWithEol(visited.CloseParenToken.TrailingTrivia))
                    {
                        visited = visited.WithCloseParenToken(
                            visited.CloseParenToken.WithTrailingTrivia(SyntaxFactory.EndOfLine(_eol)));
                    }
                }

                if (node.Else != null && node.Else.Statement != null && !(node.Else.Statement is BlockSyntax) &&
                    _targets.Contains(node.Else.Statement))
                {
                    BlockSyntax wrapped = WrapBracelessWithThrottle(node.Else.Statement, visited.Else.Statement, node.Else.ElseKeyword.LeadingTrivia);
                    ElseClauseSyntax newElse = visited.Else.WithStatement(wrapped);
                    if (!SyncSyntaxHelper.EndsWithEol(newElse.ElseKeyword.TrailingTrivia))
                    {
                        newElse = newElse.WithElseKeyword(
                            newElse.ElseKeyword.WithTrailingTrivia(SyntaxFactory.EndOfLine(_eol)));
                    }
                    visited = visited.WithElse(newElse);
                }

                return visited;
            }

            private BlockSyntax WrapBracelessWithThrottle(StatementSyntax origStmt, StatementSyntax visitedStmt, SyntaxTriviaList parentLeading)
            {
                string parentIndent = SyncSyntaxHelper.ExtractIndent(parentLeading);
                string stmtIndent = SyncSyntaxHelper.ExtractIndent(origStmt.GetLeadingTrivia());
                if (string.IsNullOrEmpty(stmtIndent) || stmtIndent.Length <= parentIndent.Length)
                {
                    stmtIndent = parentIndent + "    ";
                }

                SyntaxTriviaList comments = SyncSyntaxHelper.StripTrailingIndent(origStmt.GetLeadingTrivia());
                StatementSyntax throttled = WrapInIntervalIf(visitedStmt, comments, stmtIndent);

                SyntaxToken openBrace = SyntaxFactory.Token(
                    SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(parentIndent)),
                    SyntaxKind.OpenBraceToken,
                    SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(_eol)));

                SyntaxToken closeBrace = SyntaxFactory.Token(
                    SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(parentIndent)),
                    SyntaxKind.CloseBraceToken,
                    SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(_eol)));

                return SyntaxFactory.Block(openBrace, SyntaxFactory.SingletonList(throttled), closeBrace);
            }

            private StatementSyntax WrapInIntervalIf(StatementSyntax stmt, SyntaxTriviaList leadingComments, string indent)
            {
                string innerIndent = indent + "    ";
                string innerStmtText = stmt.WithLeadingTrivia(SyntaxFactory.TriviaList()).ToFullString().TrimEnd('\r', '\n');
                string code =
                    $"{indent}if (Time.time >= {NextSendFieldName}){_eol}" +
                    $"{indent}{{{_eol}" +
                    $"{innerIndent}{NextSendFieldName} = Time.time + {IntervalConstName};{_eol}" +
                    $"{innerIndent}{innerStmtText}{_eol}" +
                    $"{indent}}}{_eol}";

                StatementSyntax wrapped = SyntaxFactory.ParseStatement(code);
                if (leadingComments.Count > 0)
                {
                    wrapped = wrapped.WithLeadingTrivia(leadingComments.AddRange(wrapped.GetLeadingTrivia()));
                }
                return wrapped;
            }
        }
    }
}

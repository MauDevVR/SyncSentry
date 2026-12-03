using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Rules
{
    public sealed class SS001MissingOwnershipRule : ISyncRule
    {
        public string RuleId => "SS001";

        private static readonly HashSet<string> ExcludedCallbacks = new HashSet<string>(StringComparer.Ordinal)
        {
            "OnDeserialization",
            "OnPreSerialization",
            "OnPostSerialization",
            "Awake",
            "OnEnable",
            "Start",
            "OnDisable",
            "OnDestroy"
        };

        private static readonly HashSet<string> FrameLoopMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "Update",
            "LateUpdate",
            "FixedUpdate"
        };

        public IEnumerable<SyncFinding> Analyze(SourceDocument doc, ClassInfo cls, ProjectTypeIndex index)
        {
            HashSet<string> syncedFields = index.GetAllSyncedFields(cls);
            if (syncedFields.Count == 0) yield break;

            SyncModeKind syncMode = index.ResolveSyncMode(cls);
            if (syncMode == SyncModeKind.None || syncMode == SyncModeKind.NoVariableSync || syncMode == SyncModeKind.Unknown)
            {
                yield break;
            }

            HashSet<string> ownerHelpers = BuildUnconditionalOwnerHelpers(cls, index);

            foreach (MethodDeclarationSyntax method in cls.Methods)
            {
                string methodName = method.Identifier.ValueText;
                if (ExcludedCallbacks.Contains(methodName)) continue;

                MethodAnalysis analysis = AnalyzeMethod(method, syncedFields, ownerHelpers);
                if (!analysis.HasUnprotectedMutation) continue;

                bool isFrameLoop = FrameLoopMethods.Contains(methodName);
                FixSafety safety = (isFrameLoop || analysis.IsAmbiguous)
                    ? FixSafety.Manual
                    : FixSafety.RequiresApproval;

                string fieldsList = string.Join(", ", analysis.MutatedFields);
                string reason;
                string suggestedFix;

                if (isFrameLoop)
                {
                    reason = $"[UdonSynced] variable(s) ({fieldsList}) modified in {methodName}() without verifying Networking.IsOwner(gameObject).";
                    suggestedFix = "Guard frame-loop mutations with `if (!Networking.IsOwner(gameObject)) return;` instead of transferring ownership every frame.";
                }
                else if (analysis.IsAmbiguous)
                {
                    reason = $"[UdonSynced] variable(s) ({fieldsList}) modified in {methodName}() across an ambiguous flow ({analysis.AmbiguousReason}) without confirmed ownership.";
                    suggestedFix = "Ensure `Networking.IsOwner(gameObject)` or `Networking.SetOwner(Networking.LocalPlayer, gameObject)` runs before modifying synced fields. Note: SetOwner transfers ownership of the entire GameObject to the local player.";
                }
                else
                {
                    reason = $"[UdonSynced] variable(s) ({fieldsList}) modified in {methodName}() without ensuring ownership via Networking.IsOwner/SetOwner. Non-owner writes are silently reverted by VRChat sync.";
                    suggestedFix = "Insert `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }` before modifying synced fields. Effect: transfers ownership of this entire GameObject (and all UdonBehaviours on it) to the local player; do NOT apply if only Master or Pickup holder should own it.";
                }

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

            HashSet<string> syncedFields = index.GetAllSyncedFields(cls);
            if (syncedFields.Count == 0) return FixPreview.NoChange(doc.FilePath, doc.Content);

            MethodDeclarationSyntax targetMethod = cls.Methods
                .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, finding.MemberName, StringComparison.Ordinal));
            if (targetMethod == null || targetMethod.Body == null || FrameLoopMethods.Contains(targetMethod.Identifier.ValueText))
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            HashSet<string> ownerHelpers = BuildUnconditionalOwnerHelpers(cls, index);
            MethodAnalysis analysis = AnalyzeMethod(targetMethod, syncedFields, ownerHelpers);
            if (!analysis.HasUnprotectedMutation || analysis.IsAmbiguous || analysis.InsertTargets.Count == 0)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            string eol = SyncSyntaxHelper.DetectEol(doc.Content);
            var rewriter = new OwnershipRewriter(targetMethod, analysis.InsertTargets, eol);
            CompilationUnitSyntax root = (CompilationUnitSyntax)doc.Tree.GetRoot();
            CompilationUnitSyntax updatedRoot = (CompilationUnitSyntax)rewriter.Visit(root);
            updatedRoot = SyncSyntaxHelper.EnsureUsingDirective(updatedRoot, "VRC.SDKBase", eol);

            return FixPreview.FromUpdated(doc.FilePath, doc.Content, updatedRoot.ToFullString());
        }

        private sealed class MethodAnalysis
        {
            public bool HasUnprotectedMutation;
            public bool IsAmbiguous;
            public string AmbiguousReason;
            public int FirstLine;
            public HashSet<string> MutatedFields { get; } = new HashSet<string>(StringComparer.Ordinal);
            public List<StatementSyntax> InsertTargets { get; } = new List<StatementSyntax>();
        }

        private static MethodAnalysis AnalyzeMethod(
            MethodDeclarationSyntax method,
            HashSet<string> syncedFields,
            HashSet<string> ownerHelpers)
        {
            var result = new MethodAnalysis();
            var locals = new HashSet<string>(StringComparer.Ordinal);
            foreach (ParameterSyntax p in method.ParameterList.Parameters)
            {
                locals.Add(p.Identifier.ValueText);
            }

            if (method.Body == null)
            {
                if (method.ExpressionBody != null && AnyMutation(method.ExpressionBody.Expression, syncedFields, locals, result))
                {
                    result.HasUnprotectedMutation = true;
                    result.IsAmbiguous = true;
                    result.AmbiguousReason = "expression-bodied method";
                }
                return result;
            }

            if (HasAmbiguousConstructs(method.Body, syncedFields, locals, out string reason))
            {
                if (AnyMutation(method.Body, syncedFields, locals, result))
                {
                    result.HasUnprotectedMutation = true;
                    result.IsAmbiguous = true;
                    result.AmbiguousReason = reason;
                }
                return result;
            }

            AnalyzeBlock(method.Body, false, syncedFields, locals, ownerHelpers, result);
            return result;
        }

        private static bool HasAmbiguousConstructs(SyntaxNode body, HashSet<string> syncedFields, HashSet<string> locals, out string reason)
        {
            foreach (SyntaxNode node in body.DescendantNodes())
            {
                if (node is GotoStatementSyntax)
                {
                    reason = "goto";
                    return true;
                }
                if (node is TryStatementSyntax tryStmt && AnyMutation(tryStmt, syncedFields, locals, new MethodAnalysis()))
                {
                    reason = "try/catch/finally";
                    return true;
                }
                if ((node is LambdaExpressionSyntax || node is AnonymousMethodExpressionSyntax || node is LocalFunctionStatementSyntax) &&
                    AnyMutation(node, syncedFields, locals, new MethodAnalysis()))
                {
                    reason = "lambda or local function";
                    return true;
                }
            }

            reason = null;
            return false;
        }

        private static bool AnalyzeBlock(
            BlockSyntax block,
            bool ownedIn,
            HashSet<string> syncedFields,
            HashSet<string> outerLocals,
            HashSet<string> ownerHelpers,
            MethodAnalysis result)
        {
            var locals = new HashSet<string>(outerLocals, StringComparer.Ordinal);
            bool owned = ownedIn;

            foreach (StatementSyntax stmt in block.Statements)
            {
                owned = AnalyzeStatement(stmt, owned, syncedFields, locals, ownerHelpers, result);
            }

            return owned;
        }

        private static bool AnalyzeStatement(
            StatementSyntax stmt,
            bool ownedIn,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            HashSet<string> ownerHelpers,
            MethodAnalysis result)
        {
            if (stmt is BlockSyntax block)
            {
                return AnalyzeBlock(block, ownedIn, syncedFields, locals, ownerHelpers, result);
            }

            if (stmt is LocalDeclarationStatementSyntax localDecl)
            {
                bool mutates = false;
                bool setsOwner = false;
                foreach (VariableDeclaratorSyntax v in localDecl.Declaration.Variables)
                {
                    if (v.Initializer != null)
                    {
                        if (AnyMutation(v.Initializer.Value, syncedFields, locals, result)) mutates = true;
                        if (ContainsSetOwnerOrHelper(v.Initializer.Value, ownerHelpers)) setsOwner = true;
                    }
                    locals.Add(v.Identifier.ValueText);
                }

                if (mutates && !ownedIn)
                {
                    result.HasUnprotectedMutation = true;
                    result.InsertTargets.Add(stmt);
                    ownedIn = true;
                }
                if (setsOwner) ownedIn = true;
                return ownedIn;
            }

            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                bool setsOwner = ContainsSetOwnerOrHelper(exprStmt.Expression, ownerHelpers);
                if (!ownedIn && AnyMutation(exprStmt.Expression, syncedFields, locals, result))
                {
                    result.HasUnprotectedMutation = true;
                    result.InsertTargets.Add(stmt);
                    ownedIn = true;
                }
                if (setsOwner) ownedIn = true;
                return ownedIn;
            }

            if (stmt is ReturnStatementSyntax retStmt)
            {
                if (!ownedIn && retStmt.Expression != null && AnyMutation(retStmt.Expression, syncedFields, locals, result))
                {
                    result.HasUnprotectedMutation = true;
                    result.InsertTargets.Add(stmt);
                }
                return ownedIn;
            }

            if (stmt is IfStatementSyntax ifStmt)
            {
                return AnalyzeIfStatement(ifStmt, ownedIn, syncedFields, locals, ownerHelpers, result);
            }

            if (stmt is ForStatementSyntax forStmt)
            {
                var loopLocals = new HashSet<string>(locals, StringComparer.Ordinal);
                if (forStmt.Declaration != null)
                {
                    foreach (VariableDeclaratorSyntax v in forStmt.Declaration.Variables)
                    {
                        loopLocals.Add(v.Identifier.ValueText);
                    }
                }
                AnalyzeStatement(forStmt.Statement, ownedIn, syncedFields, loopLocals, ownerHelpers, result);
                return ownedIn;
            }

            if (stmt is ForEachStatementSyntax foreachStmt)
            {
                var loopLocals = new HashSet<string>(locals, StringComparer.Ordinal);
                loopLocals.Add(foreachStmt.Identifier.ValueText);
                AnalyzeStatement(foreachStmt.Statement, ownedIn, syncedFields, loopLocals, ownerHelpers, result);
                return ownedIn;
            }

            if (stmt is WhileStatementSyntax whileStmt)
            {
                AnalyzeStatement(whileStmt.Statement, ownedIn, syncedFields, new HashSet<string>(locals, StringComparer.Ordinal), ownerHelpers, result);
                return ownedIn;
            }

            if (stmt is DoStatementSyntax doStmt)
            {
                return AnalyzeStatement(doStmt.Statement, ownedIn, syncedFields, new HashSet<string>(locals, StringComparer.Ordinal), ownerHelpers, result);
            }

            if (stmt is SwitchStatementSyntax switchStmt)
            {
                bool allOwned = switchStmt.Sections.Any(s => s.Labels.Any(l => l is DefaultSwitchLabelSyntax));
                foreach (SwitchSectionSyntax section in switchStmt.Sections)
                {
                    var secLocals = new HashSet<string>(locals, StringComparer.Ordinal);
                    bool secOwned = ownedIn;
                    foreach (StatementSyntax s in section.Statements)
                    {
                        if (s is BreakStatementSyntax) break;
                        secOwned = AnalyzeStatement(s, secOwned, syncedFields, secLocals, ownerHelpers, result);
                    }
                    if (!secOwned) allOwned = false;
                }
                return allOwned;
            }

            if (!ownedIn && AnyMutation(stmt, syncedFields, locals, result))
            {
                result.HasUnprotectedMutation = true;
                result.IsAmbiguous = true;
                result.AmbiguousReason = stmt.Kind().ToString();
            }
            return ownedIn;
        }

        private static bool AnalyzeIfStatement(
            IfStatementSyntax ifStmt,
            bool ownedIn,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            HashSet<string> ownerHelpers,
            MethodAnalysis result)
        {
            bool negIsOwner = IsNegatedIsOwnerCondition(ifStmt.Condition);
            bool posIsOwner = !negIsOwner && IsPositiveIsOwnerCondition(ifStmt.Condition);

            bool thenOwnedStart = posIsOwner ? true : ownedIn;
            bool thenOwnedOut = AnalyzeStatement(
                ifStmt.Statement,
                thenOwnedStart,
                syncedFields,
                new HashSet<string>(locals, StringComparer.Ordinal),
                ownerHelpers,
                result);
            bool thenExits = StatementAlwaysExits(ifStmt.Statement);
            bool thenSetsOwner = StatementAlwaysSetsOwner(ifStmt.Statement, ownerHelpers);

            bool elseOwnedStart = negIsOwner ? true : ownedIn;
            bool elseOwnedOut = elseOwnedStart;
            bool elseExits = false;
            if (ifStmt.Else != null)
            {
                elseOwnedOut = AnalyzeStatement(
                    ifStmt.Else.Statement,
                    elseOwnedStart,
                    syncedFields,
                    new HashSet<string>(locals, StringComparer.Ordinal),
                    ownerHelpers,
                    result);
                elseExits = StatementAlwaysExits(ifStmt.Else.Statement);
            }

            if (negIsOwner)
            {
                if (thenExits || thenSetsOwner)
                {
                    return ifStmt.Else != null ? elseOwnedOut || elseExits : true;
                }
                if (ifStmt.Else != null)
                {
                    return thenOwnedOut && elseOwnedOut;
                }
                return ownedIn;
            }

            if (thenExits && !elseExits) return elseOwnedOut;
            if (elseExits && !thenExits) return thenOwnedOut;
            return thenOwnedOut && elseOwnedOut;
        }

        private static bool AnyMutation(SyntaxNode node, HashSet<string> syncedFields, HashSet<string> locals, MethodAnalysis result)
        {
            if (node == null) return false;
            bool found = false;
            foreach (ExpressionSyntax expr in node.DescendantNodesAndSelf().OfType<ExpressionSyntax>())
            {
                if (SyncSyntaxHelper.TryGetDirectSyncedMutation(expr, syncedFields, locals, out string fieldName, out SyntaxNode target))
                {
                    found = true;
                    result.MutatedFields.Add(fieldName);
                    int line = target.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    if (result.FirstLine == 0 || line < result.FirstLine)
                    {
                        result.FirstLine = line;
                    }
                }
            }
            return found;
        }

        private static bool ContainsSetOwnerOrHelper(ExpressionSyntax expr, HashSet<string> ownerHelpers)
        {
            if (expr == null) return false;
            foreach (InvocationExpressionSyntax inv in expr.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                if (SyncSyntaxHelper.IsNetworkingSetOwnerCall(inv)) return true;
                string name = SyncSyntaxHelper.ExtractSelfMethodName(inv);
                if (!string.IsNullOrEmpty(name) && ownerHelpers.Contains(name)) return true;
            }
            return false;
        }

        private static bool IsNegatedIsOwnerCondition(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax p) expr = p.Expression;
            if (expr is PrefixUnaryExpressionSyntax prefix && prefix.IsKind(SyntaxKind.LogicalNotExpression))
            {
                return SyncSyntaxHelper.IsNetworkingIsOwnerCall(prefix.Operand);
            }
            return false;
        }

        private static bool IsPositiveIsOwnerCondition(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax p) expr = p.Expression;
            if (SyncSyntaxHelper.IsNetworkingIsOwnerCall(expr)) return true;
            if (expr is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.LogicalAndExpression))
            {
                return IsPositiveIsOwnerCondition(bin.Left) || IsPositiveIsOwnerCondition(bin.Right);
            }
            return false;
        }

        private static bool StatementAlwaysExits(StatementSyntax stmt)
        {
            if (stmt is ReturnStatementSyntax || stmt is ThrowStatementSyntax) return true;
            if (stmt is BlockSyntax block)
            {
                return block.Statements.Any(StatementAlwaysExits);
            }
            if (stmt is IfStatementSyntax ifStmt)
            {
                return ifStmt.Else != null && StatementAlwaysExits(ifStmt.Statement) && StatementAlwaysExits(ifStmt.Else.Statement);
            }
            return false;
        }

        private static bool StatementAlwaysSetsOwner(StatementSyntax stmt, HashSet<string> ownerHelpers)
        {
            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                return ContainsSetOwnerOrHelper(exprStmt.Expression, ownerHelpers);
            }
            if (stmt is BlockSyntax block)
            {
                foreach (StatementSyntax s in block.Statements)
                {
                    if (s is ReturnStatementSyntax) return false;
                    if (StatementAlwaysSetsOwner(s, ownerHelpers)) return true;
                }
                return false;
            }
            if (stmt is IfStatementSyntax ifStmt)
            {
                if (IsNegatedIsOwnerCondition(ifStmt.Condition) && StatementAlwaysSetsOwner(ifStmt.Statement, ownerHelpers))
                {
                    return true;
                }
                return ifStmt.Else != null &&
                       StatementAlwaysSetsOwner(ifStmt.Statement, ownerHelpers) &&
                       StatementAlwaysSetsOwner(ifStmt.Else.Statement, ownerHelpers);
            }
            return false;
        }

        private static HashSet<string> BuildUnconditionalOwnerHelpers(ClassInfo cls, ProjectTypeIndex index)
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
                    if (helpers.Contains(name)) continue;
                    if (m.Body != null && StatementAlwaysSetsOwner(m.Body, helpers))
                    {
                        helpers.Add(name);
                        changed = true;
                    }
                }
            }

            return helpers;
        }

        private sealed class OwnershipRewriter : CSharpSyntaxRewriter
        {
            private readonly MethodDeclarationSyntax _targetMethod;
            private readonly HashSet<StatementSyntax> _insertTargets;
            private readonly string _eol;

            public OwnershipRewriter(MethodDeclarationSyntax targetMethod, List<StatementSyntax> insertTargets, string eol)
            {
                _targetMethod = targetMethod;
                _insertTargets = new HashSet<StatementSyntax>(insertTargets);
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

                    if (_insertTargets.Contains(origStmt))
                    {
                        string indent = SyncSyntaxHelper.ExtractIndent(origStmt.GetLeadingTrivia());
                        SyntaxTriviaList leadingComments = SyncSyntaxHelper.StripTrailingIndent(origStmt.GetLeadingTrivia());

                        StatementSyntax guardBlock = CreateOwnerGuardStatement(leadingComments, indent);
                        StatementSyntax cleanTarget = updatedStmt.WithLeadingTrivia(SyntaxFactory.Whitespace(indent));
                        result.Add(guardBlock);
                        result.Add(cleanTarget);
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

                if (node.Statement != null && !(node.Statement is BlockSyntax) && _insertTargets.Contains(node.Statement))
                {
                    StatementSyntax guard = CreateOwnerGuardTemplate();
                    BlockSyntax wrapped = SyncSyntaxHelper.WrapBracelessStatement(
                        node.Statement,
                        visited.Statement,
                        node.IfKeyword.LeadingTrivia,
                        _eol,
                        new[] { guard },
                        null);
                    visited = visited.WithStatement(wrapped);
                    if (!SyncSyntaxHelper.EndsWithEol(visited.CloseParenToken.TrailingTrivia))
                    {
                        visited = visited.WithCloseParenToken(
                            visited.CloseParenToken.WithTrailingTrivia(SyntaxFactory.EndOfLine(_eol)));
                    }
                }

                if (node.Else != null && node.Else.Statement != null && !(node.Else.Statement is BlockSyntax) &&
                    _insertTargets.Contains(node.Else.Statement))
                {
                    StatementSyntax guard = CreateOwnerGuardTemplate();
                    BlockSyntax wrapped = SyncSyntaxHelper.WrapBracelessStatement(
                        node.Else.Statement,
                        visited.Else.Statement,
                        node.Else.ElseKeyword.LeadingTrivia,
                        _eol,
                        new[] { guard },
                        null);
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

            private StatementSyntax CreateOwnerGuardStatement(SyntaxTriviaList leadingComments, string indent)
            {
                string innerIndent = indent + "    ";
                string code =
                    $"{indent}if (!Networking.IsOwner(gameObject)){_eol}" +
                    $"{indent}{{{_eol}" +
                    $"{innerIndent}Networking.SetOwner(Networking.LocalPlayer, gameObject);{_eol}" +
                    $"{indent}}}{_eol}";

                StatementSyntax stmt = SyntaxFactory.ParseStatement(code);
                if (leadingComments.Count > 0)
                {
                    stmt = stmt.WithLeadingTrivia(leadingComments.AddRange(stmt.GetLeadingTrivia()));
                }
                return stmt;
            }

            private static StatementSyntax CreateOwnerGuardTemplate()
            {
                return SyntaxFactory.ParseStatement(
                    "if (!Networking.IsOwner(gameObject))\n{\n    Networking.SetOwner(Networking.LocalPlayer, gameObject);\n}");
            }
        }
    }
}

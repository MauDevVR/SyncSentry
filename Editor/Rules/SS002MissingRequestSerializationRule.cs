using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Rules
{
    public sealed class SS002MissingRequestSerializationRule : ISyncRule
    {
        public string RuleId => "SS002";

        private static readonly HashSet<string> ExcludedCallbacks = new HashSet<string>(StringComparer.Ordinal)
        {
            "OnDeserialization",
            "OnPreSerialization",
            "OnPostSerialization",
            "Awake",
            "OnEnable",
            "Start",
            "OnDestroy",
            "OnDisable"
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
            if (syncMode != SyncModeKind.Manual && syncMode != SyncModeKind.Any)
            {
                yield break;
            }

            HashSet<string> unconditionalHelpers = BuildUnconditionalSerializerSet(cls, index);

            foreach (MethodDeclarationSyntax method in cls.Methods)
            {
                string methodName = method.Identifier.ValueText;
                if (ExcludedCallbacks.Contains(methodName))
                {
                    continue;
                }

                MethodAnalysis analysis = AnalyzeMethod(method, syncedFields, unconditionalHelpers);
                if (!analysis.HasUnflushedSync)
                {
                    continue;
                }

                bool isFrameLoop = FrameLoopMethods.Contains(methodName);
                FindingSeverity severity = syncMode == SyncModeKind.Manual
                    ? FindingSeverity.Warning
                    : FindingSeverity.Info;

                FixSafety safety;
                string reason;
                string suggestedFix;

                if (isFrameLoop)
                {
                    safety = FixSafety.Manual;
                    reason = $"[UdonSynced] variable(s) ({string.Join(", ", analysis.MutatedFields)}) modified inside {methodName}() without RequestSerialization().";
                    suggestedFix = "Avoid syncing every frame: guard updates with a value-change check or timer interval, then call RequestSerialization().";
                }
                else if (analysis.IsAmbiguous)
                {
                    safety = FixSafety.Manual;
                    reason = $"[UdonSynced] variable(s) ({string.Join(", ", analysis.MutatedFields)}) modified in {methodName}() across an ambiguous control flow ({analysis.AmbiguousReason}) without guaranteed RequestSerialization().";
                    suggestedFix = "Ensure RequestSerialization() is called on every execution path after modifying synced variables.";
                }
                else if (syncMode == SyncModeKind.Any)
                {
                    safety = FixSafety.RequiresApproval;
                    reason = $"[UdonSynced] variable(s) ({string.Join(", ", analysis.MutatedFields)}) modified in {methodName}() without RequestSerialization(). Class has no [UdonBehaviourSyncMode] attribute (defaults to Any/Manual in Inspector).";
                    suggestedFix = "Insert RequestSerialization() after modifying synced state (or add [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]).";
                }
                else
                {
                    safety = FixSafety.Safe;
                    reason = $"[UdonSynced] variable(s) ({string.Join(", ", analysis.MutatedFields)}) modified in {methodName}() under Manual sync without calling RequestSerialization().";
                    suggestedFix = "Insert RequestSerialization() after synced variable modification and before dirty return paths.";
                }

                int line = analysis.FirstMutationLine > 0
                    ? analysis.FirstMutationLine
                    : method.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                yield return new SyncFinding
                {
                    RuleId = RuleId,
                    Severity = severity,
                    Safety = safety,
                    FilePath = doc.FilePath,
                    Line = line,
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
            if (cls == null)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            HashSet<string> syncedFields = index.GetAllSyncedFields(cls);
            if (syncedFields.Count == 0)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            SyncModeKind syncMode = index.ResolveSyncMode(cls);
            if (syncMode != SyncModeKind.Manual && syncMode != SyncModeKind.Any)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            MethodDeclarationSyntax targetMethod = cls.Methods
                .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, finding.MemberName, StringComparison.Ordinal));
            if (targetMethod == null || targetMethod.Body == null || FrameLoopMethods.Contains(targetMethod.Identifier.ValueText))
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            HashSet<string> unconditionalHelpers = BuildUnconditionalSerializerSet(cls, index);
            MethodAnalysis analysis = AnalyzeMethod(targetMethod, syncedFields, unconditionalHelpers);
            if (!analysis.HasUnflushedSync || analysis.IsAmbiguous || analysis.Edits.Count == 0)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            string eol = doc.Content.Contains("\r\n") ? "\r\n" : "\n";
            var rewriter = new MethodFixRewriter(targetMethod, analysis.Edits, eol);
            SyntaxNode newRoot = rewriter.Visit(doc.Tree.GetRoot());
            string updated = newRoot.ToFullString();

            return FixPreview.FromUpdated(doc.FilePath, doc.Content, updated);
        }

        private enum EditKind
        {
            InsertBeforeReturn,
            AppendToBlock,
            WrapBracelessBranchWithAppend,
            WrapBracelessReturnWithPrepend
        }

        private sealed class EditAction
        {
            public EditKind Kind;
            public SyntaxNode Target;
        }

        private sealed class MethodAnalysis
        {
            public bool HasUnflushedSync;
            public bool IsAmbiguous;
            public string AmbiguousReason;
            public int FirstMutationLine;
            public HashSet<string> MutatedFields { get; } = new HashSet<string>(StringComparer.Ordinal);
            public List<EditAction> Edits { get; } = new List<EditAction>();
        }

        private static MethodAnalysis AnalyzeMethod(
            MethodDeclarationSyntax method,
            HashSet<string> syncedFields,
            HashSet<string> unconditionalHelpers)
        {
            var result = new MethodAnalysis();
            var initialLocals = new HashSet<string>(StringComparer.Ordinal);
            foreach (ParameterSyntax p in method.ParameterList.Parameters)
            {
                initialLocals.Add(p.Identifier.ValueText);
            }

            if (method.Body == null)
            {
                if (method.ExpressionBody != null)
                {
                    bool mutates = ContainsSyncedMutation(method.ExpressionBody.Expression, syncedFields, initialLocals, result);
                    bool serializes = ContainsSerializerCall(method.ExpressionBody.Expression, unconditionalHelpers);
                    if (mutates && !serializes)
                    {
                        result.HasUnflushedSync = true;
                        result.IsAmbiguous = true;
                        result.AmbiguousReason = "expression-bodied method";
                    }
                }
                return result;
            }

            if (HasAmbiguousConstructs(method.Body, syncedFields, initialLocals, out string ambiguousReason))
            {
                // Still inspect mutations so we only flag methods that actually mutate synced fields.
                bool anyMutation = InspectAnyMutationInNode(method.Body, syncedFields, initialLocals, result);
                if (anyMutation)
                {
                    result.HasUnflushedSync = true;
                    result.IsAmbiguous = true;
                    result.AmbiguousReason = ambiguousReason;
                }
                return result;
            }

            bool dirtyAtEnd = AnalyzeBlock(method.Body, false, syncedFields, initialLocals, unconditionalHelpers, result, out EditAction specializedTail);
            if (dirtyAtEnd)
            {
                result.HasUnflushedSync = true;
                if (specializedTail != null)
                {
                    result.Edits.Add(specializedTail);
                }
                else
                {
                    result.Edits.Add(new EditAction { Kind = EditKind.AppendToBlock, Target = method.Body });
                }
            }
            else if (result.Edits.Count > 0)
            {
                result.HasUnflushedSync = true;
            }

            return result;
        }

        private static bool HasAmbiguousConstructs(
            SyntaxNode root,
            HashSet<string> syncedFields,
            HashSet<string> initialLocals,
            out string reason)
        {
            foreach (SyntaxNode node in root.DescendantNodes())
            {
                if (node is GotoStatementSyntax)
                {
                    reason = "goto";
                    return true;
                }
                if (node is TryStatementSyntax tryStmt)
                {
                    var probe = new MethodAnalysis();
                    if (InspectAnyMutationInNode(tryStmt, syncedFields, initialLocals, probe))
                    {
                        reason = "try/catch/finally";
                        return true;
                    }
                }
                if (node is LambdaExpressionSyntax || node is AnonymousMethodExpressionSyntax || node is LocalFunctionStatementSyntax)
                {
                    var probe = new MethodAnalysis();
                    if (InspectAnyMutationInNode(node, syncedFields, initialLocals, probe))
                    {
                        reason = "lambda or local function";
                        return true;
                    }
                }
            }

            reason = null;
            return false;
        }

        private static bool InspectAnyMutationInNode(
            SyntaxNode node,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            MethodAnalysis collector)
        {
            bool found = false;
            foreach (SyntaxNode child in node.DescendantNodesAndSelf())
            {
                if (child is ExpressionSyntax expr && IsDirectSyncedMutationExpression(expr, syncedFields, locals, collector))
                {
                    found = true;
                }
            }
            return found;
        }

        private static bool AnalyzeBlock(
            BlockSyntax block,
            bool dirtyIn,
            HashSet<string> syncedFields,
            HashSet<string> outerLocals,
            HashSet<string> unconditionalHelpers,
            MethodAnalysis result,
            out EditAction specializedSingleBranchTail)
        {
            var locals = new HashSet<string>(outerLocals, StringComparer.Ordinal);
            bool dirty = dirtyIn;
            specializedSingleBranchTail = null;

            foreach (StatementSyntax stmt in block.Statements)
            {
                dirty = AnalyzeStatement(stmt, dirty, syncedFields, locals, unconditionalHelpers, result, out EditAction branchTail);
                if (dirty)
                {
                    // Preserve a single-branch braceless-if edit only when dirty originated solely from that branch
                    // and no subsequent statement mutated or flushed it.
                    if (branchTail != null && specializedSingleBranchTail == null && !dirtyIn)
                    {
                        specializedSingleBranchTail = branchTail;
                    }
                    else if (branchTail == null && specializedSingleBranchTail != null)
                    {
                        // A later statement mutated outside the branch -> outer block append covers everything cleanly.
                        if (StatementMutates(stmt, syncedFields, locals))
                        {
                            specializedSingleBranchTail = null;
                        }
                    }
                }
                else
                {
                    specializedSingleBranchTail = null;
                }
            }

            return dirty;
        }

        private static bool AnalyzeStatement(
            StatementSyntax stmt,
            bool dirtyIn,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            HashSet<string> unconditionalHelpers,
            MethodAnalysis result,
            out EditAction specializedBranchTail)
        {
            specializedBranchTail = null;

            if (stmt is LocalDeclarationStatementSyntax localDecl)
            {
                foreach (VariableDeclaratorSyntax v in localDecl.Declaration.Variables)
                {
                    bool mut = v.Initializer != null && ContainsSyncedMutation(v.Initializer.Value, syncedFields, locals, result);
                    bool ser = v.Initializer != null && ContainsSerializerCall(v.Initializer.Value, unconditionalHelpers);
                    if (mut) dirtyIn = true;
                    if (ser) dirtyIn = false;
                    locals.Add(v.Identifier.ValueText);
                }
                return dirtyIn;
            }

            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                bool mut = ContainsSyncedMutation(exprStmt.Expression, syncedFields, locals, result);
                bool ser = ContainsSerializerCall(exprStmt.Expression, unconditionalHelpers);
                if (mut) dirtyIn = true;
                if (ser) dirtyIn = false;
                return dirtyIn;
            }

            if (stmt is ReturnStatementSyntax retStmt)
            {
                if (retStmt.Expression != null)
                {
                    if (ContainsSyncedMutation(retStmt.Expression, syncedFields, locals, result)) dirtyIn = true;
                    if (ContainsSerializerCall(retStmt.Expression, unconditionalHelpers)) dirtyIn = false;
                }

                if (dirtyIn)
                {
                    result.HasUnflushedSync = true;
                    if (retStmt.Parent is BlockSyntax)
                    {
                        result.Edits.Add(new EditAction { Kind = EditKind.InsertBeforeReturn, Target = retStmt });
                    }
                    else
                    {
                        result.Edits.Add(new EditAction { Kind = EditKind.WrapBracelessReturnWithPrepend, Target = retStmt });
                    }
                }
                return false;
            }

            if (stmt is BlockSyntax block)
            {
                return AnalyzeBlock(block, dirtyIn, syncedFields, locals, unconditionalHelpers, result, out specializedBranchTail);
            }

            if (stmt is IfStatementSyntax ifStmt)
            {
                bool condMut = ContainsSyncedMutation(ifStmt.Condition, syncedFields, locals, result);
                bool condSer = ContainsSerializerCall(ifStmt.Condition, unconditionalHelpers);
                if (condMut) dirtyIn = true;
                if (condSer) dirtyIn = false;

                bool thenDirty = AnalyzeEmbeddedBranch(ifStmt.Statement, dirtyIn, syncedFields, locals, unconditionalHelpers, result);
                bool elseDirty = ifStmt.Else != null
                    ? AnalyzeEmbeddedBranch(ifStmt.Else.Statement, dirtyIn, syncedFields, locals, unconditionalHelpers, result)
                    : dirtyIn;

                if (!dirtyIn && thenDirty && !elseDirty && !(ifStmt.Statement is BlockSyntax) && !BranchContainsReturn(ifStmt.Statement))
                {
                    specializedBranchTail = new EditAction
                    {
                        Kind = EditKind.WrapBracelessBranchWithAppend,
                        Target = ifStmt.Statement
                    };
                }
                else if (!dirtyIn && !thenDirty && elseDirty && ifStmt.Else != null && !(ifStmt.Else.Statement is BlockSyntax) && !BranchContainsReturn(ifStmt.Else.Statement))
                {
                    specializedBranchTail = new EditAction
                    {
                        Kind = EditKind.WrapBracelessBranchWithAppend,
                        Target = ifStmt.Else.Statement
                    };
                }

                return thenDirty || elseDirty;
            }

            if (stmt is ForStatementSyntax forStmt)
            {
                var loopLocals = new HashSet<string>(locals, StringComparer.Ordinal);
                if (forStmt.Declaration != null)
                {
                    foreach (VariableDeclaratorSyntax v in forStmt.Declaration.Variables)
                    {
                        if (v.Initializer != null && ContainsSyncedMutation(v.Initializer.Value, syncedFields, loopLocals, result))
                        {
                            dirtyIn = true;
                        }
                        loopLocals.Add(v.Identifier.ValueText);
                    }
                }
                if (forStmt.Condition != null && ContainsSyncedMutation(forStmt.Condition, syncedFields, loopLocals, result))
                {
                    dirtyIn = true;
                }
                bool bodyDirty = AnalyzeEmbeddedBranch(forStmt.Statement, dirtyIn, syncedFields, loopLocals, unconditionalHelpers, result);
                return dirtyIn || bodyDirty;
            }

            if (stmt is ForEachStatementSyntax foreachStmt)
            {
                var loopLocals = new HashSet<string>(locals, StringComparer.Ordinal);
                if (ContainsSyncedMutation(foreachStmt.Expression, syncedFields, loopLocals, result)) dirtyIn = true;
                loopLocals.Add(foreachStmt.Identifier.ValueText);
                bool bodyDirty = AnalyzeEmbeddedBranch(foreachStmt.Statement, dirtyIn, syncedFields, loopLocals, unconditionalHelpers, result);
                return dirtyIn || bodyDirty;
            }

            if (stmt is WhileStatementSyntax whileStmt)
            {
                if (ContainsSyncedMutation(whileStmt.Condition, syncedFields, locals, result)) dirtyIn = true;
                bool bodyDirty = AnalyzeEmbeddedBranch(whileStmt.Statement, dirtyIn, syncedFields, locals, unconditionalHelpers, result);
                return dirtyIn || bodyDirty;
            }

            if (stmt is DoStatementSyntax doStmt)
            {
                bool bodyDirty = AnalyzeEmbeddedBranch(doStmt.Statement, dirtyIn, syncedFields, locals, unconditionalHelpers, result);
                if (ContainsSyncedMutation(doStmt.Condition, syncedFields, locals, result)) bodyDirty = true;
                return bodyDirty;
            }

            if (stmt is SwitchStatementSyntax switchStmt)
            {
                if (ContainsSyncedMutation(switchStmt.Expression, syncedFields, locals, result)) dirtyIn = true;
                bool anyDirtyOut = false;
                bool hasDefault = false;

                foreach (SwitchSectionSyntax section in switchStmt.Sections)
                {
                    if (section.Labels.Any(l => l is DefaultSwitchLabelSyntax)) hasDefault = true;
                    var secLocals = new HashSet<string>(locals, StringComparer.Ordinal);
                    bool secDirty = dirtyIn;
                    foreach (StatementSyntax secStmt in section.Statements)
                    {
                        if (secStmt is BreakStatementSyntax) break;
                        secDirty = AnalyzeStatement(secStmt, secDirty, syncedFields, secLocals, unconditionalHelpers, result, out _);
                    }
                    if (secDirty) anyDirtyOut = true;
                }

                return anyDirtyOut || (!hasDefault && dirtyIn);
            }

            // Fallback for other statements (e.g. using/lock): scan conservatively.
            if (InspectAnyMutationInNode(stmt, syncedFields, locals, result))
            {
                dirtyIn = true;
            }
            if (stmt.DescendantNodes().OfType<ExpressionSyntax>().Any(e => ContainsSerializerCall(e, unconditionalHelpers)))
            {
                dirtyIn = false;
            }
            return dirtyIn;
        }

        private static bool AnalyzeEmbeddedBranch(
            StatementSyntax branch,
            bool dirtyIn,
            HashSet<string> syncedFields,
            HashSet<string> outerLocals,
            HashSet<string> unconditionalHelpers,
            MethodAnalysis result)
        {
            var branchLocals = new HashSet<string>(outerLocals, StringComparer.Ordinal);
            return AnalyzeStatement(branch, dirtyIn, syncedFields, branchLocals, unconditionalHelpers, result, out _);
        }

        private static bool BranchContainsReturn(StatementSyntax stmt)
        {
            return stmt is ReturnStatementSyntax || stmt.DescendantNodes().OfType<ReturnStatementSyntax>().Any();
        }

        private static bool StatementMutates(StatementSyntax stmt, HashSet<string> syncedFields, HashSet<string> locals)
        {
            var probe = new MethodAnalysis();
            return InspectAnyMutationInNode(stmt, syncedFields, locals, probe);
        }

        private static bool ContainsSyncedMutation(
            ExpressionSyntax expr,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            MethodAnalysis result)
        {
            if (expr == null) return false;
            bool found = false;
            foreach (ExpressionSyntax node in expr.DescendantNodesAndSelf().OfType<ExpressionSyntax>())
            {
                if (IsDirectSyncedMutationExpression(node, syncedFields, locals, result))
                {
                    found = true;
                }
            }
            return found;
        }

        private static bool IsDirectSyncedMutationExpression(
            ExpressionSyntax node,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            MethodAnalysis result)
        {
            ExpressionSyntax targetExpr = null;

            if (node is AssignmentExpressionSyntax assign)
            {
                targetExpr = assign.Left;
            }
            else if (node is PrefixUnaryExpressionSyntax prefix &&
                     (prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression)))
            {
                targetExpr = prefix.Operand;
            }
            else if (node is PostfixUnaryExpressionSyntax postfix &&
                     (postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression)))
            {
                targetExpr = postfix.Operand;
            }
            else if (node.Parent is ArgumentSyntax arg &&
                     (arg.RefOrOutKeyword.IsKind(SyntaxKind.RefKeyword) || arg.RefOrOutKeyword.IsKind(SyntaxKind.OutKeyword)))
            {
                targetExpr = node;
            }

            if (targetExpr == null) return false;

            string fieldName = ResolveFieldName(targetExpr, locals);
            if (string.IsNullOrEmpty(fieldName) || !syncedFields.Contains(fieldName))
            {
                return false;
            }

            result.MutatedFields.Add(fieldName);
            int line = targetExpr.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (result.FirstMutationLine == 0 || line < result.FirstMutationLine)
            {
                result.FirstMutationLine = line;
            }
            return true;
        }

        private static string ResolveFieldName(ExpressionSyntax expr, HashSet<string> locals)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
            {
                expr = paren.Expression;
            }

            if (expr is ElementAccessExpressionSyntax elem)
            {
                expr = elem.Expression;
            }

            if (expr is IdentifierNameSyntax ident)
            {
                string name = ident.Identifier.ValueText;
                return locals.Contains(name) ? null : name;
            }

            if (expr is MemberAccessExpressionSyntax member &&
                (member.Expression is ThisExpressionSyntax || member.Expression is BaseExpressionSyntax))
            {
                return member.Name.Identifier.ValueText;
            }

            return null;
        }

        private static bool ContainsSerializerCall(ExpressionSyntax expr, HashSet<string> unconditionalHelpers)
        {
            if (expr == null) return false;
            foreach (InvocationExpressionSyntax inv in expr.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                string calledName = ExtractSelfMethodName(inv);
                if (string.IsNullOrEmpty(calledName)) continue;
                if (string.Equals(calledName, "RequestSerialization", StringComparison.Ordinal) ||
                    unconditionalHelpers.Contains(calledName))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ExtractSelfMethodName(InvocationExpressionSyntax inv)
        {
            if (inv.Expression is IdentifierNameSyntax ident)
            {
                return ident.Identifier.ValueText;
            }
            if (inv.Expression is MemberAccessExpressionSyntax member &&
                (member.Expression is ThisExpressionSyntax || member.Expression is BaseExpressionSyntax))
            {
                return member.Name.Identifier.ValueText;
            }
            return null;
        }

        private static HashSet<string> BuildUnconditionalSerializerSet(ClassInfo cls, ProjectTypeIndex index)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<MethodDeclarationSyntax> allMethods = index.GetAllMethods(cls);
            bool changed = true;
            int guard = 0;

            while (changed && guard++ < 16)
            {
                changed = false;
                foreach (MethodDeclarationSyntax method in allMethods)
                {
                    string name = method.Identifier.ValueText;
                    if (set.Contains(name)) continue;
                    if (method.Body != null && StatementAlwaysSerializes(method.Body, set))
                    {
                        set.Add(name);
                        changed = true;
                    }
                }
            }

            return set;
        }

        private static bool StatementAlwaysSerializes(StatementSyntax stmt, HashSet<string> helpers)
        {
            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                return ContainsSerializerCall(exprStmt.Expression, helpers);
            }
            if (stmt is BlockSyntax block)
            {
                foreach (StatementSyntax inner in block.Statements)
                {
                    if (inner is ReturnStatementSyntax ret)
                    {
                        return ret.Expression != null && ContainsSerializerCall(ret.Expression, helpers);
                    }
                    if (StatementAlwaysSerializes(inner, helpers))
                    {
                        return true;
                    }
                }
                return false;
            }
            if (stmt is IfStatementSyntax ifStmt)
            {
                return ifStmt.Else != null &&
                       StatementAlwaysSerializes(ifStmt.Statement, helpers) &&
                       StatementAlwaysSerializes(ifStmt.Else.Statement, helpers);
            }
            return false;
        }

        private sealed class MethodFixRewriter : CSharpSyntaxRewriter
        {
            private readonly MethodDeclarationSyntax _targetMethod;
            private readonly Dictionary<SyntaxNode, EditKind> _editsByNode;
            private readonly string _eol;

            public MethodFixRewriter(MethodDeclarationSyntax targetMethod, List<EditAction> edits, string eol)
            {
                _targetMethod = targetMethod;
                _eol = eol;
                _editsByNode = new Dictionary<SyntaxNode, EditKind>();
                foreach (EditAction edit in edits)
                {
                    if (edit.Target != null && !_editsByNode.ContainsKey(edit.Target))
                    {
                        _editsByNode[edit.Target] = edit.Kind;
                    }
                }
            }

            public override SyntaxNode VisitMethodDeclaration(MethodDeclarationSyntax node)
            {
                if (node != _targetMethod) return node;
                return base.VisitMethodDeclaration(node);
            }

            public override SyntaxNode VisitBlock(BlockSyntax node)
            {
                BlockSyntax visited = (BlockSyntax)base.VisitBlock(node);
                var newStatements = new List<StatementSyntax>();

                int origCount = node.Statements.Count;
                for (int i = 0; i < origCount; i++)
                {
                    StatementSyntax origStmt = node.Statements[i];
                    StatementSyntax updatedStmt = visited.Statements[i];

                    if (_editsByNode.TryGetValue(origStmt, out EditKind kind) && kind == EditKind.InsertBeforeReturn)
                    {
                        string indent = ExtractIndent(origStmt.GetLeadingTrivia());
                        SyntaxTriviaList leadingComments = StripTrailingIndent(origStmt.GetLeadingTrivia());

                        StatementSyntax req = CreateRequestSerializationStatement(leadingComments, indent);
                        StatementSyntax cleanReturn = updatedStmt.WithLeadingTrivia(SyntaxFactory.Whitespace(indent));

                        newStatements.Add(req);
                        newStatements.Add(cleanReturn);
                    }
                    else
                    {
                        newStatements.Add(updatedStmt);
                    }
                }

                if (_editsByNode.TryGetValue(node, out EditKind blockKind) && blockKind == EditKind.AppendToBlock)
                {
                    string blockIndent = ExtractIndent(node.CloseBraceToken.LeadingTrivia);
                    string stmtIndent = newStatements.Count > 0
                        ? ExtractIndent(newStatements[newStatements.Count - 1].GetLeadingTrivia())
                        : blockIndent + "    ";

                    if (newStatements.Count > 0)
                    {
                        int lastIdx = newStatements.Count - 1;
                        newStatements[lastIdx] = EnsureEndsWithEol(newStatements[lastIdx]);
                    }

                    StatementSyntax req = CreateRequestSerializationStatement(SyntaxFactory.TriviaList(), stmtIndent);
                    newStatements.Add(req);
                }

                return visited.WithStatements(SyntaxFactory.List(newStatements));
            }

            public override SyntaxNode VisitIfStatement(IfStatementSyntax node)
            {
                IfStatementSyntax visited = (IfStatementSyntax)base.VisitIfStatement(node);

                if (node.Statement != null && _editsByNode.TryGetValue(node.Statement, out EditKind thenKind))
                {
                    BlockSyntax wrapped = WrapBracelessStatement(node.Statement, visited.Statement, node.IfKeyword.LeadingTrivia, thenKind);
                    visited = visited.WithStatement(wrapped);
                    visited = EnsureCloseParenEndsWithEol(visited);
                }

                if (node.Else != null && node.Else.Statement != null &&
                    _editsByNode.TryGetValue(node.Else.Statement, out EditKind elseKind))
                {
                    BlockSyntax wrapped = WrapBracelessStatement(node.Else.Statement, visited.Else.Statement, node.Else.ElseKeyword.LeadingTrivia, elseKind);
                    ElseClauseSyntax newElse = visited.Else.WithStatement(wrapped);
                    if (!EndsWithEol(newElse.ElseKeyword.TrailingTrivia))
                    {
                        newElse = newElse.WithElseKeyword(
                            newElse.ElseKeyword.WithTrailingTrivia(SyntaxFactory.EndOfLine(_eol)));
                    }
                    visited = visited.WithElse(newElse);
                }

                return visited;
            }

            private BlockSyntax WrapBracelessStatement(
                StatementSyntax origStmt,
                StatementSyntax visitedStmt,
                SyntaxTriviaList parentLeading,
                EditKind kind)
            {
                string parentIndent = ExtractIndent(parentLeading);
                string stmtIndent = ExtractIndent(origStmt.GetLeadingTrivia());
                if (string.IsNullOrEmpty(stmtIndent) || stmtIndent.Length <= parentIndent.Length)
                {
                    stmtIndent = parentIndent + "    ";
                }

                SyntaxTriviaList origComments = StripTrailingIndent(origStmt.GetLeadingTrivia());
                var innerStatements = new List<StatementSyntax>();

                if (kind == EditKind.WrapBracelessReturnWithPrepend)
                {
                    StatementSyntax req = CreateRequestSerializationStatement(origComments, stmtIndent);
                    StatementSyntax cleanRet = EnsureEndsWithEol(visitedStmt.WithLeadingTrivia(SyntaxFactory.Whitespace(stmtIndent)));
                    innerStatements.Add(req);
                    innerStatements.Add(cleanRet);
                }
                else
                {
                    SyntaxTriviaList firstLeading = origComments.Add(SyntaxFactory.Whitespace(stmtIndent));
                    StatementSyntax inner = EnsureEndsWithEol(visitedStmt.WithLeadingTrivia(firstLeading));
                    StatementSyntax req = CreateRequestSerializationStatement(SyntaxFactory.TriviaList(), stmtIndent);
                    innerStatements.Add(inner);
                    innerStatements.Add(req);
                }

                SyntaxToken openBrace = SyntaxFactory.Token(
                    SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(parentIndent)),
                    SyntaxKind.OpenBraceToken,
                    SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(_eol)));

                SyntaxToken closeBrace = SyntaxFactory.Token(
                    SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(parentIndent)),
                    SyntaxKind.CloseBraceToken,
                    SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(_eol)));

                return SyntaxFactory.Block(openBrace, SyntaxFactory.List(innerStatements), closeBrace);
            }

            private IfStatementSyntax EnsureCloseParenEndsWithEol(IfStatementSyntax ifStmt)
            {
                if (EndsWithEol(ifStmt.CloseParenToken.TrailingTrivia)) return ifStmt;
                return ifStmt.WithCloseParenToken(
                    ifStmt.CloseParenToken.WithTrailingTrivia(SyntaxFactory.EndOfLine(_eol)));
            }

            private StatementSyntax CreateRequestSerializationStatement(SyntaxTriviaList leadingComments, string indent)
            {
                SyntaxTriviaList leading = leadingComments.Add(SyntaxFactory.Whitespace(indent));
                return SyntaxFactory.ExpressionStatement(
                        SyntaxFactory.InvocationExpression(
                            SyntaxFactory.IdentifierName("RequestSerialization")))
                    .WithLeadingTrivia(leading)
                    .WithTrailingTrivia(SyntaxFactory.EndOfLine(_eol));
            }

            private StatementSyntax EnsureEndsWithEol(StatementSyntax stmt)
            {
                SyntaxTriviaList trailing = stmt.GetTrailingTrivia();
                if (EndsWithEol(trailing)) return stmt;
                return stmt.WithTrailingTrivia(trailing.Add(SyntaxFactory.EndOfLine(_eol)));
            }

            private static bool EndsWithEol(SyntaxTriviaList trivia)
            {
                return trivia.Count > 0 && trivia[trivia.Count - 1].IsKind(SyntaxKind.EndOfLineTrivia);
            }

            private static string ExtractIndent(SyntaxTriviaList trivia)
            {
                for (int i = trivia.Count - 1; i >= 0; i--)
                {
                    if (trivia[i].IsKind(SyntaxKind.WhitespaceTrivia))
                    {
                        return trivia[i].ToFullString();
                    }
                    if (trivia[i].IsKind(SyntaxKind.EndOfLineTrivia))
                    {
                        return string.Empty;
                    }
                }
                return string.Empty;
            }

            private static SyntaxTriviaList StripTrailingIndent(SyntaxTriviaList trivia)
            {
                if (trivia.Count > 0 && trivia[trivia.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    return SyntaxFactory.TriviaList(trivia.Take(trivia.Count - 1));
                }
                return trivia;
            }
        }
    }
}

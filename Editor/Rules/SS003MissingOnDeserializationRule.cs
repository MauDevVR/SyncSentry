using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Rules
{
    public sealed class SS003MissingOnDeserializationRule : ISyncRule
    {
        public string RuleId => "SS003";

        private static readonly HashSet<string> CallbackMethodNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy",
            "Update", "LateUpdate", "FixedUpdate", "PostLateUpdate",
            "Interact", "OnPickup", "OnDrop", "OnPickupUseDown", "OnPickupUseUp",
            "OnPreSerialization", "OnDeserialization", "OnPostSerialization",
            "OnOwnershipTransferred", "OnOwnershipRequest", "OnMasterTransferred",
            "OnPlayerJoined", "OnPlayerLeft", "OnPlayerRestored"
        };

        private static readonly HashSet<string> FrameLoopMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "Update", "LateUpdate", "FixedUpdate"
        };

        public IEnumerable<SyncFinding> Analyze(SourceDocument doc, ClassInfo cls, ProjectTypeIndex index)
        {
            List<string> candidateFields = GetCandidateSyncedFields(cls, index);
            if (candidateFields.Count == 0) yield break;

            SyncModeKind syncMode = index.ResolveSyncMode(cls);
            if (syncMode == SyncModeKind.None || syncMode == SyncModeKind.NoVariableSync || syncMode == SyncModeKind.Unknown)
            {
                yield break;
            }

            List<string> missingFields = FindUnhandledSyncedFields(cls, index, candidateFields, syncMode, out MethodDeclarationSyntax existingOnDeser);
            if (missingFields.Count == 0) yield break;

            bool expressionBodiedOnDeser = existingOnDeser != null && existingOnDeser.Body == null;
            FixSafety safety = expressionBodiedOnDeser ? FixSafety.Manual : FixSafety.RequiresApproval;

            int line = existingOnDeser != null
                ? existingOnDeser.GetLocation().GetLineSpan().StartLinePosition.Line + 1
                : cls.Declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

            string fieldsList = string.Join(", ", missingFields);
            string reason = existingOnDeser == null
                ? $"Class {cls.Name} declares [UdonSynced] field(s) ({fieldsList}) without OnDeserialization() or [FieldChangeCallback] to apply received state on remote clients."
                : $"OnDeserialization() in {cls.Name} does not read or apply [UdonSynced] field(s): {fieldsList}.";

            string suggestedFix = expressionBodiedOnDeser
                ? "Convert OnDeserialization() to a block body and update visuals/state for all synced fields."
                : "Generate/update OnDeserialization() to apply the synced state (reusing an existing visual helper or creating ApplySyncedState()).";

            yield return new SyncFinding
            {
                RuleId = RuleId,
                Severity = FindingSeverity.Warning,
                Safety = safety,
                FilePath = doc.FilePath,
                Line = line,
                ClassName = cls.Name,
                MemberName = existingOnDeser != null ? "OnDeserialization" : cls.Name,
                Reason = reason,
                SuggestedFix = suggestedFix,
                DiagnosticKey = $"{RuleId}:{cls.Name}"
            };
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

            List<string> candidateFields = GetCandidateSyncedFields(cls, index);
            if (candidateFields.Count == 0) return FixPreview.NoChange(doc.FilePath, doc.Content);

            SyncModeKind syncMode = index.ResolveSyncMode(cls);
            List<string> missingFields = FindUnhandledSyncedFields(cls, index, candidateFields, syncMode, out MethodDeclarationSyntax existingOnDeser);
            if (missingFields.Count == 0) return FixPreview.NoChange(doc.FilePath, doc.Content);
            if (existingOnDeser != null && existingOnDeser.Body == null) return FixPreview.NoChange(doc.FilePath, doc.Content);

            string eol = SyncSyntaxHelper.DetectEol(doc.Content);
            HashSet<string> allSyncedFields = index.GetAllSyncedFields(cls);

            MethodDeclarationSyntax existingHelper = FindBestExistingHelper(cls, index, missingFields, allSyncedFields);
            string helperName = existingHelper != null ? existingHelper.Identifier.ValueText : "ApplySyncedState";
            bool needsNewHelper = existingHelper == null && FindMethodInClass(cls, helperName) == null;

            List<StatementSyntax> extractedVisuals = needsNewHelper
                ? ExtractCleanVisualStatements(cls, missingFields, allSyncedFields)
                : new List<StatementSyntax>();

            string memberIndent = DetectMemberIndent(cls.Declaration);
            string bodyIndent = memberIndent + "    ";

            ClassDeclarationSyntax updatedClass = cls.Declaration;
            bool hasBaseOnDeser = HasBaseOnDeserialization(cls, index);

            if (existingOnDeser != null)
            {
                MethodDeclarationSyntax updatedOnDeser = AppendHelperCallToOnDeserialization(existingOnDeser, helperName, eol);
                updatedClass = updatedClass.ReplaceNode(existingOnDeser, updatedOnDeser);
            }
            else
            {
                MethodDeclarationSyntax createdOnDeser = BuildOnDeserializationMethod(helperName, hasBaseOnDeser, memberIndent, bodyIndent, eol);
                updatedClass = AppendMember(updatedClass, createdOnDeser, eol);
            }

            if (needsNewHelper)
            {
                MethodDeclarationSyntax createdHelper = BuildApplySyncedStateMethod(helperName, missingFields, extractedVisuals, memberIndent, bodyIndent, eol);
                updatedClass = AppendMember(updatedClass, createdHelper, eol);
            }

            SyntaxNode updatedRoot = doc.Tree.GetRoot().ReplaceNode(cls.Declaration, updatedClass);
            return FixPreview.FromUpdated(doc.FilePath, doc.Content, updatedRoot.ToFullString());
        }

        private static List<string> GetCandidateSyncedFields(ClassInfo cls, ProjectTypeIndex index)
        {
            var fields = new List<string>(cls.SyncedFields);
            var visited = new HashSet<string>(StringComparer.Ordinal) { cls.Name };
            ClassInfo parent = index.FindClass(cls.BaseTypeName);

            while (parent != null && visited.Add(parent.Name))
            {
                bool isAbstract = parent.Declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword));
                if (isAbstract)
                {
                    foreach (string f in parent.SyncedFields)
                    {
                        if (!fields.Contains(f)) fields.Add(f);
                    }
                }
                parent = index.FindClass(parent.BaseTypeName);
            }

            return fields;
        }

        private static List<string> FindUnhandledSyncedFields(
            ClassInfo cls,
            ProjectTypeIndex index,
            List<string> candidateFields,
            SyncModeKind syncMode,
            out MethodDeclarationSyntax ownOnDeser)
        {
            HashSet<string> callbacks = GetAllFieldChangeCallbacks(cls, index);
            HashSet<string> allSynced = index.GetAllSyncedFields(cls);
            ownOnDeser = FindOwnOnDeserialization(cls);

            var handled = new HashSet<string>(callbacks, StringComparer.Ordinal);
            IReadOnlyList<MethodDeclarationSyntax> allMethods = index.GetAllMethods(cls);

            if (ownOnDeser != null)
            {
                CollectReadFieldsTransitive(ownOnDeser, allSynced, allMethods, handled, new HashSet<string>(StringComparer.Ordinal));
            }

            // Include base OnDeserialization coverage when derived omits OnDeserialization or calls base.OnDeserialization().
            bool inheritsOrCallsBase = ownOnDeser == null || CallsBaseOnDeserialization(ownOnDeser);
            if (inheritsOrCallsBase)
            {
                foreach (MethodDeclarationSyntax baseOnDeser in GetBaseOnDeserializations(cls, index))
                {
                    CollectReadFieldsTransitive(baseOnDeser, allSynced, allMethods, handled, new HashSet<string>(StringComparer.Ordinal));
                }
            }

            if (syncMode == SyncModeKind.Continuous)
            {
                foreach (MethodDeclarationSyntax m in allMethods)
                {
                    if (FrameLoopMethods.Contains(m.Identifier.ValueText))
                    {
                        CollectReadFieldsTransitive(m, allSynced, allMethods, handled, new HashSet<string>(StringComparer.Ordinal));
                    }
                }
            }

            return candidateFields.Where(f => !handled.Contains(f)).ToList();
        }

        private static HashSet<string> GetAllFieldChangeCallbacks(ClassInfo cls, ProjectTypeIndex index)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ClassInfo current = cls;
            while (current != null && visited.Add(current.Name))
            {
                foreach (string f in current.FieldChangeCallbacks.Keys) result.Add(f);
                current = index.FindClass(current.BaseTypeName);
            }
            return result;
        }

        private static MethodDeclarationSyntax FindOwnOnDeserialization(ClassInfo cls)
        {
            return cls.Methods.FirstOrDefault(m =>
                string.Equals(m.Identifier.ValueText, "OnDeserialization", StringComparison.Ordinal) &&
                m.ParameterList.Parameters.Count == 0)
                ?? cls.Methods.FirstOrDefault(m =>
                    string.Equals(m.Identifier.ValueText, "OnDeserialization", StringComparison.Ordinal) &&
                    m.ParameterList.Parameters.Count == 1);
        }

        private static IEnumerable<MethodDeclarationSyntax> GetBaseOnDeserializations(ClassInfo cls, ProjectTypeIndex index)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { cls.Name };
            ClassInfo current = index.FindClass(cls.BaseTypeName);
            while (current != null && visited.Add(current.Name))
            {
                MethodDeclarationSyntax m = FindOwnOnDeserialization(current);
                if (m != null) yield return m;
                current = index.FindClass(current.BaseTypeName);
            }
        }

        private static bool HasBaseOnDeserialization(ClassInfo cls, ProjectTypeIndex index)
        {
            return GetBaseOnDeserializations(cls, index).Any();
        }

        private static bool CallsBaseOnDeserialization(MethodDeclarationSyntax method)
        {
            return method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax m &&
                m.Expression is BaseExpressionSyntax &&
                string.Equals(m.Name.Identifier.ValueText, "OnDeserialization", StringComparison.Ordinal));
        }

        private static void CollectReadFieldsTransitive(
            MethodDeclarationSyntax method,
            HashSet<string> allSynced,
            IReadOnlyList<MethodDeclarationSyntax> allMethods,
            HashSet<string> readFields,
            HashSet<string> visitedMethods)
        {
            if (method == null || !visitedMethods.Add(method.Identifier.ValueText)) return;

            HashSet<string> locals = CollectLocalNames(method);
            SyntaxNode root = (SyntaxNode)method.Body ?? method.ExpressionBody;
            if (root == null) return;

            foreach (ExpressionSyntax expr in root.DescendantNodesAndSelf().OfType<ExpressionSyntax>())
            {
                if (IsPureWriteTarget(expr)) continue;
                string field = SyncSyntaxHelper.ResolveFieldName(expr, locals);
                if (!string.IsNullOrEmpty(field) && allSynced.Contains(field))
                {
                    readFields.Add(field);
                }
            }

            foreach (InvocationExpressionSyntax inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                string called = SyncSyntaxHelper.ExtractSelfMethodName(inv);
                if (string.IsNullOrEmpty(called) || string.Equals(called, "OnDeserialization", StringComparison.Ordinal))
                {
                    continue;
                }

                MethodDeclarationSyntax target = allMethods.FirstOrDefault(m =>
                    string.Equals(m.Identifier.ValueText, called, StringComparison.Ordinal) &&
                    m.ParameterList.Parameters.Count == (inv.ArgumentList != null ? inv.ArgumentList.Arguments.Count : 0));
                if (target != null)
                {
                    CollectReadFieldsTransitive(target, allSynced, allMethods, readFields, visitedMethods);
                }
            }
        }

        private static bool IsPureWriteTarget(ExpressionSyntax expr)
        {
            if (expr.Parent is AssignmentExpressionSyntax assign &&
                assign.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                assign.Left == expr)
            {
                return true;
            }
            if (expr.Parent is MemberAccessExpressionSyntax member &&
                (member.Expression is ThisExpressionSyntax || member.Expression is BaseExpressionSyntax) &&
                member.Name == expr)
            {
                return true;
            }
            return false;
        }

        private static HashSet<string> CollectLocalNames(MethodDeclarationSyntax method)
        {
            var locals = new HashSet<string>(StringComparer.Ordinal);
            foreach (ParameterSyntax p in method.ParameterList.Parameters) locals.Add(p.Identifier.ValueText);
            foreach (VariableDeclaratorSyntax v in method.DescendantNodes().OfType<VariableDeclaratorSyntax>()) locals.Add(v.Identifier.ValueText);
            foreach (ForEachStatementSyntax fe in method.DescendantNodes().OfType<ForEachStatementSyntax>()) locals.Add(fe.Identifier.ValueText);
            return locals;
        }

        private static MethodDeclarationSyntax FindBestExistingHelper(
            ClassInfo cls,
            ProjectTypeIndex index,
            List<string> missingFields,
            HashSet<string> allSynced)
        {
            IReadOnlyList<MethodDeclarationSyntax> allMethods = index.GetAllMethods(cls);
            var missingSet = new HashSet<string>(missingFields, StringComparer.Ordinal);
            MethodDeclarationSyntax best = null;
            int bestCoverage = 0;

            foreach (MethodDeclarationSyntax m in allMethods)
            {
                string name = m.Identifier.ValueText;
                if (CallbackMethodNames.Contains(name)) continue;
                if (m.ParameterList.Parameters.Count != 0) continue;
                if (!(m.ReturnType is PredefinedTypeSyntax pt && pt.Keyword.IsKind(SyntaxKind.VoidKeyword))) continue;
                if (m.Body == null) continue;
                if (MethodMutatesOrSendsNetwork(m, allSynced)) continue;

                var read = new HashSet<string>(StringComparer.Ordinal);
                CollectReadFieldsTransitive(m, allSynced, allMethods, read, new HashSet<string>(StringComparer.Ordinal));
                int hits = read.Count(f => missingSet.Contains(f));
                if (hits > bestCoverage)
                {
                    bestCoverage = hits;
                    best = m;
                }
            }

            return best;
        }

        private static bool MethodMutatesOrSendsNetwork(MethodDeclarationSyntax method, HashSet<string> allSynced)
        {
            HashSet<string> locals = CollectLocalNames(method);
            foreach (ExpressionSyntax expr in method.DescendantNodes().OfType<ExpressionSyntax>())
            {
                if (SyncSyntaxHelper.TryGetDirectSyncedMutation(expr, allSynced, locals, out _, out _)) return true;
                if (expr is InvocationExpressionSyntax inv)
                {
                    if (SyncSyntaxHelper.IsNetworkingSetOwnerCall(inv)) return true;
                    string called = SyncSyntaxHelper.ExtractSelfMethodName(inv);
                    if (string.Equals(called, "RequestSerialization", StringComparison.Ordinal) ||
                        string.Equals(called, "SendCustomNetworkEvent", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static List<StatementSyntax> ExtractCleanVisualStatements(
            ClassInfo cls,
            List<string> missingFields,
            HashSet<string> allSynced)
        {
            var extracted = new List<StatementSyntax>();
            var seenNormalized = new HashSet<string>(StringComparer.Ordinal);
            var missingSet = new HashSet<string>(missingFields, StringComparer.Ordinal);

            foreach (MethodDeclarationSyntax method in cls.Methods)
            {
                string name = method.Identifier.ValueText;
                if (name == "OnDeserialization" || name == "OnPreSerialization" || name == "OnPostSerialization") continue;
                if (method.Body == null) continue;

                HashSet<string> locals = CollectLocalNames(method);
                foreach (StatementSyntax stmt in method.Body.Statements)
                {
                    if (!IsCleanVisualStatement(stmt, missingSet, allSynced, locals)) continue;

                    string key = stmt.NormalizeWhitespace().ToFullString();
                    if (seenNormalized.Add(key))
                    {
                        extracted.Add(stmt);
                    }
                }
            }

            return extracted;
        }

        private static bool IsCleanVisualStatement(
            StatementSyntax stmt,
            HashSet<string> missingSet,
            HashSet<string> allSynced,
            HashSet<string> methodLocals)
        {
            if (!(stmt is ExpressionStatementSyntax)) return false;

            bool readsMissing = false;
            foreach (SyntaxNode node in stmt.DescendantNodes())
            {
                if (node is ExpressionSyntax expr)
                {
                    if (SyncSyntaxHelper.TryGetDirectSyncedMutation(expr, allSynced, methodLocals, out _, out _)) return false;

                    if (expr is IdentifierNameSyntax id && !(id.Parent is MemberAccessExpressionSyntax ma && ma.Name == id))
                    {
                        if (methodLocals.Contains(id.Identifier.ValueText)) return false;
                    }

                    if (!IsPureWriteTarget(expr))
                    {
                        string field = SyncSyntaxHelper.ResolveFieldName(expr, methodLocals);
                        if (!string.IsNullOrEmpty(field) && missingSet.Contains(field)) readsMissing = true;
                    }
                }

                if (node is InvocationExpressionSyntax inv)
                {
                    if (SyncSyntaxHelper.IsNetworkingSetOwnerCall(inv)) return false;
                    string called = SyncSyntaxHelper.ExtractSelfMethodName(inv);
                    if (string.Equals(called, "RequestSerialization", StringComparison.Ordinal) ||
                        string.Equals(called, "SendCustomNetworkEvent", StringComparison.Ordinal) ||
                        string.Equals(called, "OnDeserialization", StringComparison.Ordinal))
                    {
                        return false;
                    }
                }
            }

            return readsMissing;
        }

        private static MethodDeclarationSyntax FindMethodInClass(ClassInfo cls, string name)
        {
            return cls.Methods.FirstOrDefault(m => string.Equals(m.Identifier.ValueText, name, StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax AppendHelperCallToOnDeserialization(MethodDeclarationSyntax onDeser, string helperName, string eol)
        {
            BlockSyntax body = onDeser.Body;
            string blockIndent = SyncSyntaxHelper.ExtractIndent(body.CloseBraceToken.LeadingTrivia);
            string stmtIndent = body.Statements.Count > 0
                ? SyncSyntaxHelper.ExtractIndent(body.Statements[body.Statements.Count - 1].GetLeadingTrivia())
                : blockIndent + "    ";

            var statements = body.Statements.ToList();
            if (statements.Count > 0)
            {
                statements[statements.Count - 1] = SyncSyntaxHelper.EnsureEndsWithEol(statements[statements.Count - 1], eol);
            }

            StatementSyntax callStmt = SyntaxFactory.ParseStatement($"{stmtIndent}{helperName}();{eol}");
            statements.Add(callStmt);
            return onDeser.WithBody(body.WithStatements(SyntaxFactory.List(statements)));
        }

        private static MethodDeclarationSyntax BuildOnDeserializationMethod(
            string helperName,
            bool callBase,
            string memberIndent,
            string bodyIndent,
            string eol)
        {
            string baseCall = callBase ? $"{bodyIndent}base.OnDeserialization();{eol}" : string.Empty;
            string code =
                $"{eol}" +
                $"{memberIndent}public override void OnDeserialization(){eol}" +
                $"{memberIndent}{{{eol}" +
                baseCall +
                $"{bodyIndent}{helperName}();{eol}" +
                $"{memberIndent}}}{eol}";
            return (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(code);
        }

        private static MethodDeclarationSyntax BuildApplySyncedStateMethod(
            string helperName,
            List<string> missingFields,
            List<StatementSyntax> extractedVisuals,
            string memberIndent,
            string bodyIndent,
            string eol)
        {
            var bodyLines = new List<string>();
            if (extractedVisuals.Count > 0)
            {
                foreach (StatementSyntax stmt in extractedVisuals)
                {
                    string clean = stmt.NormalizeWhitespace("    ", eol).ToFullString().Trim();
                    bodyLines.Add($"{bodyIndent}{clean}");
                }
            }
            else
            {
                bodyLines.Add($"{bodyIndent}// TODO (SyncSentry): Apply synced state ({string.Join(", ", missingFields)}) to visuals/UI.");
                foreach (string field in missingFields)
                {
                    bodyLines.Add($"{bodyIndent}if ((object){field} == null) {{ }}");
                }
            }

            string code =
                $"{eol}" +
                $"{memberIndent}private void {helperName}(){eol}" +
                $"{memberIndent}{{{eol}" +
                string.Join(eol, bodyLines) + eol +
                $"{memberIndent}}}{eol}";
            return (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(code);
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

        private static ClassDeclarationSyntax AppendMember(ClassDeclarationSyntax clsDecl, MemberDeclarationSyntax newMember, string eol)
        {
            var members = clsDecl.Members.ToList();
            if (members.Count > 0)
            {
                int last = members.Count - 1;
                SyntaxTriviaList trailing = members[last].GetTrailingTrivia();
                if (!SyncSyntaxHelper.EndsWithEol(trailing))
                {
                    members[last] = members[last].WithTrailingTrivia(trailing.Add(SyntaxFactory.EndOfLine(eol)));
                }
            }
            members.Add(newMember);
            return clsDecl.WithMembers(SyntaxFactory.List(members));
        }
    }
}

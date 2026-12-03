using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Rules
{
    public sealed class SS005ContinuousUnsupportedTypeRule : ISyncRule
    {
        public string RuleId => "SS005";

        public IEnumerable<SyncFinding> Analyze(SourceDocument doc, ClassInfo cls, ProjectTypeIndex index)
        {
            if (index.ResolveSyncMode(cls) != SyncModeKind.Continuous)
            {
                yield break;
            }

            Dictionary<string, string> fieldTypes = index.GetAllSyncedFieldTypes(cls);
            if (fieldTypes.Count == 0) yield break;

            var offending = new List<string>();
            bool hasArray = false;
            int firstLine = 0;

            foreach (KeyValuePair<string, string> kvp in fieldTypes)
            {
                SyncBudgetEstimator.EstimateTypeBytes(kvp.Value, out bool isArray, out bool isString, out bool isVarLen);
                if (!isArray && !isString && !isVarLen) continue;

                offending.Add($"{kvp.Value} {kvp.Key}");
                if (isArray) hasArray = true;
                if (firstLine == 0 && cls.SyncedFieldLines.TryGetValue(kvp.Key, out int line))
                {
                    firstLine = line;
                }
            }

            if (offending.Count == 0) yield break;

            FindingSeverity severity = hasArray ? FindingSeverity.Error : FindingSeverity.Warning;
            FixSafety safety = cls.ExplicitSyncMode == SyncModeKind.Continuous
                ? FixSafety.RequiresApproval
                : FixSafety.Manual;

            int reportLine = firstLine > 0
                ? firstLine
                : cls.Declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

            string list = string.Join(", ", offending);
            string reason = hasArray
                ? $"[UdonSynced] array/variable-length field(s) ({list}) used under BehaviourSyncMode.Continuous. VRChat Continuous sync does not support arrays and limits packets to ~200 B."
                : $"[UdonSynced] string/VRCUrl field(s) ({list}) used under BehaviourSyncMode.Continuous (~200 B limit, 2 B/char). Manual sync is strongly recommended.";

            string suggestedFix = safety == FixSafety.RequiresApproval
                ? "Switch [UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)] to BehaviourSyncMode.Manual (then add RequestSerialization() where values change)."
                : "Change the base/class [UdonBehaviourSyncMode] attribute to BehaviourSyncMode.Manual.";

            yield return new SyncFinding
            {
                RuleId = RuleId,
                Severity = severity,
                Safety = safety,
                FilePath = doc.FilePath,
                Line = reportLine,
                ClassName = cls.Name,
                MemberName = cls.Name,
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
            if (cls == null || cls.ExplicitSyncMode != SyncModeKind.Continuous)
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            var rewriter = new SwitchToManualRewriter(cls.Declaration);
            SyntaxNode updatedRoot = rewriter.Visit(doc.Tree.GetRoot());
            return FixPreview.FromUpdated(doc.FilePath, doc.Content, updatedRoot.ToFullString());
        }

        private sealed class SwitchToManualRewriter : CSharpSyntaxRewriter
        {
            private readonly ClassDeclarationSyntax _targetClass;

            public SwitchToManualRewriter(ClassDeclarationSyntax targetClass)
            {
                _targetClass = targetClass;
            }

            public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node)
            {
                if (node != _targetClass) return node;

                SyntaxList<AttributeListSyntax> updatedLists = node.AttributeLists;
                for (int i = 0; i < updatedLists.Count; i++)
                {
                    AttributeListSyntax list = updatedLists[i];
                    for (int j = 0; j < list.Attributes.Count; j++)
                    {
                        AttributeSyntax attr = list.Attributes[j];
                        string attrName = attr.Name.ToString();
                        int dot = attrName.LastIndexOf('.');
                        string shortName = dot >= 0 ? attrName.Substring(dot + 1) : attrName;
                        if (shortName.EndsWith("Attribute", StringComparison.Ordinal))
                        {
                            shortName = shortName.Substring(0, shortName.Length - "Attribute".Length);
                        }

                        if (!string.Equals(shortName, "UdonBehaviourSyncMode", StringComparison.Ordinal) ||
                            attr.ArgumentList == null || attr.ArgumentList.Arguments.Count == 0)
                        {
                            continue;
                        }

                        AttributeArgumentSyntax arg = attr.ArgumentList.Arguments[0];
                        ExpressionSyntax newExpr = ReplaceContinuousExpression(arg.Expression);
                        if (newExpr != arg.Expression)
                        {
                            AttributeSyntax newAttr = attr.WithArgumentList(
                                attr.ArgumentList.WithArguments(attr.ArgumentList.Arguments.Replace(arg, arg.WithExpression(newExpr))));
                            AttributeListSyntax newList = list.WithAttributes(list.Attributes.Replace(attr, newAttr));
                            return node.WithAttributeLists(updatedLists.Replace(list, newList));
                        }
                    }
                }

                return node;
            }

            private static ExpressionSyntax ReplaceContinuousExpression(ExpressionSyntax expr)
            {
                if (expr is MemberAccessExpressionSyntax ma &&
                    string.Equals(ma.Name.Identifier.ValueText, "Continuous", StringComparison.Ordinal))
                {
                    return ma.WithName(SyntaxFactory.IdentifierName("Manual").WithTriviaFrom(ma.Name));
                }

                if (expr is IdentifierNameSyntax id &&
                    string.Equals(id.Identifier.ValueText, "Continuous", StringComparison.Ordinal))
                {
                    return SyntaxFactory.IdentifierName("Manual").WithTriviaFrom(id);
                }

                return expr;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Rules
{
    public sealed class SS006InvalidNetworkEventTargetRule : ISyncRule
    {
        public string RuleId => "SS006";

        public IEnumerable<SyncFinding> Analyze(SourceDocument doc, ClassInfo cls, ProjectTypeIndex index)
        {
            IReadOnlyList<MethodDeclarationSyntax> allMethods = index.GetAllMethods(cls);

            foreach (MethodDeclarationSyntax caller in cls.Methods)
            {
                SyntaxNode body = (SyntaxNode)caller.Body ?? caller.ExpressionBody;
                if (body == null) continue;

                foreach (InvocationExpressionSyntax inv in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (!IsSelfSendCustomNetworkEvent(inv, out string targetEventName))
                    {
                        continue;
                    }

                    int line = inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                    if (targetEventName.StartsWith("_", StringComparison.Ordinal))
                    {
                        yield return CreateFinding(
                            doc.FilePath, line, cls.Name, caller.Identifier.ValueText,
                            FixSafety.Manual,
                            $"SendCustomNetworkEvent(\"{targetEventName}\") cannot target methods starting with '_' (blocked by VRChat).",
                            "Rename the target method without a leading underscore and mark it public.");
                        continue;
                    }

                    List<MethodDeclarationSyntax> matches = allMethods
                        .Where(m => string.Equals(m.Identifier.ValueText, targetEventName, StringComparison.Ordinal))
                        .ToList();

                    if (matches.Count == 0)
                    {
                        yield return CreateFinding(
                            doc.FilePath, line, cls.Name, caller.Identifier.ValueText,
                            FixSafety.Manual,
                            $"SendCustomNetworkEvent targets '{targetEventName}', which does not exist in {cls.Name} (silent failure in VRChat).",
                            $"Add `public void {targetEventName}()` or fix the event name string.");
                        continue;
                    }

                    if (matches.Any(m => m.Modifiers.Any(SyntaxKind.PublicKeyword)))
                    {
                        continue;
                    }

                    bool isOwnMethod = cls.Methods.Any(m => string.Equals(m.Identifier.ValueText, targetEventName, StringComparison.Ordinal));
                    FixSafety safety = isOwnMethod ? FixSafety.Safe : FixSafety.Manual;

                    yield return CreateFinding(
                        doc.FilePath, line, cls.Name, caller.Identifier.ValueText,
                        safety,
                        $"SendCustomNetworkEvent targets '{targetEventName}', which is not public (VRChat silently ignores non-public network events).",
                        isOwnMethod
                            ? $"Change `{targetEventName}` visibility modifier to `public`."
                            : $"Make inherited method `{targetEventName}` public in its declaring base class.",
                        $"{RuleId}:{cls.Name}.{targetEventName}");
                }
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

            // Extract target method name from DiagnosticKey `SS006:Class.Method`.
            string key = finding.DiagnosticKey ?? string.Empty;
            int dot = key.LastIndexOf('.');
            string targetMethodName = dot >= 0 ? key.Substring(dot + 1) : string.Empty;
            if (string.IsNullOrEmpty(targetMethodName))
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            MethodDeclarationSyntax targetMethod = cls.Methods
                .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, targetMethodName, StringComparison.Ordinal));
            if (targetMethod == null || targetMethod.Modifiers.Any(SyntaxKind.PublicKeyword))
            {
                return FixPreview.NoChange(doc.FilePath, doc.Content);
            }

            MethodDeclarationSyntax updatedMethod = PromoteToPublic(targetMethod);
            SyntaxNode updatedRoot = doc.Tree.GetRoot().ReplaceNode(targetMethod, updatedMethod);
            return FixPreview.FromUpdated(doc.FilePath, doc.Content, updatedRoot.ToFullString());
        }

        private static MethodDeclarationSyntax PromoteToPublic(MethodDeclarationSyntax method)
        {
            SyntaxTokenList oldMods = method.Modifiers;
            var newMods = new List<SyntaxToken>();
            bool addedPublic = false;

            foreach (SyntaxToken mod in oldMods)
            {
                if (mod.IsKind(SyntaxKind.PrivateKeyword) ||
                    mod.IsKind(SyntaxKind.ProtectedKeyword) ||
                    mod.IsKind(SyntaxKind.InternalKeyword))
                {
                    if (!addedPublic)
                    {
                        newMods.Add(SyntaxFactory.Token(mod.LeadingTrivia, SyntaxKind.PublicKeyword, mod.TrailingTrivia));
                        addedPublic = true;
                    }
                    continue;
                }
                newMods.Add(mod);
            }

            if (addedPublic)
            {
                return method.WithModifiers(SyntaxFactory.TokenList(newMods));
            }

            if (oldMods.Count > 0)
            {
                SyntaxTriviaList lead = oldMods[0].LeadingTrivia;
                newMods[0] = newMods[0].WithLeadingTrivia(SyntaxTriviaList.Empty);
                newMods.Insert(0, SyntaxFactory.Token(lead, SyntaxKind.PublicKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)));
                return method.WithModifiers(SyntaxFactory.TokenList(newMods));
            }

            SyntaxTriviaList returnLead = method.ReturnType.GetLeadingTrivia();
            return method
                .WithReturnType(method.ReturnType.WithLeadingTrivia(SyntaxTriviaList.Empty))
                .WithModifiers(SyntaxFactory.TokenList(
                    SyntaxFactory.Token(returnLead, SyntaxKind.PublicKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space))));
        }

        private static bool IsSelfSendCustomNetworkEvent(InvocationExpressionSyntax inv, out string eventName)
        {
            eventName = null;
            if (inv.ArgumentList == null || inv.ArgumentList.Arguments.Count < 2) return false;

            string invokedName = null;
            if (inv.Expression is IdentifierNameSyntax id)
            {
                invokedName = id.Identifier.ValueText;
            }
            else if (inv.Expression is MemberAccessExpressionSyntax ma &&
                     (ma.Expression is ThisExpressionSyntax || ma.Expression is BaseExpressionSyntax))
            {
                // shortcut: skips calls on external UdonBehaviour fields because receiver type resolution requires full semantic binding
                invokedName = ma.Name.Identifier.ValueText;
            }

            if (!string.Equals(invokedName, "SendCustomNetworkEvent", StringComparison.Ordinal))
            {
                return false;
            }

            ExpressionSyntax arg = inv.ArgumentList.Arguments[1].Expression;
            if (arg is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
            {
                eventName = lit.Token.ValueText;
                return !string.IsNullOrEmpty(eventName);
            }

            if (arg is InvocationExpressionSyntax nameofInv &&
                nameofInv.Expression is IdentifierNameSyntax nameofId &&
                nameofId.Identifier.ValueText == "nameof" &&
                nameofInv.ArgumentList != null &&
                nameofInv.ArgumentList.Arguments.Count == 1)
            {
                string raw = nameofInv.ArgumentList.Arguments[0].Expression.ToString();
                int dot = raw.LastIndexOf('.');
                eventName = (dot >= 0 ? raw.Substring(dot + 1) : raw).Trim();
                return !string.IsNullOrEmpty(eventName);
            }

            return false;
        }

        private static SyncFinding CreateFinding(
            string filePath,
            int line,
            string className,
            string callerName,
            FixSafety safety,
            string reason,
            string suggestedFix,
            string diagnosticKey = null)
        {
            return new SyncFinding
            {
                RuleId = "SS006",
                Severity = FindingSeverity.Error,
                Safety = safety,
                FilePath = filePath,
                Line = line,
                ClassName = className,
                MemberName = callerName,
                Reason = reason,
                SuggestedFix = suggestedFix,
                DiagnosticKey = diagnosticKey ?? $"SS006:{className}.{callerName}:{line}"
            };
        }
    }
}

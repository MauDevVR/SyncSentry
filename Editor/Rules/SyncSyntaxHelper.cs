using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SyncSentry.Editor.Rules
{
    internal static class SyncSyntaxHelper
    {
        public static string DetectEol(string content)
        {
            return !string.IsNullOrEmpty(content) && content.Contains("\r\n") ? "\r\n" : "\n";
        }

        public static string ExtractIndent(SyntaxTriviaList trivia)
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

        public static SyntaxTriviaList StripTrailingIndent(SyntaxTriviaList trivia)
        {
            if (trivia.Count > 0 && trivia[trivia.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                return SyntaxFactory.TriviaList(trivia.Take(trivia.Count - 1));
            }
            return trivia;
        }

        public static bool EndsWithEol(SyntaxTriviaList trivia)
        {
            return trivia.Count > 0 && trivia[trivia.Count - 1].IsKind(SyntaxKind.EndOfLineTrivia);
        }

        public static StatementSyntax EnsureEndsWithEol(StatementSyntax stmt, string eol)
        {
            SyntaxTriviaList trailing = stmt.GetTrailingTrivia();
            if (EndsWithEol(trailing)) return stmt;
            return stmt.WithTrailingTrivia(trailing.Add(SyntaxFactory.EndOfLine(eol)));
        }

        public static string ResolveFieldName(ExpressionSyntax expr, HashSet<string> locals)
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
                return locals != null && locals.Contains(name) ? null : name;
            }

            if (expr is MemberAccessExpressionSyntax member &&
                (member.Expression is ThisExpressionSyntax || member.Expression is BaseExpressionSyntax))
            {
                return member.Name.Identifier.ValueText;
            }

            return null;
        }

        public static bool TryGetDirectSyncedMutation(
            ExpressionSyntax node,
            HashSet<string> syncedFields,
            HashSet<string> locals,
            out string fieldName,
            out SyntaxNode targetNode)
        {
            fieldName = null;
            targetNode = null;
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

            string resolved = ResolveFieldName(targetExpr, locals);
            if (string.IsNullOrEmpty(resolved) || !syncedFields.Contains(resolved))
            {
                return false;
            }

            fieldName = resolved;
            targetNode = targetExpr;
            return true;
        }

        public static string ExtractSelfMethodName(InvocationExpressionSyntax inv)
        {
            if (inv == null) return null;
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

        public static bool IsGameObjectExpression(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax p) expr = p.Expression;
            if (expr is IdentifierNameSyntax id)
            {
                return string.Equals(id.Identifier.ValueText, "gameObject", StringComparison.Ordinal);
            }
            if (expr is MemberAccessExpressionSyntax m && m.Expression is ThisExpressionSyntax)
            {
                return string.Equals(m.Name.Identifier.ValueText, "gameObject", StringComparison.Ordinal);
            }
            return false;
        }

        public static bool IsNetworkingCall(InvocationExpressionSyntax inv, string methodName)
        {
            if (inv == null || !(inv.Expression is MemberAccessExpressionSyntax member)) return false;
            if (!string.Equals(member.Name.Identifier.ValueText, methodName, StringComparison.Ordinal)) return false;
            string receiver = member.Expression.ToString();
            return string.Equals(receiver, "Networking", StringComparison.Ordinal) ||
                   receiver.EndsWith(".Networking", StringComparison.Ordinal);
        }

        public static bool IsNetworkingIsOwnerCall(ExpressionSyntax expr)
        {
            if (expr is InvocationExpressionSyntax inv && IsNetworkingCall(inv, "IsOwner"))
            {
                return inv.ArgumentList != null && inv.ArgumentList.Arguments.Count == 1 &&
                       IsGameObjectExpression(inv.ArgumentList.Arguments[0].Expression);
            }
            return false;
        }

        public static bool IsNetworkingSetOwnerCall(ExpressionSyntax expr)
        {
            if (expr is InvocationExpressionSyntax inv && IsNetworkingCall(inv, "SetOwner"))
            {
                return inv.ArgumentList != null && inv.ArgumentList.Arguments.Count == 2 &&
                       IsGameObjectExpression(inv.ArgumentList.Arguments[1].Expression);
            }
            return false;
        }

        public static CompilationUnitSyntax EnsureUsingDirective(CompilationUnitSyntax root, string namespaceName, string eol)
        {
            if (root == null || string.IsNullOrEmpty(namespaceName)) return root;

            bool alreadyPresent = root.Usings.Any(u =>
                u.Name != null && string.Equals(u.Name.ToString(), namespaceName, StringComparison.Ordinal));
            if (alreadyPresent) return root;

            UsingDirectiveSyntax newUsing = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(namespaceName))
                .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword).WithTrailingTrivia(SyntaxFactory.Space))
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(SyntaxFactory.EndOfLine(eol)));

            if (root.Usings.Count > 0)
            {
                var usings = root.Usings.ToList();
                int last = usings.Count - 1;
                if (!EndsWithEol(usings[last].GetTrailingTrivia()))
                {
                    usings[last] = usings[last].WithTrailingTrivia(usings[last].GetTrailingTrivia().Add(SyntaxFactory.EndOfLine(eol)));
                }
                usings.Add(newUsing);
                return root.WithUsings(SyntaxFactory.List(usings));
            }

            if (root.Members.Count > 0)
            {
                MemberDeclarationSyntax firstMember = root.Members[0];
                SyntaxTriviaList memberLeading = firstMember.GetLeadingTrivia();
                // Keep leading file comments above the inserted using directive when no usings existed.
                newUsing = newUsing.WithLeadingTrivia(memberLeading);
                root = root.ReplaceNode(firstMember, firstMember.WithLeadingTrivia(SyntaxFactory.EndOfLine(eol)));
            }

            return root.WithUsings(SyntaxFactory.SingletonList(newUsing));
        }

        public static BlockSyntax WrapBracelessStatement(
            StatementSyntax origStmt,
            StatementSyntax visitedStmt,
            SyntaxTriviaList parentLeading,
            string eol,
            IReadOnlyList<StatementSyntax> prepend,
            IReadOnlyList<StatementSyntax> append)
        {
            string parentIndent = ExtractIndent(parentLeading);
            string stmtIndent = ExtractIndent(origStmt.GetLeadingTrivia());
            if (string.IsNullOrEmpty(stmtIndent) || stmtIndent.Length <= parentIndent.Length)
            {
                stmtIndent = parentIndent + "    ";
            }

            SyntaxTriviaList origComments = StripTrailingIndent(origStmt.GetLeadingTrivia());
            var inner = new List<StatementSyntax>();

            if (prepend != null && prepend.Count > 0)
            {
                for (int i = 0; i < prepend.Count; i++)
                {
                    SyntaxTriviaList lead = i == 0 ? origComments : SyntaxFactory.TriviaList();
                    inner.Add(ApplyIndentAndEol(prepend[i], lead, stmtIndent, eol));
                }
                inner.Add(EnsureEndsWithEol(visitedStmt.WithLeadingTrivia(SyntaxFactory.Whitespace(stmtIndent)), eol));
            }
            else
            {
                SyntaxTriviaList firstLead = origComments.Add(SyntaxFactory.Whitespace(stmtIndent));
                inner.Add(EnsureEndsWithEol(visitedStmt.WithLeadingTrivia(firstLead), eol));
            }

            if (append != null)
            {
                for (int i = 0; i < append.Count; i++)
                {
                    inner.Add(ApplyIndentAndEol(append[i], SyntaxFactory.TriviaList(), stmtIndent, eol));
                }
            }

            SyntaxToken openBrace = SyntaxFactory.Token(
                SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(parentIndent)),
                SyntaxKind.OpenBraceToken,
                SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(eol)));

            SyntaxToken closeBrace = SyntaxFactory.Token(
                SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(parentIndent)),
                SyntaxKind.CloseBraceToken,
                SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(eol)));

            return SyntaxFactory.Block(openBrace, SyntaxFactory.List(inner), closeBrace);
        }

        public static StatementSyntax ApplyIndentAndEol(StatementSyntax stmt, SyntaxTriviaList leadingComments, string indent, string eol)
        {
            if (stmt is BlockSyntax)
            {
                return stmt;
            }

            string text = stmt.NormalizeWhitespace("    ", eol).ToFullString();
            string[] rawLines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < rawLines.Length; i++)
            {
                rawLines[i] = indent + rawLines[i];
            }
            string indented = string.Join(eol, rawLines) + eol;
            StatementSyntax reparsed = SyntaxFactory.ParseStatement(indented);
            if (leadingComments.Count > 0)
            {
                reparsed = reparsed.WithLeadingTrivia(leadingComments.AddRange(reparsed.GetLeadingTrivia()));
            }
            return reparsed;
        }
    }
}

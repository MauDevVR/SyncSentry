using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SyncSentry.Editor.Analysis
{
    public static class CommentSuppressor
    {
        private static readonly Regex DirectiveRegex = new Regex(
            @"//\s*syncsentry-(disable-next-line|disable-line|disable|restore)\b(.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool IsSuppressed(SourceDocument doc, int oneBasedLine, string ruleId)
        {
            if (doc == null || oneBasedLine <= 0 || string.IsNullOrEmpty(ruleId))
            {
                return false;
            }

            string[] lines = doc.Lines;
            if (oneBasedLine > lines.Length) return false;

            // Check block disable/restore up to the target line.
            var activeBlockRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool blockAll = false;

            for (int i = 0; i < oneBasedLine; i++)
            {
                Match match = DirectiveRegex.Match(lines[i]);
                if (!match.Success) continue;

                string kind = match.Groups[1].Value.ToLowerInvariant();
                string payload = match.Groups[2].Value;
                HashSet<string> targets = ParseRuleTargets(payload);

                if (kind == "disable")
                {
                    if (targets.Count == 0 || targets.Contains("ALL"))
                    {
                        blockAll = true;
                    }
                    else
                    {
                        foreach (string target in targets) activeBlockRules.Add(target);
                    }
                }
                else if (kind == "restore")
                {
                    if (targets.Count == 0 || targets.Contains("ALL"))
                    {
                        blockAll = false;
                        activeBlockRules.Clear();
                    }
                    else
                    {
                        foreach (string target in targets) activeBlockRules.Remove(target);
                    }
                }
            }

            if (blockAll || activeBlockRules.Contains(ruleId))
            {
                return true;
            }

            // Check same-line suppression.
            if (MatchesLineDirective(lines[oneBasedLine - 1], "disable-line", ruleId))
            {
                return true;
            }

            // Check previous-line suppression.
            if (oneBasedLine >= 2 && MatchesLineDirective(lines[oneBasedLine - 2], "disable-next-line", ruleId))
            {
                return true;
            }

            return false;
        }

        private static bool MatchesLineDirective(string lineText, string expectedKind, string ruleId)
        {
            Match match = DirectiveRegex.Match(lineText ?? string.Empty);
            if (!match.Success) return false;
            if (!string.Equals(match.Groups[1].Value, expectedKind, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            HashSet<string> targets = ParseRuleTargets(match.Groups[2].Value);
            return targets.Count == 0 || targets.Contains("ALL") || targets.Contains(ruleId);
        }

        private static HashSet<string> ParseRuleTargets(string payload)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(payload)) return result;

            int reasonSplit = payload.IndexOf("--", StringComparison.Ordinal);
            string head = reasonSplit >= 0 ? payload.Substring(0, reasonSplit) : payload;

            string[] tokens = head.Split(new[] { ',', ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                string trimmed = token.Trim();
                if (trimmed.Length > 0)
                {
                    result.Add(trimmed);
                }
            }

            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Reporting
{
    public static class ReportExporter
    {
        public static string ToDisplayPath(string filePath, string projectRoot = null)
        {
            if (string.IsNullOrEmpty(filePath)) return string.Empty;
            string normalized = filePath.Replace('\\', '/');

            if (!string.IsNullOrEmpty(projectRoot))
            {
                string rootNorm = Path.GetFullPath(projectRoot).Replace('\\', '/').TrimEnd('/') + "/";
                string fileNorm = Path.IsPathRooted(filePath)
                    ? Path.GetFullPath(filePath).Replace('\\', '/')
                    : normalized;

                if (fileNorm.StartsWith(rootNorm, StringComparison.OrdinalIgnoreCase))
                {
                    return fileNorm.Substring(rootNorm.Length);
                }
            }

            return normalized;
        }

        public static string BuildJson(IReadOnlyList<SyncFinding> findings, int scannedFiles, string projectRoot = null)
        {
            IReadOnlyList<SyncFinding> list = findings ?? Array.Empty<SyncFinding>();
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"tool\": \"SyncSentry\",");
            sb.AppendLine("  \"version\": \"0.1.0\",");
            sb.AppendLine($"  \"generatedAtUtc\": \"{EscapeJson(DateTime.UtcNow.ToString("O"))}\",");
            sb.AppendLine($"  \"scannedFiles\": {scannedFiles},");

            sb.AppendLine("  \"summary\": {");
            sb.AppendLine($"    \"total\": {list.Count},");
            AppendCountDictionary(sb, "byRule", GroupCounts(list.Select(f => f.RuleId), new[] { "SS001", "SS002", "SS003", "SS004" }), 4, true);
            AppendCountDictionary(sb, "bySeverity", GroupCounts(list.Select(f => f.Severity.ToString()), new[] { "Info", "Warning", "Error" }), 4, true);
            AppendCountDictionary(sb, "bySafety", GroupCounts(list.Select(f => f.Safety.ToString()), new[] { "Safe", "RequiresApproval", "Manual" }), 4, false);
            sb.AppendLine("  },");

            sb.AppendLine("  \"findings\": [");
            for (int i = 0; i < list.Count; i++)
            {
                SyncFinding f = list[i];
                string comma = i < list.Count - 1 ? "," : string.Empty;
                sb.AppendLine("    {");
                sb.AppendLine($"      \"ruleId\": \"{EscapeJson(f.RuleId)}\",");
                sb.AppendLine($"      \"severity\": \"{EscapeJson(f.Severity.ToString())}\",");
                sb.AppendLine($"      \"safety\": \"{EscapeJson(f.Safety.ToString())}\",");
                sb.AppendLine($"      \"file\": \"{EscapeJson(ToDisplayPath(f.FilePath, projectRoot))}\",");
                sb.AppendLine($"      \"line\": {f.Line},");
                sb.AppendLine($"      \"className\": \"{EscapeJson(f.ClassName)}\",");
                sb.AppendLine($"      \"memberName\": \"{EscapeJson(f.MemberName)}\",");
                sb.AppendLine($"      \"reason\": \"{EscapeJson(f.Reason)}\",");
                sb.AppendLine($"      \"suggestedFix\": \"{EscapeJson(f.SuggestedFix)}\"");
                sb.AppendLine($"    }}{comma}");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static string BuildMarkdown(IReadOnlyList<SyncFinding> findings, int scannedFiles, string projectRoot = null)
        {
            IReadOnlyList<SyncFinding> list = findings ?? Array.Empty<SyncFinding>();
            var sb = new StringBuilder();
            sb.AppendLine("# SyncSentry Analysis Report");
            sb.AppendLine();
            sb.AppendLine($"- **Generated (UTC):** {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
            sb.AppendLine($"- **Scanned Scripts:** {scannedFiles}");
            sb.AppendLine($"- **Total Findings:** {list.Count}");
            sb.AppendLine();

            Dictionary<string, int> byRule = GroupCounts(list.Select(f => f.RuleId), new[] { "SS001", "SS002", "SS003", "SS004" });
            Dictionary<string, int> bySafety = GroupCounts(list.Select(f => f.Safety.ToString()), new[] { "Safe", "RequiresApproval", "Manual" });

            sb.AppendLine("## Summary");
            sb.AppendLine();
            sb.AppendLine("| Rule | Count | | Safety | Count |");
            sb.AppendLine("|------|-------|-|--------|-------|");
            sb.AppendLine($"| SS001 | {byRule["SS001"]} | | Safe | {bySafety["Safe"]} |");
            sb.AppendLine($"| SS002 | {byRule["SS002"]} | | RequiresApproval | {bySafety["RequiresApproval"]} |");
            sb.AppendLine($"| SS003 | {byRule["SS003"]} | | Manual | {bySafety["Manual"]} |");
            sb.AppendLine($"| SS004 | {byRule["SS004"]} | | | |");
            sb.AppendLine();

            sb.AppendLine("## Findings");
            sb.AppendLine();
            if (list.Count == 0)
            {
                sb.AppendLine("No sync issues detected.");
                return sb.ToString();
            }

            sb.AppendLine("| Rule | Severity | Safety | Location | Member | Reason | Suggested Fix |");
            sb.AppendLine("|------|----------|--------|----------|--------|--------|---------------|");
            foreach (SyncFinding f in list)
            {
                string loc = $"{ToDisplayPath(f.FilePath, projectRoot)}:{f.Line}";
                string member = string.IsNullOrEmpty(f.MemberName) ? f.ClassName : $"{f.ClassName}.{f.MemberName}";
                sb.AppendLine(
                    $"| {EscapeMd(f.RuleId)} | {EscapeMd(f.Severity.ToString())} | {EscapeMd(f.Safety.ToString())} | `{EscapeMd(loc)}` | `{EscapeMd(member)}` | {EscapeMd(f.Reason)} | {EscapeMd(f.SuggestedFix)} |");
            }

            return sb.ToString();
        }

        private static Dictionary<string, int> GroupCounts(IEnumerable<string> values, string[] keys)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string k in keys) counts[k] = 0;
            foreach (string v in values)
            {
                if (string.IsNullOrEmpty(v)) continue;
                counts[v] = counts.TryGetValue(v, out int c) ? c + 1 : 1;
            }
            return counts;
        }

        private static void AppendCountDictionary(
            StringBuilder sb,
            string propName,
            Dictionary<string, int> counts,
            int indentSpaces,
            bool trailingComma)
        {
            string indent = new string(' ', indentSpaces);
            string innerIndent = new string(' ', indentSpaces + 2);
            sb.AppendLine($"{indent}\"{propName}\": {{");
            List<KeyValuePair<string, int>> items = counts.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                string comma = i < items.Count - 1 ? "," : string.Empty;
                sb.AppendLine($"{innerIndent}\"{EscapeJson(items[i].Key)}\": {items[i].Value}{comma}");
            }
            sb.AppendLine($"{indent}}}{(trailingComma ? "," : string.Empty)}");
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var sb = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append($"\\u{(int)c:x4}");
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static string EscapeMd(string value)
        {
            return string.IsNullOrEmpty(value)
                ? string.Empty
                : value.Replace("|", "\\|").Replace("\r\n", " ").Replace("\n", " ");
        }
    }
}

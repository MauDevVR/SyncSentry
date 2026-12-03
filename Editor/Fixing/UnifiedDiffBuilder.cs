using System;
using System.Collections.Generic;
using System.Text;

namespace SyncSentry.Editor.Fixing
{
    public static class UnifiedDiffBuilder
    {
        public static string Build(string filePath, string original, string updated, int contextLines = 3)
        {
            string[] a = SplitLines(original);
            string[] b = SplitLines(updated);
            int m = a.Length;
            int n = b.Length;

            int[,] dp = new int[m + 1, n + 1];
            for (int i = m - 1; i >= 0; i--)
            {
                for (int j = n - 1; j >= 0; j--)
                {
                    dp[i, j] = string.Equals(a[i], b[j], StringComparison.Ordinal)
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }

            var ops = new List<(char tag, int oldIdx, int newIdx, string text)>();
            int x = 0;
            int y = 0;
            while (x < m && y < n)
            {
                if (string.Equals(a[x], b[y], StringComparison.Ordinal))
                {
                    ops.Add((' ', x + 1, y + 1, a[x]));
                    x++;
                    y++;
                }
                else if (dp[x + 1, y] >= dp[x, y + 1])
                {
                    ops.Add(('-', x + 1, y + 1, a[x]));
                    x++;
                }
                else
                {
                    ops.Add(('+', x + 1, y + 1, b[y]));
                    y++;
                }
            }
            while (x < m)
            {
                ops.Add(('-', x + 1, y + 1, a[x]));
                x++;
            }
            while (y < n)
            {
                ops.Add(('+', x + 1, y + 1, b[y]));
                y++;
            }

            var changeIndices = new List<int>();
            for (int i = 0; i < ops.Count; i++)
            {
                if (ops[i].tag != ' ') changeIndices.Add(i);
            }

            if (changeIndices.Count == 0)
            {
                return string.Empty;
            }

            string displayPath = string.IsNullOrEmpty(filePath) ? "file.cs" : filePath.Replace('\\', '/');
            var sb = new StringBuilder();
            sb.Append("--- a/").AppendLine(displayPath);
            sb.Append("+++ b/").AppendLine(displayPath);

            int idx = 0;
            while (idx < changeIndices.Count)
            {
                int start = Math.Max(0, changeIndices[idx] - contextLines);
                int end = Math.Min(ops.Count - 1, changeIndices[idx] + contextLines);
                while (idx + 1 < changeIndices.Count && changeIndices[idx + 1] - contextLines <= end + 1)
                {
                    idx++;
                    end = Math.Min(ops.Count - 1, changeIndices[idx] + contextLines);
                }

                int oldStart = ops[start].oldIdx;
                int newStart = ops[start].newIdx;
                int oldCount = 0;
                int newCount = 0;
                for (int k = start; k <= end; k++)
                {
                    if (ops[k].tag != '+') oldCount++;
                    if (ops[k].tag != '-') newCount++;
                }

                sb.Append("@@ -").Append(oldStart).Append(',').Append(oldCount)
                  .Append(" +").Append(newStart).Append(',').Append(newCount).AppendLine(" @@");

                for (int k = start; k <= end; k++)
                {
                    sb.Append(ops[k].tag).AppendLine(ops[k].text);
                }

                idx++;
            }

            return sb.ToString();
        }

        private static string[] SplitLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }
    }
}

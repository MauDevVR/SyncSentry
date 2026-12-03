using System;
using System.Collections.Generic;
using System.Linq;
using SyncSentry.Editor.Analysis;

namespace SyncSentry.Editor.Fixing
{
    public static class FixBatchBuilder
    {
        public static List<FixPreview> BuildSafeBatch(
            IReadOnlyList<SourceDocument> docs,
            IReadOnlyList<SyncFinding> findings,
            SyncSentryAnalyzer analyzer)
        {
            var result = new List<FixPreview>();
            if (docs == null || findings == null || analyzer == null) return result;

            List<SyncFinding> safeFindings = findings
                .Where(f => f != null && f.Safety == FixSafety.Safe)
                .ToList();
            if (safeFindings.Count == 0) return result;

            var workingDocs = docs.Where(d => d != null).ToList();

            foreach (IGrouping<string, SyncFinding> group in safeFindings.GroupBy(f => f.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                int docIndex = workingDocs.FindIndex(d => string.Equals(d.FilePath, group.Key, StringComparison.OrdinalIgnoreCase));
                if (docIndex < 0) continue;

                string originalContent = workingDocs[docIndex].Content;
                string currentContent = originalContent;

                foreach (SyncFinding finding in group)
                {
                    FixPreview step = analyzer.BuildFix(workingDocs, finding);
                    if (step.HasChanges && step.SyntaxValid)
                    {
                        currentContent = step.UpdatedSource;
                        workingDocs[docIndex] = new SourceDocument(workingDocs[docIndex].FilePath, currentContent);
                    }
                }

                FixPreview combined = FixPreview.FromUpdated(workingDocs[docIndex].FilePath, originalContent, currentContent);
                if (combined.HasChanges)
                {
                    result.Add(combined);
                }
            }

            return result;
        }
    }
}

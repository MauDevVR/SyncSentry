using System;
using System.Collections.Generic;
using System.Linq;
using SyncSentry.Editor.Rules;

namespace SyncSentry.Editor.Analysis
{
    public sealed class SyncSentryAnalyzer
    {
        private readonly IReadOnlyList<ISyncRule> _rules;

        public SyncSentryAnalyzer(IEnumerable<ISyncRule> rules = null)
        {
            _rules = rules != null
                ? rules.ToList()
                : new List<ISyncRule>
                {
                    new SS001MissingOwnershipRule(),
                    new SS002MissingRequestSerializationRule(),
                    new SS003MissingOnDeserializationRule(),
                    new SS004NetworkInUpdateRule(),
                    new SS005ContinuousUnsupportedTypeRule(),
                    new SS006InvalidNetworkEventTargetRule()
                };
        }

        public IReadOnlyList<SyncFinding> Analyze(IEnumerable<SourceDocument> documents)
        {
            List<SourceDocument> docList = documents != null ? documents.Where(d => d != null).ToList() : new List<SourceDocument>();
            var index = new ProjectTypeIndex(docList);
            var findings = new List<SyncFinding>();

            foreach (SourceDocument doc in docList)
            {
                foreach (ClassInfo cls in index.GetClassesInDocument(doc))
                {
                    if (!index.InheritsFromUdonSharpBehaviour(cls))
                    {
                        continue;
                    }

                    foreach (ISyncRule rule in _rules)
                    {
                        foreach (SyncFinding finding in rule.Analyze(doc, cls, index))
                        {
                            if (!CommentSuppressor.IsSuppressed(doc, finding.Line, finding.RuleId))
                            {
                                findings.Add(finding);
                            }
                        }
                    }
                }
            }

            return findings
                .OrderBy(f => f.FilePath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.Line)
                .ThenBy(f => f.RuleId, StringComparer.Ordinal)
                .ThenBy(f => f.ClassName, StringComparer.Ordinal)
                .ThenBy(f => f.MemberName, StringComparer.Ordinal)
                .ToList();
        }

        public FixPreview BuildFix(IEnumerable<SourceDocument> documents, SyncFinding finding)
        {
            if (finding == null) return FixPreview.NoChange(string.Empty, string.Empty);

            List<SourceDocument> docList = documents != null ? documents.Where(d => d != null).ToList() : new List<SourceDocument>();
            SourceDocument targetDoc = docList.FirstOrDefault(d => string.Equals(d.FilePath, finding.FilePath, StringComparison.OrdinalIgnoreCase));
            if (targetDoc == null)
            {
                return FixPreview.NoChange(finding.FilePath, string.Empty);
            }

            ISyncRule rule = _rules.FirstOrDefault(r => string.Equals(r.RuleId, finding.RuleId, StringComparison.OrdinalIgnoreCase));
            if (rule == null)
            {
                return FixPreview.NoChange(targetDoc.FilePath, targetDoc.Content);
            }

            var index = new ProjectTypeIndex(docList);
            return rule.BuildFix(targetDoc, finding, index);
        }
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Fixing;
using SyncSentry.Editor.Reporting;
using SyncSentry.Editor.Rules;

namespace SyncSentry.Editor.Tests
{
    public sealed class ReportingAndBatchTests
    {
        [Test]
        public void BuildJson_EscapesStringsAndUsesRelativePaths()
        {
            string root = Path.Combine(Path.GetTempPath(), "SampleWorld");
            string file = Path.Combine(root, "Assets", "Scripts", "Door.cs");

            var findings = new[]
            {
                new SyncFinding
                {
                    RuleId = "SS002",
                    Severity = FindingSeverity.Warning,
                    Safety = FixSafety.Safe,
                    FilePath = file,
                    Line = 14,
                    ClassName = "Door",
                    MemberName = "Toggle",
                    Reason = "Missing \"RequestSerialization()\" after \\_open",
                    SuggestedFix = "Insert RequestSerialization();"
                }
            };

            string json = ReportExporter.BuildJson(findings, 3, root);
            StringAssert.Contains("\"tool\": \"SyncSentry\"", json);
            StringAssert.Contains("\"scannedFiles\": 3", json);
            StringAssert.Contains("\"total\": 1", json);
            StringAssert.Contains("\"SS002\": 1", json);
            StringAssert.Contains("\"file\": \"Assets/Scripts/Door.cs\"", json);
            StringAssert.Contains("\\\"RequestSerialization()\\\"", json);
            StringAssert.Contains("\\\\_open", json);
        }

        [Test]
        public void BuildMarkdown_ContainsSummaryAndFindingDetails()
        {
            string root = Path.Combine(Path.GetTempPath(), "SampleWorld");
            string file = Path.Combine(root, "Assets", "Scripts", "Score.cs");

            var findings = new[]
            {
                new SyncFinding
                {
                    RuleId = "SS001",
                    Severity = FindingSeverity.Warning,
                    Safety = FixSafety.RequiresApproval,
                    FilePath = file,
                    Line = 22,
                    ClassName = "Score",
                    MemberName = "AddPoint",
                    Reason = "Missing ownership",
                    SuggestedFix = "Add SetOwner"
                }
            };

            string md = ReportExporter.BuildMarkdown(findings, 5, root);
            StringAssert.Contains("# SyncSentry Analysis Report", md);
            StringAssert.Contains("| SS001 | 1 |", md);
            StringAssert.Contains("| RequiresApproval | 1 |", md);
            StringAssert.Contains("`Assets/Scripts/Score.cs:22`", md);
            StringAssert.Contains("`Score.AddPoint`", md);
        }

        [Test]
        public void BuildSafeBatch_FixesMultipleSafeFindingsInSameFile_IgnoresApprovalAndManual_AndIsIdempotent()
        {
            const string src = @"using UdonSharp;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class BatchSample : UdonSharpBehaviour
{
    [UdonSynced] private int _a;
    [UdonSynced] private int _b;

    public void First()
    {
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _a += 1;
    }

    public void Second()
    {
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _b += 1;
    }

    public void UnownedWrite()
    {
        _a = 5;
        RequestSerialization();
    }

    private void Update()
    {
        _b = 9;
    }

    public override void OnDeserialization()
    {
        if ((object)_a == null || (object)_b == null) { }
    }
}";

            var analyzer = new SyncSentryAnalyzer(new ISyncRule[]
            {
                new SS001MissingOwnershipRule(),
                new SS002MissingRequestSerializationRule(),
                new SS003MissingOnDeserializationRule(),
                new SS004NetworkInUpdateRule()
            });

            var docs = new List<SourceDocument> { new SourceDocument("Assets/Scripts/BatchSample.cs", src) };
            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);

            Assert.AreEqual(2, findings.Count(f => f.Safety == FixSafety.Safe), "Expected 2 Safe SS002 findings.");
            Assert.IsTrue(findings.Any(f => f.RuleId == "SS001" && f.Safety == FixSafety.RequiresApproval));
            Assert.IsTrue(findings.Any(f => f.RuleId == "SS002" && f.Safety == FixSafety.Manual && f.MemberName == "Update"));

            List<FixPreview> batch = FixBatchBuilder.BuildSafeBatch(docs, findings, analyzer);
            Assert.AreEqual(1, batch.Count);
            Assert.IsTrue(batch[0].HasChanges);
            Assert.IsTrue(batch[0].SyntaxValid, batch[0].SyntaxError);

            // Both Safe SS002 findings resolved; RequiresApproval (SS001) and Manual (Update) remain untouched.
            var updatedDocs = new List<SourceDocument> { new SourceDocument("Assets/Scripts/BatchSample.cs", batch[0].UpdatedSource) };
            IReadOnlyList<SyncFinding> remaining = analyzer.Analyze(updatedDocs);
            Assert.AreEqual(0, remaining.Count(f => f.Safety == FixSafety.Safe));
            Assert.IsTrue(remaining.Any(f => f.RuleId == "SS001" && f.Safety == FixSafety.RequiresApproval));
            Assert.IsTrue(remaining.Any(f => f.RuleId == "SS002" && f.Safety == FixSafety.Manual));

            // Idempotency: second batch run produces 0 changes.
            Assert.AreEqual(0, FixBatchBuilder.BuildSafeBatch(updatedDocs, remaining, analyzer).Count);
        }
    }
}

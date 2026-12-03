using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Fixing;
using SyncSentry.Editor.Rules;
using UnityEditor.PackageManager;

namespace SyncSentry.Editor.Tests
{
    public sealed class SS002RuleTests
    {
        private SyncSentryAnalyzer _analyzer;
        private string _fixturesDir;

        [SetUp]
        public void SetUp()
        {
            _analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS002MissingRequestSerializationRule() });
            PackageInfo pkg = PackageInfo.FindForAssembly(typeof(SS002RuleTests).Assembly);
            Assert.IsNotNull(pkg, "Could not resolve PackageInfo for SyncSentry.Editor.Tests.");
            _fixturesDir = Path.Combine(pkg.resolvedPath, "Tests", "Editor", "Fixtures", "SS002");
            Assert.IsTrue(Directory.Exists(_fixturesDir), $"Fixtures directory not found: {_fixturesDir}");
        }

        [TestCase("SimpleManual")]
        [TestCase("EarlyReturn")]
        [TestCase("BracelessIf")]
        [TestCase("BracelessIfEarlyReturn")]
        public void BeforeAfterFixture_FixesCleanly_AndIsIdempotent(string caseName)
        {
            string before = LoadFixture($"{caseName}_Before.cs.txt");
            string expectedAfter = LoadFixture($"{caseName}_After.cs.txt");

            var docs = new[] { new SourceDocument($"{caseName}.cs", before) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);

            Assert.AreEqual(1, findings.Count, $"Expected 1 finding for {caseName}");
            Assert.AreEqual("SS002", findings[0].RuleId);
            Assert.AreEqual(FixSafety.Safe, findings[0].Safety);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges, "Expected fix to produce changes.");
            Assert.IsTrue(preview.SyntaxValid, $"Expected valid syntax, got: {preview.SyntaxError}");
            Assert.AreEqual(NormalizeEol(expectedAfter), NormalizeEol(preview.UpdatedSource));

            // Re-analyze after fix: finding must disappear.
            var fixedDocs = new[] { new SourceDocument($"{caseName}.cs", preview.UpdatedSource) };
            IReadOnlyList<SyncFinding> afterFindings = _analyzer.Analyze(fixedDocs);
            Assert.AreEqual(0, afterFindings.Count, "Expected 0 SS002 findings after applying fix.");

            // Idempotency: running BuildFix again on the fixed source must be a no-op.
            FixPreview secondPreview = _analyzer.BuildFix(fixedDocs, findings[0]);
            Assert.IsFalse(secondPreview.HasChanges, "Applying fix twice must not produce further changes.");
            Assert.AreEqual(
                CountOccurrences(preview.UpdatedSource, "RequestSerialization"),
                CountOccurrences(secondPreview.UpdatedSource, "RequestSerialization"));
        }

        [Test]
        public void InheritanceFixture_ResolvesBaseSyncedFieldAndMode_AndIsIdempotent()
        {
            string baseSrc = LoadFixture("Inheritance_Base.cs.txt");
            string derivedBefore = LoadFixture("Inheritance_Derived_Before.cs.txt");
            string derivedAfter = LoadFixture("Inheritance_Derived_After.cs.txt");

            var docs = new[]
            {
                new SourceDocument("BaseSyncedBehaviour.cs", baseSrc),
                new SourceDocument("DerivedSyncedBehaviour.cs", derivedBefore)
            };

            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("DerivedSyncedBehaviour", findings[0].ClassName);
            Assert.AreEqual(FixSafety.Safe, findings[0].Safety);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            Assert.AreEqual(NormalizeEol(derivedAfter), NormalizeEol(preview.UpdatedSource));

            var fixedDocs = new[]
            {
                new SourceDocument("BaseSyncedBehaviour.cs", baseSrc),
                new SourceDocument("DerivedSyncedBehaviour.cs", preview.UpdatedSource)
            };
            Assert.AreEqual(0, _analyzer.Analyze(fixedDocs).Count);
            Assert.IsFalse(_analyzer.BuildFix(fixedDocs, findings[0]).HasChanges);
        }

        [TestCase("ContinuousSync_Valid.cs.txt")]
        [TestCase("ManualSync_Valid.cs.txt")]
        public void ValidFixtures_ProduceZeroFindings(string fixtureFile)
        {
            string src = LoadFixture(fixtureFile);
            var docs = new[] { new SourceDocument(fixtureFile, src) };

            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(0, findings.Count);
        }

        [Test]
        public void StartAndOnEnableInitialization_AreNotFlagged()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class StartupDefaults : UdonSharpBehaviour
{
    [UdonSynced] private bool _isEnabled;
    [UdonSynced] private int _count;

    private void Start()
    {
        _isEnabled = true;
    }

    private void OnEnable()
    {
        _count = 0;
    }
}";
            var docs = new[] { new SourceDocument("StartupDefaults.cs", src) };
            Assert.AreEqual(0, _analyzer.Analyze(docs).Count);
        }

        [Test]
        public void UnspecifiedSyncMode_IsFlaggedAsRequiresApproval()
        {
            const string src = @"using UdonSharp;

public class ImplicitSyncMode : UdonSharpBehaviour
{
    [UdonSynced] private int _value;

    public void SetValue(int v)
    {
        _value = v;
    }
}";
            var docs = new[] { new SourceDocument("ImplicitSyncMode.cs", src) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual(FindingSeverity.Info, findings[0].Severity);
            Assert.AreEqual(FixSafety.RequiresApproval, findings[0].Safety);
        }

        [Test]
        public void FrameLoopMutation_IsClassifiedAsManual_AndNotAutoEdited()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class FrameSync : UdonSharpBehaviour
{
    [UdonSynced] private float _t;

    private void Update()
    {
        _t += 0.1f;
    }
}";
            var docs = new[] { new SourceDocument("FrameSync.cs", src) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual(FixSafety.Manual, findings[0].Safety);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsFalse(preview.HasChanges);
        }

        [Test]
        public void CommentSuppressor_HidesDisabledLinesAndBlocks()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class SuppressedExample : UdonSharpBehaviour
{
    [UdonSynced] private int _a;
    [UdonSynced] private int _b;

    public void First()
    {
        // syncsentry-disable-next-line SS002
        _a = 1;
    }

    // syncsentry-disable SS002
    public void Second()
    {
        _b = 2;
    }
    // syncsentry-restore SS002
}";
            var docs = new[] { new SourceDocument("SuppressedExample.cs", src) };
            Assert.AreEqual(0, _analyzer.Analyze(docs).Count);
        }

        [Test]
        public void BackupStore_RestoresExactOriginalBytes()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SyncSentryTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string targetFile = Path.Combine(tempDir, "Sample.cs");
                byte[] originalBytes = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'/', (byte)'/', (byte)' ', (byte)'o', (byte)'k', (byte)'\r', (byte)'\n' };
                File.WriteAllBytes(targetFile, originalBytes);

                var store = new BackupStore(Path.Combine(tempDir, "Backups"));
                BackupEntry entry = store.CreateBackup(targetFile, "SS002");

                File.WriteAllText(targetFile, "// modified");
                Assert.IsTrue(store.RestoreBackup(entry.id));
                CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(targetFile));
                Assert.AreEqual(1, store.ListBackups().Count);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void UnifiedDiffBuilder_ProducesValidHunks()
        {
            string before = "line1\nline2\nline3\n";
            string after = "line1\nline2\nRequestSerialization();\nline3\n";

            string diff = UnifiedDiffBuilder.Build("Assets/Test.cs", before, after);
            StringAssert.Contains("--- a/Assets/Test.cs", diff);
            StringAssert.Contains("+++ b/Assets/Test.cs", diff);
            StringAssert.Contains("@@ -", diff);
            StringAssert.Contains("+RequestSerialization();", diff);
        }

        private string LoadFixture(string fileName)
        {
            return File.ReadAllText(Path.Combine(_fixturesDir, fileName));
        }

        private static string NormalizeEol(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n');
        }

        private static int CountOccurrences(string source, string pattern)
        {
            return Regex.Matches(source ?? string.Empty, Regex.Escape(pattern)).Count;
        }
    }
}

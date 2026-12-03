using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Rules;
using UnityEditor.PackageManager;

namespace SyncSentry.Editor.Tests
{
    public sealed class SS001RuleTests
    {
        private SyncSentryAnalyzer _analyzer;
        private string _fixturesDir;

        [SetUp]
        public void SetUp()
        {
            _analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS001MissingOwnershipRule() });
            PackageInfo pkg = PackageInfo.FindForAssembly(typeof(SS001RuleTests).Assembly);
            Assert.IsNotNull(pkg);
            _fixturesDir = Path.Combine(pkg.resolvedPath, "Tests", "Editor", "Fixtures", "SS001");
            Assert.IsTrue(Directory.Exists(_fixturesDir));
        }

        [TestCase("SimpleManual")]
        [TestCase("EarlyReturn")]
        [TestCase("BracelessIf")]
        [TestCase("ContinuousSync")]
        public void BeforeAfterFixture_FixesCleanly_AndIsIdempotent(string caseName)
        {
            string before = LoadFixture($"{caseName}_Before.cs.txt");
            string expectedAfter = LoadFixture($"{caseName}_After.cs.txt");

            var docs = new[] { new SourceDocument($"{caseName}.cs", before) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("SS001", findings[0].RuleId);
            Assert.AreEqual(FixSafety.RequiresApproval, findings[0].Safety);
            StringAssert.Contains("SetOwner", findings[0].SuggestedFix);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            Assert.AreEqual(NormalizeEol(expectedAfter), NormalizeEol(preview.UpdatedSource));

            var fixedDocs = new[] { new SourceDocument($"{caseName}.cs", preview.UpdatedSource) };
            Assert.AreEqual(0, _analyzer.Analyze(fixedDocs).Count);

            FixPreview second = _analyzer.BuildFix(fixedDocs, findings[0]);
            Assert.IsFalse(second.HasChanges);
            Assert.AreEqual(
                CountOccurrences(preview.UpdatedSource, "SetOwner"),
                CountOccurrences(second.UpdatedSource, "SetOwner"));
        }

        [Test]
        public void InheritanceFixture_ResolvesBaseSyncedField_AndIsIdempotent()
        {
            string baseSrc = LoadFixture("Inheritance_Base.cs.txt");
            string derivedBefore = LoadFixture("Inheritance_Derived_Before.cs.txt");
            string derivedAfter = LoadFixture("Inheritance_Derived_After.cs.txt");

            var docs = new[]
            {
                new SourceDocument("BaseOwnerBehaviour.cs", baseSrc),
                new SourceDocument("DerivedOwnerCounter.cs", derivedBefore)
            };

            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("DerivedOwnerCounter", findings[0].ClassName);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            Assert.AreEqual(NormalizeEol(derivedAfter), NormalizeEol(preview.UpdatedSource));

            var fixedDocs = new[]
            {
                new SourceDocument("BaseOwnerBehaviour.cs", baseSrc),
                new SourceDocument("DerivedOwnerCounter.cs", preview.UpdatedSource)
            };
            Assert.AreEqual(0, _analyzer.Analyze(fixedDocs).Count);
            Assert.IsFalse(_analyzer.BuildFix(fixedDocs, findings[0]).HasChanges);
        }

        [Test]
        public void ValidOwnedFixture_ProducesZeroFindings()
        {
            string src = LoadFixture("ValidOwned.cs.txt");
            Assert.AreEqual(0, _analyzer.Analyze(new[] { new SourceDocument("ValidOwned.cs", src) }).Count);
        }

        [Test]
        public void UpdateLoopMutation_IsManual_AndNotAutoEdited()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class UpdateOwnerTest : UdonSharpBehaviour
{
    [UdonSynced] private float _x;

    private void Update()
    {
        _x += 1f;
    }
}";
            var docs = new[] { new SourceDocument("UpdateOwnerTest.cs", src) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual(FixSafety.Manual, findings[0].Safety);
            Assert.IsFalse(_analyzer.BuildFix(docs, findings[0]).HasChanges);
        }

        [Test]
        public void CommentSuppressor_HidesSS001()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class SuppressedOwner : UdonSharpBehaviour
{
    [UdonSynced] private int _v;

    public void Set(int next)
    {
        // syncsentry-disable-next-line SS001
        _v = next;
        RequestSerialization();
    }
}";
            Assert.AreEqual(0, _analyzer.Analyze(new[] { new SourceDocument("SuppressedOwner.cs", src) }).Count);
        }

        private string LoadFixture(string fileName) => File.ReadAllText(Path.Combine(_fixturesDir, fileName));
        private static string NormalizeEol(string text) => (text ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n');
        private static int CountOccurrences(string source, string pattern) => Regex.Matches(source ?? string.Empty, Regex.Escape(pattern)).Count;
    }
}

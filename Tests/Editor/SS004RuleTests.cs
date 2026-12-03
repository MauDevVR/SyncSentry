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
    public sealed class SS004RuleTests
    {
        private SyncSentryAnalyzer _analyzer;
        private string _fixturesDir;

        [SetUp]
        public void SetUp()
        {
            _analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS004NetworkInUpdateRule() });
            PackageInfo pkg = PackageInfo.FindForAssembly(typeof(SS004RuleTests).Assembly);
            Assert.IsNotNull(pkg);
            _fixturesDir = Path.Combine(pkg.resolvedPath, "Tests", "Editor", "Fixtures", "SS004");
            Assert.IsTrue(Directory.Exists(_fixturesDir));
        }

        [TestCase("UpdateRequestSerialization")]
        [TestCase("LateUpdateSendNetworkEvent")]
        [TestCase("FixedUpdateBracelessIf")]
        [TestCase("EarlyReturnGuard")]
        public void BeforeAfterFixture_FixesCleanly_AndIsIdempotent(string caseName)
        {
            string before = LoadFixture($"{caseName}_Before.cs.txt");
            string expectedAfter = LoadFixture($"{caseName}_After.cs.txt");

            var docs = new[] { new SourceDocument($"{caseName}.cs", before) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("SS004", findings[0].RuleId);
            Assert.AreEqual(FixSafety.RequiresApproval, findings[0].Safety);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            Assert.AreEqual(NormalizeEol(expectedAfter), NormalizeEol(preview.UpdatedSource));

            var fixedDocs = new[] { new SourceDocument($"{caseName}.cs", preview.UpdatedSource) };
            Assert.AreEqual(0, _analyzer.Analyze(fixedDocs).Count);

            FixPreview second = _analyzer.BuildFix(fixedDocs, findings[0]);
            Assert.IsFalse(second.HasChanges);
            Assert.AreEqual(
                CountOccurrences(preview.UpdatedSource, "SyncSentryMinInterval"),
                CountOccurrences(second.UpdatedSource, "SyncSentryMinInterval"));
        }

        [Test]
        public void InheritanceFixture_DetectsBaseSendHelperInUpdate_AndIsIdempotent()
        {
            string baseSrc = LoadFixture("Inheritance_Base.cs.txt");
            string derivedBefore = LoadFixture("Inheritance_Derived_Before.cs.txt");
            string derivedAfter = LoadFixture("Inheritance_Derived_After.cs.txt");

            var docs = new[]
            {
                new SourceDocument("BaseNetHelperBehaviour.cs", baseSrc),
                new SourceDocument("DerivedNetUpdate.cs", derivedBefore)
            };

            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("DerivedNetUpdate", findings[0].ClassName);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            Assert.AreEqual(NormalizeEol(derivedAfter), NormalizeEol(preview.UpdatedSource));

            var fixedDocs = new[]
            {
                new SourceDocument("BaseNetHelperBehaviour.cs", baseSrc),
                new SourceDocument("DerivedNetUpdate.cs", preview.UpdatedSource)
            };
            Assert.AreEqual(0, _analyzer.Analyze(fixedDocs).Count);
            Assert.IsFalse(_analyzer.BuildFix(fixedDocs, findings[0]).HasChanges);
        }

        [TestCase("ThrottledInterval_Valid.cs.txt")]
        [TestCase("ValueChangeGuard_Valid.cs.txt")]
        public void ValidFixtures_ProduceZeroFindings(string fixtureFile)
        {
            string src = LoadFixture(fixtureFile);
            Assert.AreEqual(0, _analyzer.Analyze(new[] { new SourceDocument(fixtureFile, src) }).Count);
        }

        [Test]
        public void LoopInsideUpdate_IsManual_AndNotAutoEdited()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class LoopInUpdate : UdonSharpBehaviour
{
    private void Update()
    {
        for (int i = 0; i < 2; i++)
        {
            RequestSerialization();
        }
    }
}";
            var docs = new[] { new SourceDocument("LoopInUpdate.cs", src) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual(FixSafety.Manual, findings[0].Safety);
            Assert.IsFalse(_analyzer.BuildFix(docs, findings[0]).HasChanges);
        }

        [Test]
        public void CommentSuppressor_HidesSS004()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class SuppressedUpdate : UdonSharpBehaviour
{
    private void Update()
    {
        // syncsentry-disable-next-line SS004
        RequestSerialization();
    }
}";
            Assert.AreEqual(0, _analyzer.Analyze(new[] { new SourceDocument("SuppressedUpdate.cs", src) }).Count);
        }

        private string LoadFixture(string fileName) => File.ReadAllText(Path.Combine(_fixturesDir, fileName));
        private static string NormalizeEol(string text) => (text ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n');
        private static int CountOccurrences(string source, string pattern) => Regex.Matches(source ?? string.Empty, Regex.Escape(pattern)).Count;
    }
}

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
    public sealed class SS003RuleTests
    {
        private SyncSentryAnalyzer _analyzer;
        private string _fixturesDir;

        [SetUp]
        public void SetUp()
        {
            _analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS003MissingOnDeserializationRule() });
            PackageInfo pkg = PackageInfo.FindForAssembly(typeof(SS003RuleTests).Assembly);
            Assert.IsNotNull(pkg);
            _fixturesDir = Path.Combine(pkg.resolvedPath, "Tests", "Editor", "Fixtures", "SS003");
            Assert.IsTrue(Directory.Exists(_fixturesDir));
        }

        [TestCase("MissingMethodExtractVisual")]
        [TestCase("ExistingHelper")]
        [TestCase("FallbackStub")]
        [TestCase("ExistingOnDeserializationPartial")]
        public void BeforeAfterFixture_FixesCleanly_AndIsIdempotent(string caseName)
        {
            string before = LoadFixture($"{caseName}_Before.cs.txt");
            string expectedAfter = LoadFixture($"{caseName}_After.cs.txt");

            var docs = new[] { new SourceDocument($"{caseName}.cs", before) };
            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("SS003", findings[0].RuleId);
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
                CountOccurrences(preview.UpdatedSource, "OnDeserialization"),
                CountOccurrences(second.UpdatedSource, "OnDeserialization"));
        }

        [Test]
        public void InheritanceFixture_CallsBaseOnDeserialization_AndIsIdempotent()
        {
            string baseSrc = LoadFixture("Inheritance_Base.cs.txt");
            string derivedBefore = LoadFixture("Inheritance_Derived_Before.cs.txt");
            string derivedAfter = LoadFixture("Inheritance_Derived_After.cs.txt");

            var docs = new[]
            {
                new SourceDocument("BaseDeserBehaviour.cs", baseSrc),
                new SourceDocument("DerivedDeserBehaviour.cs", derivedBefore)
            };

            IReadOnlyList<SyncFinding> findings = _analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("DerivedDeserBehaviour", findings[0].ClassName);

            FixPreview preview = _analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            Assert.AreEqual(NormalizeEol(derivedAfter), NormalizeEol(preview.UpdatedSource));

            var fixedDocs = new[]
            {
                new SourceDocument("BaseDeserBehaviour.cs", baseSrc),
                new SourceDocument("DerivedDeserBehaviour.cs", preview.UpdatedSource)
            };
            Assert.AreEqual(0, _analyzer.Analyze(fixedDocs).Count);
            Assert.IsFalse(_analyzer.BuildFix(fixedDocs, findings[0]).HasChanges);
        }

        [TestCase("ContinuousSync_Valid.cs.txt")]
        [TestCase("FieldChangeCallback_Valid.cs.txt")]
        public void ValidFixtures_ProduceZeroFindings(string fixtureFile)
        {
            string src = LoadFixture(fixtureFile);
            Assert.AreEqual(0, _analyzer.Analyze(new[] { new SourceDocument(fixtureFile, src) }).Count);
        }

        [Test]
        public void CommentSuppressor_HidesSS003()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
// syncsentry-disable-next-line SS003
public class SuppressedDeser : UdonSharpBehaviour
{
    [UdonSynced] private int _value;
}";
            Assert.AreEqual(0, _analyzer.Analyze(new[] { new SourceDocument("SuppressedDeser.cs", src) }).Count);
        }

        private string LoadFixture(string fileName) => File.ReadAllText(Path.Combine(_fixturesDir, fileName));
        private static string NormalizeEol(string text) => (text ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n');
        private static int CountOccurrences(string source, string pattern) => Regex.Matches(source ?? string.Empty, Regex.Escape(pattern)).Count;
    }
}

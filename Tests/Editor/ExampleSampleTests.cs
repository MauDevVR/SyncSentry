using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Tools;
using SyncSentry.Editor.UI;
using UnityEditor;

namespace SyncSentry.Editor.Tests
{
    public sealed class ExampleSampleTests
    {
        [Test]
        public void BuildExampleWorldScene_CreatesSceneReferencingAllPrefabs()
        {
            try
            {
                string scenePath = SyncSentryPrefabBuilder.BuildExampleWorldScene();
                Assert.IsTrue(File.Exists(scenePath), $"Missing ExampleWorld.unity at {scenePath}");

                string sceneYaml = File.ReadAllText(scenePath);
                Assert.IsNotEmpty(sceneYaml);

                string[] requiredPrefabs =
                {
                    SyncSentryPrefabBuilder.MonitorPrefabPath,
                    SyncSentryPrefabBuilder.ButtonPrefabPath,
                    SyncSentryPrefabBuilder.DoorPrefabPath,
                    SyncSentryPrefabBuilder.ScoreboardPrefabPath,
                    SyncSentryPrefabBuilder.TurnSystemPrefabPath
                };

                foreach (string prefabPath in requiredPrefabs)
                {
                    string guid = AssetDatabase.AssetPathToGUID(prefabPath);
                    Assert.IsFalse(string.IsNullOrEmpty(guid), $"No GUID for prefab {prefabPath}");
                    StringAssert.Contains(guid, sceneYaml, $"Scene does not reference {prefabPath}");
                }
            }
            catch (System.Exception ex)
            {
                UnityEngine.Debug.Log("[SyncSentry] BuildExampleWorldScene error: " + ex);
                throw;
            }
        }

        [Test]
        public void BrokenDemoScripts_TriggerExpectedRulesSS001ThroughSS004()
        {
            string demoRoot = Path.Combine(GetPackageRoot(), "Samples~", "ExampleWorld", "BrokenDemoScripts");
            Assert.IsTrue(Directory.Exists(demoRoot), $"Missing BrokenDemoScripts folder: {demoRoot}");

            AssertSingleRuleTriggered(Path.Combine(demoRoot, "DemoSS001_BrokenOwnership.cs"), "SS001");
            AssertSingleRuleTriggered(Path.Combine(demoRoot, "DemoSS002_BrokenSerialization.cs"), "SS002");
            AssertSingleRuleTriggered(Path.Combine(demoRoot, "DemoSS003_BrokenDeserialization.cs"), "SS003");
            AssertSingleRuleTriggered(Path.Combine(demoRoot, "DemoSS004_BrokenUpdateNetwork.cs"), "SS004");
        }

        [Test]
        public void DocumentationFiles_ExistAndCoverLimitations()
        {
            string root = GetPackageRoot();
            string[] expectedFiles =
            {
                "LICENSE",
                "CHANGELOG.md",
                "README.md",
                "README.es.md",
                ".gitignore",
                Path.Combine("Docs", "TestingGuide.md"),
                Path.Combine("Samples~", "ExampleWorld", "README_Sample.txt")
            };

            foreach (string relPath in expectedFiles)
            {
                string fullPath = Path.Combine(root, relPath);
                Assert.IsTrue(File.Exists(fullPath), $"Missing documentation file: {fullPath}");
            }

            string readmeEn = File.ReadAllText(Path.Combine(root, "README.md"));
            string readmeEs = File.ReadAllText(Path.Combine(root, "README.es.md"));
            StringAssert.Contains("Build & Test", readmeEn);
            StringAssert.Contains("Build & Test", readmeEs);
            StringAssert.Contains("Docs/TestingGuide.md", readmeEn);
            StringAssert.Contains("Docs/TestingGuide.md", readmeEs);
        }

        [Test]
        public void Localization_HasAllSixLanguagesPopulated()
        {
            Assert.Greater(SyncSentryLoc.AllKeys.Count, 50);
            foreach (string key in SyncSentryLoc.AllKeys)
            {
                foreach (SyncSentryLanguage lang in (SyncSentryLanguage[])System.Enum.GetValues(typeof(SyncSentryLanguage)))
                {
                    string value = SyncSentryLoc.Get(key, lang);
                    Assert.IsFalse(string.IsNullOrEmpty(value), $"Missing localization for '{key}' ({lang})");
                    Assert.AreNotEqual(key, value, $"Fallback key returned for '{key}' ({lang})");
                }
            }
        }

        private static void AssertSingleRuleTriggered(string scriptPath, string expectedRuleId)
        {
            Assert.IsTrue(File.Exists(scriptPath), $"Missing demo script: {scriptPath}");
            var docs = new List<SourceDocument>
            {
                new SourceDocument(scriptPath, File.ReadAllText(scriptPath))
            };

            var analyzer = new SyncSentryAnalyzer();
            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            List<string> ruleIds = findings.Select(f => f.RuleId).Distinct().ToList();

            Assert.Contains(expectedRuleId, ruleIds, $"Expected {expectedRuleId} in {Path.GetFileName(scriptPath)}");
            Assert.AreEqual(1, ruleIds.Count,
                $"Expected only {expectedRuleId} in {Path.GetFileName(scriptPath)}, got [{string.Join(", ", ruleIds)}]");
        }

        private static string GetPackageRoot()
        {
            UnityEditor.PackageManager.PackageInfo pkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ExampleSampleTests).Assembly);
            Assert.IsNotNull(pkg);
            return pkg.resolvedPath;
        }
    }
}

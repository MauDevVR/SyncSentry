using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Tools;
using SyncSentry.Runtime;
using UnityEditor.PackageManager;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

namespace SyncSentry.Editor.Tests
{
    public sealed class TemplateTests
    {
        [Test]
        public void AllTemplates_ProduceZeroSyncSentryFindings()
        {
            PackageInfo pkg = PackageInfo.FindForAssembly(typeof(TemplateTests).Assembly);
            Assert.IsNotNull(pkg);

            string[] paths =
            {
                Path.Combine(pkg.resolvedPath, "Runtime", "Monitor", "SyncSentryMonitor.cs"),
                Path.Combine(pkg.resolvedPath, "Runtime", "Templates", "SyncedButton.cs"),
                Path.Combine(pkg.resolvedPath, "Runtime", "Templates", "SyncedDoor.cs"),
                Path.Combine(pkg.resolvedPath, "Runtime", "Templates", "SyncedScoreboard.cs"),
                Path.Combine(pkg.resolvedPath, "Runtime", "Templates", "SyncedTurnSystem.cs")
            };

            var docs = new List<SourceDocument>();
            foreach (string path in paths)
            {
                Assert.IsTrue(File.Exists(path), $"Missing runtime script: {path}");
                docs.Add(new SourceDocument(path, File.ReadAllText(path)));
            }

            var analyzer = new SyncSentryAnalyzer();
            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            Assert.AreEqual(0, findings.Count,
                findings.Count > 0 ? $"Unexpected finding: {findings[0].RuleId} in {findings[0].ClassName}.{findings[0].MemberName}" : string.Empty);
        }

        [Test]
        public void PrefabBuilder_CreatesAllTemplatePrefabsWithUdonBacking()
        {
            SyncSentryPrefabBuilder.BuildAllPrefabs();

            AssertTemplatePrefab<SyncedButton>(SyncSentryPrefabBuilder.ButtonPrefabPath, p =>
            {
                Assert.IsNotNull(p.onVisual);
                Assert.IsNotNull(p.offVisual);
                Assert.IsNotNull(p.statusText);
            });

            AssertTemplatePrefab<SyncedDoor>(SyncSentryPrefabBuilder.DoorPrefabPath, p =>
            {
                Assert.IsNotNull(p.doorPivot);
                Assert.IsNotNull(p.blockingCollider);
            });

            AssertTemplatePrefab<SyncedScoreboard>(SyncSentryPrefabBuilder.ScoreboardPrefabPath, p =>
            {
                Assert.IsNotNull(p.scoreText);
            });

            AssertTemplatePrefab<SyncedTurnSystem>(SyncSentryPrefabBuilder.TurnSystemPrefabPath, p =>
            {
                Assert.IsNotNull(p.turnText);
            });
        }

        private static void AssertTemplatePrefab<T>(string assetPath, System.Action<T> extraChecks) where T : Component
        {
            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            Assert.IsNotNull(prefab, $"Prefab not found: {assetPath}");

            T comp = prefab.GetComponent<T>();
            UdonBehaviour udon = prefab.GetComponent<UdonBehaviour>();
            Assert.IsNotNull(comp, $"Missing {typeof(T).Name} on {assetPath}");
            Assert.IsNotNull(udon, $"Missing UdonBehaviour on {assetPath}");
            Assert.IsNotNull(udon.programSource, $"Missing compiled UdonSharpProgramAsset on {assetPath}");
            Assert.AreEqual(Networking.SyncType.Manual, udon.SyncMethod);
            extraChecks?.Invoke(comp);
        }
    }
}

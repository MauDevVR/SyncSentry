using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Tools;
using SyncSentry.Runtime;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace SyncSentry.Editor.Tests
{
    public sealed class MonitorTests
    {
        [Test]
        public void SyncSentryMonitor_ProducesZeroSyncSentryFindings()
        {
            PackageInfo pkg = PackageInfo.FindForAssembly(typeof(MonitorTests).Assembly);
            Assert.IsNotNull(pkg);

            string scriptPath = Path.Combine(pkg.resolvedPath, "Runtime", "Monitor", "SyncSentryMonitor.cs");
            Assert.IsTrue(File.Exists(scriptPath));

            var analyzer = new SyncSentryAnalyzer();
            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(new[]
            {
                new SourceDocument(scriptPath, File.ReadAllText(scriptPath))
            });

            Assert.AreEqual(0, findings.Count, "SyncSentryMonitor itself should have 0 SyncSentry findings.");
        }

        [Test]
        public void MonitorPrefabBuilder_CreatesValidPrefabWithWiredMonitor()
        {
            GameObject prefab = SyncSentryPrefabBuilder.BuildMonitorPrefab();
            Assert.IsNotNull(prefab);

            SyncSentryMonitor monitor = prefab.GetComponent<SyncSentryMonitor>();
            UdonBehaviour udon = prefab.GetComponent<UdonBehaviour>();
            Canvas canvas = prefab.GetComponentInChildren<Canvas>(true);
            Text statusText = prefab.GetComponentInChildren<Text>(true);

            Assert.IsNotNull(monitor);
            Assert.IsNotNull(udon);
            Assert.IsNotNull(udon.programSource, "Missing compiled UdonSharpProgramAsset on SyncSentryMonitor prefab.");
            Assert.AreEqual(Networking.SyncType.Manual, udon.SyncMethod);
            Assert.IsNotNull(canvas);
            Assert.IsNotNull(statusText);
            Assert.IsNotNull(monitor.statusText);
            Assert.IsNotNull(monitor.congestionIndicator);
        }
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Fixing;
using SyncSentry.Editor.Rules;
using SyncSentry.Editor.Tools;
using SyncSentry.Runtime;
using UdonSharp;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace SyncSentry.Editor.Tests
{
    public sealed class NewRulesAndBudgetTests
    {
        [Test]
        public void SS005_DetectsArrayInContinuous_AndRewritesToManualIdempotently()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class BadContinuousArray : UdonSharpBehaviour
{
    [UdonSynced] private int[] _scores;
}";
            var docs = new[] { new SourceDocument("BadContinuousArray.cs", src) };
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS005ContinuousUnsupportedTypeRule() });

            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("SS005", findings[0].RuleId);
            Assert.AreEqual(FindingSeverity.Error, findings[0].Severity);
            Assert.AreEqual(FixSafety.RequiresApproval, findings[0].Safety);

            FixPreview preview = analyzer.BuildFix(docs, findings[0]);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            StringAssert.Contains("BehaviourSyncMode.Manual", preview.UpdatedSource);

            var fixedDocs = new[] { new SourceDocument("BadContinuousArray.cs", preview.UpdatedSource) };
            Assert.AreEqual(0, analyzer.Analyze(fixedDocs).Count);
            Assert.IsFalse(analyzer.BuildFix(fixedDocs, findings[0]).HasChanges);
        }

        [Test]
        public void SS005_WarnsOnStringAndVRCUrlInContinuous_AndIgnoresManualOrNotSynced()
        {
            const string contStr = @"using UdonSharp;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class ContString : UdonSharpBehaviour
{
    [UdonSynced] private string _label;
    [UdonSynced] private VRCUrl _url;
}";
            const string manualArr = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ManualArray : UdonSharpBehaviour
{
    [UdonSynced] private string[] _names;
}";
            const string notSyncedArr = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class ContNotSynced : UdonSharpBehaviour
{
    [UdonSynced(UdonSyncMode.NotSynced)] private int[] _localOnly;
}";
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS005ContinuousUnsupportedTypeRule() });

            IReadOnlyList<SyncFinding> f1 = analyzer.Analyze(new[] { new SourceDocument("ContString.cs", contStr) });
            Assert.AreEqual(1, f1.Count);
            Assert.AreEqual(FindingSeverity.Warning, f1[0].Severity);

            Assert.AreEqual(0, analyzer.Analyze(new[] { new SourceDocument("ManualArray.cs", manualArr) }).Count);
            Assert.AreEqual(0, analyzer.Analyze(new[] { new SourceDocument("ContNotSynced.cs", notSyncedArr) }).Count);
        }

        [Test]
        public void SS005_InheritedContinuousBase_IsManualAndNotAutoEdited()
        {
            const string baseSrc = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class ContinuousBase : UdonSharpBehaviour
{
}";
            const string derivedSrc = @"using UdonSharp;

public class DerivedWithArray : ContinuousBase
{
    [UdonSynced] private int[] _items;
}";
            var docs = new[]
            {
                new SourceDocument("ContinuousBase.cs", baseSrc),
                new SourceDocument("DerivedWithArray.cs", derivedSrc)
            };
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS005ContinuousUnsupportedTypeRule() });

            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual("DerivedWithArray", findings[0].ClassName);
            Assert.AreEqual(FindingSeverity.Error, findings[0].Severity);
            Assert.AreEqual(FixSafety.Manual, findings[0].Safety);
            Assert.IsFalse(analyzer.BuildFix(docs, findings[0]).HasChanges);
        }

        [Test]
        public void SS005_CommentSuppressor_HidesDisabledField()
        {
            const string src = @"using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class SuppressedCont : UdonSharpBehaviour
{
    // syncsentry-disable-next-line SS005
    [UdonSynced] private string _note;
}";
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS005ContinuousUnsupportedTypeRule() });
            Assert.AreEqual(0, analyzer.Analyze(new[] { new SourceDocument("SuppressedCont.cs", src) }).Count);
        }

        [Test]
        public void SS006_FlagsNonPublicMissingAndUnderscoreTargets_AndFixesPrivateSafely()
        {
            const string src = @"using UdonSharp;
using UnityEngine;
using VRC.Udon.Common.Interfaces;

public class EventCaller : UdonSharpBehaviour
{
    public override void Interact()
    {
        SendCustomNetworkEvent(NetworkEventTarget.All, nameof(GoodTarget));
        SendCustomNetworkEvent(NetworkEventTarget.All, ""PrivateTarget"");
        SendCustomNetworkEvent(NetworkEventTarget.All, ""MissingTarget"");
        SendCustomNetworkEvent(NetworkEventTarget.All, ""_UnderscoreTarget"");
    }

    public void GoodTarget() { }

    [ContextMenu(""Test"")]
    private void PrivateTarget() { }

    public void _UnderscoreTarget() { }
}";
            var docs = new[] { new SourceDocument("EventCaller.cs", src) };
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS006InvalidNetworkEventTargetRule() });

            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            Assert.AreEqual(3, findings.Count);

            SyncFinding privateFinding = findings.First(f => f.Reason.Contains("PrivateTarget"));
            Assert.AreEqual(FixSafety.Safe, privateFinding.Safety);

            FixPreview preview = analyzer.BuildFix(docs, privateFinding);
            Assert.IsTrue(preview.HasChanges);
            Assert.IsTrue(preview.SyntaxValid, preview.SyntaxError);
            StringAssert.Contains("[ContextMenu(\"Test\")]\n    public void PrivateTarget()", preview.UpdatedSource.Replace("\r\n", "\n"));

            var fixedDocs = new[] { new SourceDocument("EventCaller.cs", preview.UpdatedSource) };
            IReadOnlyList<SyncFinding> after = analyzer.Analyze(fixedDocs);
            Assert.AreEqual(2, after.Count);
            Assert.IsFalse(analyzer.BuildFix(fixedDocs, privateFinding).HasChanges);
        }

        [Test]
        public void SS006_ImplicitPrivateAndProtectedMethods_ArePromotedToPublicCleanly()
        {
            const string src = @"using UdonSharp;
using UnityEngine;
using VRC.Udon.Common.Interfaces;

public class VisibilityVariants : UdonSharpBehaviour
{
    public override void Interact()
    {
        SendCustomNetworkEvent(NetworkEventTarget.All, ""ImplicitPrivate"");
        SendCustomNetworkEvent(NetworkEventTarget.All, ""ProtectedMethod"");
    }

    [ContextMenu(""Run"")]
    void ImplicitPrivate() { }

    protected void ProtectedMethod() { }
}";
            var docs = new[] { new SourceDocument("VisibilityVariants.cs", src) };
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS006InvalidNetworkEventTargetRule() });

            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            Assert.AreEqual(2, findings.Count);
            Assert.IsTrue(findings.All(f => f.Safety == FixSafety.Safe));

            List<FixPreview> batch = FixBatchBuilder.BuildSafeBatch(docs, findings, analyzer);
            Assert.AreEqual(1, batch.Count);
            Assert.IsTrue(batch[0].SyntaxValid, batch[0].SyntaxError);

            var fixedDocs = new[] { new SourceDocument("VisibilityVariants.cs", batch[0].UpdatedSource) };
            Assert.AreEqual(0, analyzer.Analyze(fixedDocs).Count);
        }

        [Test]
        public void SS006_InheritedPublicIsValid_InheritedPrivateIsManual_ExternalReceiverIgnored()
        {
            const string baseSrc = @"using UdonSharp;

public class NetworkBase : UdonSharpBehaviour
{
    public void BaseOk() { }
    private void BaseSecret() { }
}";
            const string derivedSrc = @"using UdonSharp;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

public class NetworkDerived : NetworkBase
{
    public UdonBehaviour externalBehaviour;

    public override void Interact()
    {
        this.SendCustomNetworkEvent(NetworkEventTarget.All, nameof(BaseOk));
        SendCustomNetworkEvent(NetworkEventTarget.All, ""BaseSecret"");
        externalBehaviour.SendCustomNetworkEvent(NetworkEventTarget.All, ""AnyExternal"");
    }
}";
            var docs = new[]
            {
                new SourceDocument("NetworkBase.cs", baseSrc),
                new SourceDocument("NetworkDerived.cs", derivedSrc)
            };
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS006InvalidNetworkEventTargetRule() });

            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);
            Assert.AreEqual(1, findings.Count);
            StringAssert.Contains("BaseSecret", findings[0].Reason);
            Assert.AreEqual(FixSafety.Manual, findings[0].Safety);
            Assert.IsFalse(analyzer.BuildFix(docs, findings[0]).HasChanges);
        }

        [Test]
        public void SS006_CommentSuppressor_HidesDisabledCall()
        {
            const string src = @"using UdonSharp;
using VRC.Udon.Common.Interfaces;

public class SuppressedCall : UdonSharpBehaviour
{
    public void Trigger()
    {
        // syncsentry-disable-next-line SS006
        SendCustomNetworkEvent(NetworkEventTarget.All, ""ExternalCustomEvent"");
    }
}";
            var analyzer = new SyncSentryAnalyzer(new ISyncRule[] { new SS006InvalidNetworkEventTargetRule() });
            Assert.AreEqual(0, analyzer.Analyze(new[] { new SourceDocument("SuppressedCall.cs", src) }).Count);
        }

        [Test]
        public void SyncBudgetEstimator_ClassifiesContinuousAndManualLimits()
        {
            SyncBudgetResult empty = SyncBudgetEstimator.Estimate(null, SyncModeKind.Continuous);
            Assert.AreEqual(0, empty.EstimatedBytes);
            Assert.AreEqual(SyncBudgetLevel.Ok, empty.Level);

            var small = new Dictionary<string, string> { ["_pos"] = "Vector3", ["_ok"] = "bool" };
            SyncBudgetResult smallCont = SyncBudgetEstimator.Estimate(small, SyncModeKind.Continuous);
            Assert.AreEqual(13, smallCont.EstimatedBytes);
            Assert.AreEqual(SyncBudgetLevel.Ok, smallCont.Level);

            var warnContFields = new Dictionary<string, string>();
            for (int i = 0; i < 13; i++) warnContFields[$"_v{i}"] = "Vector3"; // 156 B
            SyncBudgetResult warnCont = SyncBudgetEstimator.Estimate(warnContFields, SyncModeKind.Continuous);
            Assert.AreEqual(156, warnCont.EstimatedBytes);
            Assert.AreEqual(SyncBudgetLevel.Warning, warnCont.Level);

            var heavy = new Dictionary<string, string>();
            for (int i = 0; i < 20; i++) heavy[$"_v{i}"] = "Vector3"; // 240 B
            SyncBudgetResult overCont = SyncBudgetEstimator.Estimate(heavy, SyncModeKind.Continuous);
            Assert.AreEqual(240, overCont.EstimatedBytes);
            Assert.AreEqual(SyncBudgetLevel.OverBudget, overCont.Level);

            SyncBudgetResult noneHeavy = SyncBudgetEstimator.Estimate(heavy, SyncModeKind.None);
            Assert.AreEqual(SyncBudgetLevel.Ok, noneHeavy.Level);

            var contString = new Dictionary<string, string> { ["_name"] = "string" };
            Assert.AreEqual(SyncBudgetLevel.Warning, SyncBudgetEstimator.Estimate(contString, SyncModeKind.Continuous).Level);

            var contArray = new Dictionary<string, string> { ["_ids"] = "int[]" };
            Assert.AreEqual(SyncBudgetLevel.OverBudget, SyncBudgetEstimator.Estimate(contArray, SyncModeKind.Continuous).Level);

            var manyStrings = new Dictionary<string, string>
            {
                ["_a"] = "string",
                ["_b"] = "string",
                ["_c"] = "string[]"
            };
            Assert.AreEqual(SyncBudgetLevel.Warning, SyncBudgetEstimator.Estimate(manyStrings, SyncModeKind.Manual).Level);
        }

        [Test]
        public void SceneSyncValidator_DetectsMissingProgramSource_AndSS007Mismatch_AndAllowsMatchingMode()
        {
            UdonSharpProgramAsset program = SyncSentryPrefabBuilder.EnsureCompiledProgramAsset(typeof(SyncSentryMonitor));
            Assert.IsNotNull(program);

            UnityEditor.PackageManager.PackageInfo pkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(NewRulesAndBudgetTests).Assembly);
            Assert.IsNotNull(pkg);
            string monitorPath = Path.Combine(pkg.resolvedPath, "Runtime", "Monitor", "SyncSentryMonitor.cs");
            var index = new ProjectTypeIndex(new[] { new SourceDocument(monitorPath, File.ReadAllText(monitorPath)) });

            var goMissing = new GameObject("SyncSentryTempMissingProgram");
            var goMismatch = new GameObject("SyncSentryTempSS007Mismatch");
            var goMatching = new GameObject("SyncSentryTempMatching");
            try
            {
                goMissing.AddComponent<UdonBehaviour>();

                UdonBehaviour mismatchUdon = goMismatch.AddComponent<UdonBehaviour>();
                mismatchUdon.programSource = program;
                mismatchUdon.SyncMethod = Networking.SyncType.Continuous;

                UdonBehaviour matchingUdon = goMatching.AddComponent<UdonBehaviour>();
                matchingUdon.programSource = program;
                matchingUdon.SyncMethod = Networking.SyncType.Manual;

                List<SceneSyncIssue> issues = SceneSyncValidator.ValidateScene(goMismatch.scene, index);

                Assert.IsTrue(issues.Any(i => i.Target == goMissing && i.RuleId == "SCENE" && i.Severity == FindingSeverity.Error));

                SceneSyncIssue ss007 = issues.FirstOrDefault(i => i.Target == goMismatch && i.RuleId == "SS007");
                Assert.IsNotNull(ss007);
                Assert.AreEqual(Networking.SyncType.Manual, ss007.ExpectedSync);

                Assert.IsFalse(issues.Any(i => i.Target == goMatching));
            }
            finally
            {
                Object.DestroyImmediate(goMissing);
                Object.DestroyImmediate(goMismatch);
                Object.DestroyImmediate(goMatching);
            }
        }

        [Test]
        public void PreBuildCheck_NeverThrowsAndLogsNonBlocking()
        {
            var check = new SyncSentryPreBuildCheck();
            Assert.DoesNotThrow(() => check.OnProcessScene(SceneManager.GetActiveScene(), null));
        }

        [Test]
        public void SyncSentryMonitor_EventHistory_CapsAtFiveNewestFirst_AndCompilesCleanly()
        {
            UdonSharpProgramAsset program = SyncSentryPrefabBuilder.EnsureCompiledProgramAsset(typeof(SyncSentryMonitor));
            Assert.IsNotNull(program);
            Assert.GreaterOrEqual(program.CompiledVersion, UdonSharpProgramVersion.CurrentVersion);
            Assert.IsFalse(UdonSharpProgramAsset.AnyUdonSharpScriptHasError());

            var go = new GameObject("SyncSentryMonitorHistoryTest");
            try
            {
                Text text = go.AddComponent<Text>();
                SyncSentryMonitor monitor = go.AddComponent<SyncSentryMonitor>();
                monitor.statusText = text;
                monitor.showEventHistory = true;

                monitor.ReportSerialization(10, true);
                monitor.ReportSerialization(20, true);
                monitor.ReportSerialization(0, false);
                monitor.ReportDeserialization();
                monitor.ReportSerialization(40, true);
                monitor.ReportSerialization(50, true);

                StringAssert.Contains("Historial:", text.text);
                StringAssert.Contains("Tx 50B", text.text);
                StringAssert.Contains("Tx 40B", text.text);
                StringAssert.Contains("Target Rx", text.text);
                StringAssert.Contains("Tx FAIL", text.text);
                StringAssert.Contains("Tx 20B", text.text);
                StringAssert.DoesNotContain("Tx 10B", text.text);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SafeBatch_FixesSS002AndSS006TogetherCleanly()
        {
            const string src = @"using UdonSharp;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class MultiSafeBug : UdonSharpBehaviour
{
    [UdonSynced] private int _count;

    public override void Interact()
    {
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _count++;
        SendCustomNetworkEvent(NetworkEventTarget.All, ""OnPing"");
    }

    public override void OnDeserialization()
    {
        int x = _count;
    }

    private void OnPing() { }
}";
            var docs = new[] { new SourceDocument("MultiSafeBug.cs", src) };
            var analyzer = new SyncSentryAnalyzer();
            IReadOnlyList<SyncFinding> findings = analyzer.Analyze(docs);

            List<SyncFinding> safe = findings.Where(f => f.Safety == FixSafety.Safe).ToList();
            Assert.AreEqual(2, safe.Count);
            Assert.IsTrue(safe.Any(f => f.RuleId == "SS002"));
            Assert.IsTrue(safe.Any(f => f.RuleId == "SS006"));

            List<FixPreview> batch = FixBatchBuilder.BuildSafeBatch(docs, safe, analyzer);
            Assert.AreEqual(1, batch.Count);
            Assert.IsTrue(batch[0].SyntaxValid, batch[0].SyntaxError);

            var fixedDocs = new[] { new SourceDocument("MultiSafeBug.cs", batch[0].UpdatedSource) };
            IReadOnlyList<SyncFinding> remainingSafe = analyzer.Analyze(fixedDocs).Where(f => f.Safety == FixSafety.Safe).ToList();
            Assert.AreEqual(0, remainingSafe.Count);
        }
    }
}

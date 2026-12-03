using System.Collections.Generic;
using UdonSharp;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;

namespace SyncSentry.Editor.Analysis
{
    public sealed class SceneSyncIssue
    {
        public string RuleId { get; set; }
        public FindingSeverity Severity { get; set; }
        public GameObject Target { get; set; }
        public UdonBehaviour Behaviour { get; set; }
        public string ScriptName { get; set; }
        public Networking.SyncType ActualSync { get; set; }
        public Networking.SyncType? ExpectedSync { get; set; }
        public string Message { get; set; }
    }

    public static class SceneSyncValidator
    {
        public static bool TryMapExpectedSyncType(SyncModeKind mode, out Networking.SyncType syncType)
        {
            switch (mode)
            {
                case SyncModeKind.Manual:
                    syncType = Networking.SyncType.Manual;
                    return true;
                case SyncModeKind.Continuous:
                    syncType = Networking.SyncType.Continuous;
                    return true;
                case SyncModeKind.None:
                case SyncModeKind.NoVariableSync:
                    syncType = Networking.SyncType.None;
                    return true;
                default:
                    syncType = Networking.SyncType.None;
                    return false;
            }
        }

        public static List<SceneSyncIssue> ValidateScene(Scene scene, ProjectTypeIndex index)
        {
            var issues = new List<SceneSyncIssue>();
            if (!scene.IsValid() || !scene.isLoaded) return issues;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                UdonBehaviour[] udons = root.GetComponentsInChildren<UdonBehaviour>(true);
                foreach (UdonBehaviour udon in udons)
                {
                    if (udon == null) continue;

                    if (udon.programSource == null)
                    {
                        issues.Add(new SceneSyncIssue
                        {
                            RuleId = "SCENE",
                            Severity = FindingSeverity.Error,
                            Target = udon.gameObject,
                            Behaviour = udon,
                            ScriptName = "(missing programSource)",
                            ActualSync = udon.SyncMethod,
                            Message = $"{udon.gameObject.name}: UdonBehaviour has no programSource assigned."
                        });
                        continue;
                    }

                    string scriptName = udon.programSource is UdonSharpProgramAsset uspa
                        ? (uspa.sourceCsScript != null ? uspa.sourceCsScript.name : uspa.name)
                        : udon.programSource.name;

                    ClassInfo cls = index?.FindClass(scriptName);
                    if (cls == null) continue;

                    SyncModeKind codeMode = index.ResolveSyncMode(cls);
                    if (TryMapExpectedSyncType(codeMode, out Networking.SyncType expected) && expected != udon.SyncMethod)
                    {
                        issues.Add(new SceneSyncIssue
                        {
                            RuleId = "SS007",
                            Severity = FindingSeverity.Warning,
                            Target = udon.gameObject,
                            Behaviour = udon,
                            ScriptName = scriptName,
                            ActualSync = udon.SyncMethod,
                            ExpectedSync = expected,
                            Message = $"{udon.gameObject.name} ({scriptName}): [UdonBehaviourSyncMode] is {expected}, but scene/prefab SyncMethod is {udon.SyncMethod}."
                        });
                    }

                    SyncBudgetResult budget = SyncBudgetEstimator.Estimate(index.GetAllSyncedFieldTypes(cls), udon.SyncMethod);
                    if (budget.Level == SyncBudgetLevel.OverBudget)
                    {
                        issues.Add(new SceneSyncIssue
                        {
                            RuleId = "BUDGET",
                            Severity = FindingSeverity.Warning,
                            Target = udon.gameObject,
                            Behaviour = udon,
                            ScriptName = scriptName,
                            ActualSync = udon.SyncMethod,
                            Message = $"{udon.gameObject.name} ({scriptName}): estimated sync payload ~{budget.EstimatedBytes} B exceeds {udon.SyncMethod} budget."
                        });
                    }
                }
            }

            return issues;
        }
    }
}

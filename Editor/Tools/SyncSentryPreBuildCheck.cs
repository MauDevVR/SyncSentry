using System.Collections.Generic;
using System.Linq;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Fixing;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SyncSentry.Editor.Tools
{
    public sealed class SyncSentryPreBuildCheck : IProcessSceneWithReport
    {
        public int callbackOrder => int.MaxValue - 10;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            List<SourceDocument> docs = FixTransactionManager.CollectProjectDocuments();
            var index = new ProjectTypeIndex(docs);
            IReadOnlyList<SyncFinding> findings = new SyncSentryAnalyzer().Analyze(docs);
            List<SceneSyncIssue> sceneIssues = SceneSyncValidator.ValidateScene(scene, index);

            int criticalCodeCount = findings.Count(f => f.Severity == FindingSeverity.Error);
            if (criticalCodeCount == 0 && sceneIssues.Count == 0)
            {
                Debug.Log($"[SyncSentry Pre-Build] OK on scene '{scene.name}' ({findings.Count} non-critical code notice(s), 0 scene sync issues).");
                return;
            }

            string topSceneMsg = sceneIssues.Count > 0 ? $" First: {sceneIssues[0].Message}" : string.Empty;
            Debug.LogWarning(
                $"[SyncSentry Pre-Build] Scene '{scene.name}': {criticalCodeCount} critical code error(s), {sceneIssues.Count} scene sync warning(s)/error(s).{topSceneMsg} Open Tools > SyncSentry to review.");
        }
    }
}

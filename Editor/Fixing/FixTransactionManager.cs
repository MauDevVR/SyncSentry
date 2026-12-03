using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SyncSentry.Editor.Analysis;
using UdonSharp;
using UdonSharp.Compiler;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace SyncSentry.Editor.Fixing
{
    [Serializable]
    public sealed class PendingFileEntry
    {
        public string filePath;
        public string backupId;
        public string ruleId;
    }

    [Serializable]
    public sealed class PendingFixState
    {
        public List<PendingFileEntry> files = new List<PendingFileEntry>();
        public List<string> diagnosticKeys = new List<string>();
        public string summaryRuleId;
        public int baselineFindingsCount;
    }

    [Serializable]
    public sealed class FixTransactionResult
    {
        public bool succeeded;
        public bool reverted;
        public bool findingCleared;
        public int newFindingsCount;
        public string ruleId;
        public string filePath;
        public string backupId;
        public string message;
        public string timestampUtc;
    }

    [InitializeOnLoad]
    public static class FixTransactionManager
    {
        private static readonly string StateDir = Path.Combine(Directory.GetCurrentDirectory(), "Library", "SyncSentry");
        private static readonly string PendingPath = Path.Combine(StateDir, "pending-fix.json");
        private static readonly string LastResultPath = Path.Combine(StateDir, "last-result.json");

        public static event Action<FixTransactionResult> OnTransactionCompleted;

        static FixTransactionManager()
        {
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompilationFinished;
            if (File.Exists(PendingPath))
            {
                EditorApplication.delayCall += VerifyAfterReload;
            }
        }

        public static FixTransactionResult GetLastResult()
        {
            if (!File.Exists(LastResultPath)) return null;
            string json = File.ReadAllText(LastResultPath);
            return string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<FixTransactionResult>(json);
        }

        public static BackupEntry ApplyFix(FixPreview preview, SyncFinding finding)
        {
            List<BackupEntry> backups = ApplyBatch(
                preview != null ? new[] { preview } : Array.Empty<FixPreview>(),
                finding != null ? new[] { finding } : Array.Empty<SyncFinding>());
            return backups[0];
        }

        public static List<BackupEntry> ApplyBatch(
            IReadOnlyList<FixPreview> previews,
            IReadOnlyList<SyncFinding> relatedFindings)
        {
            List<FixPreview> validPreviews = previews != null
                ? previews.Where(p => p != null && p.HasChanges).ToList()
                : new List<FixPreview>();

            if (validPreviews.Count == 0)
            {
                throw new InvalidOperationException("No valid changes to apply.");
            }

            FixPreview badSyntax = validPreviews.FirstOrDefault(p => !p.SyntaxValid);
            if (badSyntax != null)
            {
                throw new InvalidOperationException($"Refusing to apply fix with syntax error in {badSyntax.FilePath}: {badSyntax.SyntaxError}");
            }

            List<SourceDocument> preDocs = CollectProjectDocuments();
            int baselineCount = new SyncSentryAnalyzer().Analyze(preDocs).Count;

            var store = new BackupStore();
            var backups = new List<BackupEntry>();
            var pending = new PendingFixState
            {
                baselineFindingsCount = baselineCount,
                summaryRuleId = relatedFindings != null && relatedFindings.Count > 0
                    ? string.Join(",", relatedFindings.Where(f => f != null).Select(f => f.RuleId).Distinct())
                    : string.Empty
            };

            if (relatedFindings != null)
            {
                foreach (SyncFinding f in relatedFindings)
                {
                    if (f != null && !string.IsNullOrEmpty(f.DiagnosticKey) && !pending.diagnosticKeys.Contains(f.DiagnosticKey))
                    {
                        pending.diagnosticKeys.Add(f.DiagnosticKey);
                    }
                }
            }

            foreach (FixPreview preview in validPreviews)
            {
                string fullPath = ResolveFullPath(preview.FilePath);
                string ruleTag = relatedFindings != null
                    ? string.Join(",", relatedFindings
                        .Where(f => f != null && string.Equals(ResolveFullPath(f.FilePath), fullPath, StringComparison.OrdinalIgnoreCase))
                        .Select(f => f.RuleId)
                        .Distinct())
                    : pending.summaryRuleId;

                BackupEntry backup = store.CreateBackup(fullPath, ruleTag);
                backups.Add(backup);
                pending.files.Add(new PendingFileEntry
                {
                    filePath = fullPath,
                    backupId = backup.id,
                    ruleId = ruleTag
                });
            }

            for (int i = 0; i < validPreviews.Count; i++)
            {
                string fullPath = pending.files[i].filePath;
                bool hasBom = HasUtf8Bom(fullPath);
                File.WriteAllText(fullPath, validPreviews[i].UpdatedSource, new UTF8Encoding(hasBom));
            }

            Directory.CreateDirectory(StateDir);
            File.WriteAllText(PendingPath, JsonUtility.ToJson(pending, true));

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return backups;
        }

        public static bool UndoBackup(string backupId)
        {
            var store = new BackupStore();
            if (!store.RestoreBackup(backupId)) return false;
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return true;
        }

        private static void OnAssemblyCompilationFinished(string assemblyPath, CompilerMessage[] messages)
        {
            if (!File.Exists(PendingPath) || messages == null) return;

            CompilerMessage[] errors = messages.Where(m => m.type == CompilerMessageType.Error).ToArray();
            if (errors.Length == 0) return;

            PendingFixState pending = ReadPending();
            if (pending == null) return;

            string summary = string.Join(" | ", errors.Take(3).Select(e => $"{e.file}({e.line}): {e.message}"));
            RollbackPending(pending, $"C# compilation failed; reverted automatically. {summary}");
        }

        private static void VerifyAfterReload()
        {
            if (!File.Exists(PendingPath)) return;
            PendingFixState pending = ReadPending();
            if (pending == null)
            {
                TryDeletePending();
                return;
            }

            if (EditorUtility.scriptCompilationFailed)
            {
                RollbackPending(pending, "Unity C# compile errors detected; fix reverted automatically.");
                return;
            }

            var capturedErrors = new List<string>();
            Application.LogCallback listener = (condition, stackTrace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception)
                {
                    capturedErrors.Add(condition);
                }
            };

            Application.logMessageReceived += listener;
            try
            {
                UdonSharpCompilerV1.CompileSync(new UdonSharpCompileOptions
                {
                    CurrentBuildTarget = EditorUserBuildSettings.activeBuildTarget
                });
            }
            catch (Exception ex)
            {
                capturedErrors.Add(ex.Message);
            }
            finally
            {
                Application.logMessageReceived -= listener;
            }

            if (capturedErrors.Count > 0 || UdonSharpProgramAsset.AnyUdonSharpScriptHasError())
            {
                string detail = capturedErrors.Count > 0
                    ? string.Join(" | ", capturedErrors.Take(3))
                    : "UdonSharp reported script compile errors.";
                RollbackPending(pending, $"UdonSharp compilation failed; reverted automatically. {detail}");
                return;
            }

            VerifyFindingsAfterCompile(pending, out bool cleared, out int newCount);
            string firstFile = pending.files.Count > 0 ? pending.files[0].filePath : string.Empty;
            string firstBackup = pending.files.Count > 0 ? pending.files[0].backupId : string.Empty;

            var result = new FixTransactionResult
            {
                succeeded = true,
                reverted = false,
                findingCleared = cleared,
                newFindingsCount = newCount,
                ruleId = pending.summaryRuleId,
                filePath = firstFile,
                backupId = firstBackup,
                message = cleared
                    ? $"Fix verified: C# & UdonSharp compiled cleanly ({pending.files.Count} file(s)), target finding(s) resolved."
                    : $"Fix compiled cleanly ({pending.files.Count} file(s)), though some findings remain ({newCount} net change).",
                timestampUtc = DateTime.UtcNow.ToString("O")
            };

            WriteLastResult(result);
            TryDeletePending();
            Debug.Log($"[SyncSentry] {result.message}");
            OnTransactionCompleted?.Invoke(result);
        }

        private static void VerifyFindingsAfterCompile(PendingFixState pending, out bool cleared, out int newFindingsCount)
        {
            List<SourceDocument> docs = CollectProjectDocuments();
            IReadOnlyList<SyncFinding> findings = new SyncSentryAnalyzer().Analyze(docs);

            var fixedPaths = new HashSet<string>(
                pending.files.Select(f => ResolveFullPath(f.filePath)),
                StringComparer.OrdinalIgnoreCase);

            var keys = new HashSet<string>(pending.diagnosticKeys ?? new List<string>(), StringComparer.Ordinal);
            cleared = keys.Count == 0 || !findings.Any(f =>
                keys.Contains(f.DiagnosticKey) && fixedPaths.Contains(ResolveFullPath(f.FilePath)));

            int expectedRemaining = Math.Max(0, pending.baselineFindingsCount - keys.Count);
            newFindingsCount = Math.Max(0, findings.Count - expectedRemaining);
        }

        public static List<SourceDocument> CollectProjectDocuments()
        {
            var docs = new List<SourceDocument>();
            if (!Directory.Exists(Application.dataPath)) return docs;

            foreach (string file in Directory.EnumerateFiles(Application.dataPath, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/Editor/")) continue;
                docs.Add(new SourceDocument(Path.GetFullPath(file), File.ReadAllText(file)));
            }
            return docs;
        }

        private static void RollbackPending(PendingFixState pending, string reason)
        {
            var store = new BackupStore();
            bool allRestored = pending.files.Count > 0;
            for (int i = pending.files.Count - 1; i >= 0; i--)
            {
                if (!store.RestoreBackup(pending.files[i].backupId))
                {
                    allRestored = false;
                }
            }

            var result = new FixTransactionResult
            {
                succeeded = false,
                reverted = allRestored,
                findingCleared = false,
                newFindingsCount = 0,
                ruleId = pending.summaryRuleId,
                filePath = pending.files.Count > 0 ? pending.files[0].filePath : string.Empty,
                backupId = pending.files.Count > 0 ? pending.files[0].backupId : string.Empty,
                message = reason,
                timestampUtc = DateTime.UtcNow.ToString("O")
            };

            WriteLastResult(result);
            TryDeletePending();
            Debug.LogError($"[SyncSentry] {reason}");
            OnTransactionCompleted?.Invoke(result);
            EditorApplication.delayCall += () => AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static string ResolveFullPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            return Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), path));
        }

        private static PendingFixState ReadPending()
        {
            try
            {
                string json = File.ReadAllText(PendingPath);
                return string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<PendingFixState>(json);
            }
            catch
            {
                return null;
            }
        }

        private static void TryDeletePending()
        {
            try
            {
                if (File.Exists(PendingPath)) File.Delete(PendingPath);
            }
            catch
            {
                // Ignore cleanup failure; next reload will re-check.
            }
        }

        private static void WriteLastResult(FixTransactionResult result)
        {
            Directory.CreateDirectory(StateDir);
            File.WriteAllText(LastResultPath, JsonUtility.ToJson(result, true));
        }

        private static bool HasUtf8Bom(string path)
        {
            byte[] head = new byte[3];
            using (FileStream fs = File.OpenRead(path))
            {
                if (fs.Read(head, 0, 3) < 3) return false;
            }
            return head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF;
        }
    }
}

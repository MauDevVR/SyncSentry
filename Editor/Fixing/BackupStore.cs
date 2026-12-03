using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SyncSentry.Editor.Fixing
{
    [Serializable]
    public sealed class BackupEntry
    {
        public string id;
        public string filePath;
        public string backupFile;
        public string ruleId;
        public string timestampUtc;
    }

    [Serializable]
    internal sealed class BackupManifest
    {
        public List<BackupEntry> entries = new List<BackupEntry>();
    }

    public sealed class BackupStore
    {
        private readonly string _storageRoot;
        private readonly string _manifestPath;

        public BackupStore(string storageRoot = null)
        {
            _storageRoot = string.IsNullOrEmpty(storageRoot)
                ? Path.Combine(Directory.GetCurrentDirectory(), "Library", "SyncSentry", "Backups")
                : storageRoot;
            _manifestPath = Path.Combine(_storageRoot, "backups.json");
        }

        public string StorageRoot => _storageRoot;

        public BackupEntry CreateBackup(string filePath, string ruleId)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                throw new FileNotFoundException("Cannot create backup for missing file.", filePath);
            }

            Directory.CreateDirectory(_storageRoot);

            string id = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
            string backupFile = $"{id}.bak";
            string backupFullPath = Path.Combine(_storageRoot, backupFile);
            File.WriteAllBytes(backupFullPath, File.ReadAllBytes(filePath));

            var entry = new BackupEntry
            {
                id = id,
                filePath = Path.GetFullPath(filePath),
                backupFile = backupFile,
                ruleId = ruleId ?? string.Empty,
                timestampUtc = DateTime.UtcNow.ToString("O")
            };

            BackupManifest manifest = LoadManifest();
            manifest.entries.Add(entry);
            SaveManifest(manifest);
            return entry;
        }

        public bool RestoreBackup(string backupId)
        {
            if (string.IsNullOrEmpty(backupId)) return false;

            BackupManifest manifest = LoadManifest();
            BackupEntry entry = manifest.entries.FirstOrDefault(e => string.Equals(e.id, backupId, StringComparison.Ordinal));
            if (entry == null) return false;

            string backupFullPath = Path.Combine(_storageRoot, entry.backupFile);
            if (!File.Exists(backupFullPath)) return false;

            string dir = Path.GetDirectoryName(entry.filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllBytes(entry.filePath, File.ReadAllBytes(backupFullPath));
            return true;
        }

        public IReadOnlyList<BackupEntry> ListBackups()
        {
            BackupManifest manifest = LoadManifest();
            return manifest.entries
                .OrderByDescending(e => e.timestampUtc, StringComparer.Ordinal)
                .ToList();
        }

        private BackupManifest LoadManifest()
        {
            if (!File.Exists(_manifestPath))
            {
                return new BackupManifest();
            }

            string json = File.ReadAllText(_manifestPath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new BackupManifest();
            }

            return JsonUtility.FromJson<BackupManifest>(json) ?? new BackupManifest();
        }

        private void SaveManifest(BackupManifest manifest)
        {
            Directory.CreateDirectory(_storageRoot);
            File.WriteAllText(_manifestPath, JsonUtility.ToJson(manifest, true));
        }
    }
}

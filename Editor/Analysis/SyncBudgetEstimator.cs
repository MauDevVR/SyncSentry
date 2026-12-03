using System;
using System.Collections.Generic;
using VRC.SDKBase;

namespace SyncSentry.Editor.Analysis
{
    public enum SyncBudgetLevel
    {
        Ok,
        Warning,
        OverBudget
    }

    public sealed class SyncBudgetResult
    {
        public int EstimatedBytes { get; set; }
        public int FieldCount { get; set; }
        public bool HasArray { get; set; }
        public bool HasString { get; set; }
        public bool HasVariableLength { get; set; }
        public SyncBudgetLevel Level { get; set; }
    }

    public static class SyncBudgetEstimator
    {
        public const int ContinuousHardLimitBytes = 200;
        public const int ContinuousWarnBytes = 150;
        public const int ManualHardLimitBytes = 280000;
        public const int ManualWarnBytes = 4096;

        public static SyncBudgetResult Estimate(IDictionary<string, string> syncedFieldTypes, Networking.SyncType syncType)
        {
            SyncModeKind mode = syncType == Networking.SyncType.Continuous
                ? SyncModeKind.Continuous
                : (syncType == Networking.SyncType.None ? SyncModeKind.None : SyncModeKind.Manual);
            return Estimate(syncedFieldTypes, mode);
        }

        public static SyncBudgetResult Estimate(IDictionary<string, string> syncedFieldTypes, SyncModeKind mode)
        {
            var result = new SyncBudgetResult { Level = SyncBudgetLevel.Ok };
            if (syncedFieldTypes == null || syncedFieldTypes.Count == 0 ||
                mode == SyncModeKind.None || mode == SyncModeKind.NoVariableSync)
            {
                return result;
            }

            int totalBytes = 0;
            int variableCount = 0;

            foreach (KeyValuePair<string, string> kvp in syncedFieldTypes)
            {
                string typeName = (kvp.Value ?? string.Empty).Trim();
                int bytes = EstimateTypeBytes(typeName, out bool isArray, out bool isString, out bool isVarLen);
                totalBytes += bytes;
                if (isArray) result.HasArray = true;
                if (isString) result.HasString = true;
                if (isVarLen)
                {
                    result.HasVariableLength = true;
                    variableCount++;
                }
            }

            result.FieldCount = syncedFieldTypes.Count;
            result.EstimatedBytes = totalBytes;

            if (mode == SyncModeKind.Continuous)
            {
                if (totalBytes > ContinuousHardLimitBytes || result.HasArray)
                {
                    result.Level = SyncBudgetLevel.OverBudget;
                }
                else if (totalBytes >= ContinuousWarnBytes || result.HasString)
                {
                    result.Level = SyncBudgetLevel.Warning;
                }
            }
            else if (mode == SyncModeKind.Manual || mode == SyncModeKind.Any || mode == SyncModeKind.Unknown)
            {
                if (totalBytes >= ManualHardLimitBytes)
                {
                    result.Level = SyncBudgetLevel.OverBudget;
                }
                else if (totalBytes >= ManualWarnBytes || (result.HasVariableLength && variableCount >= 3))
                {
                    result.Level = SyncBudgetLevel.Warning;
                }
            }

            return result;
        }

        public static int EstimateTypeBytes(string rawType, out bool isArray, out bool isString, out bool isVariableLength)
        {
            isArray = false;
            isString = false;
            isVariableLength = false;

            string type = Simplify(rawType);
            if (type.EndsWith("[]", StringComparison.Ordinal))
            {
                // shortcut: static byte estimate uses 64B per string/array since runtime lengths are unknown; upgrade with runtime serialization profiling if needed.
                isArray = true;
                isVariableLength = true;
                return 64;
            }

            switch (type)
            {
                case "bool":
                case "Boolean":
                case "byte":
                case "Byte":
                case "sbyte":
                case "SByte":
                    return 1;
                case "short":
                case "Int16":
                case "ushort":
                case "UInt16":
                case "char":
                case "Char":
                    return 2;
                case "int":
                case "Int32":
                case "uint":
                case "UInt32":
                case "float":
                case "Single":
                case "Color32":
                    return 4;
                case "long":
                case "Int64":
                case "ulong":
                case "UInt64":
                case "double":
                case "Double":
                case "Vector2":
                    return 8;
                case "Vector3":
                    return 12;
                case "Vector4":
                case "Quaternion":
                case "Color":
                    return 16;
                case "string":
                case "String":
                    isString = true;
                    isVariableLength = true;
                    return 64;
                case "VRCUrl":
                    isVariableLength = true;
                    return 128;
                default:
                    return 8;
            }
        }

        private static string Simplify(string rawType)
        {
            string t = (rawType ?? string.Empty).Replace(" ", string.Empty);
            if (t.EndsWith("[]", StringComparison.Ordinal))
            {
                return t;
            }
            int lastDot = t.LastIndexOf('.');
            return lastDot >= 0 ? t.Substring(lastDot + 1) : t;
        }
    }
}

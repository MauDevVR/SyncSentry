using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SyncSentry.Editor.Fixing;

namespace SyncSentry.Editor.Analysis
{
    public enum FindingSeverity
    {
        Info,
        Warning,
        Error
    }

    public enum FixSafety
    {
        Safe,
        RequiresApproval,
        Manual
    }

    public enum SyncModeKind
    {
        Unknown,
        Any,
        None,
        NoVariableSync,
        Continuous,
        Manual
    }

    public sealed class SourceDocument
    {
        private SyntaxTree _tree;
        private string[] _lines;

        public string FilePath { get; }
        public string Content { get; }

        public SourceDocument(string filePath, string content)
        {
            FilePath = filePath ?? string.Empty;
            Content = content ?? string.Empty;
        }

        public SyntaxTree Tree
        {
            get
            {
                if (_tree == null)
                {
                    _tree = CSharpSyntaxTree.ParseText(Content, path: FilePath);
                }
                return _tree;
            }
        }

        public string[] Lines
        {
            get
            {
                if (_lines == null)
                {
                    _lines = Content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                }
                return _lines;
            }
        }
    }

    public sealed class SyncFinding
    {
        public string RuleId { get; set; }
        public FindingSeverity Severity { get; set; }
        public FixSafety Safety { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string ClassName { get; set; }
        public string MemberName { get; set; }
        public string Reason { get; set; }
        public string SuggestedFix { get; set; }
        public string DiagnosticKey { get; set; }
    }

    public sealed class FixPreview
    {
        public string FilePath { get; set; }
        public string OriginalSource { get; set; }
        public string UpdatedSource { get; set; }
        public string UnifiedDiff { get; set; }
        public bool HasChanges { get; set; }
        public bool SyntaxValid { get; set; }
        public string SyntaxError { get; set; }

        public static FixPreview NoChange(string filePath, string originalSource)
        {
            return new FixPreview
            {
                FilePath = filePath,
                OriginalSource = originalSource,
                UpdatedSource = originalSource,
                UnifiedDiff = string.Empty,
                HasChanges = false,
                SyntaxValid = true,
                SyntaxError = null
            };
        }

        public static FixPreview FromUpdated(string filePath, string originalSource, string updatedSource)
        {
            if (string.Equals(originalSource, updatedSource, StringComparison.Ordinal))
            {
                return NoChange(filePath, originalSource);
            }

            SyntaxTree parsed = CSharpSyntaxTree.ParseText(updatedSource, path: filePath ?? string.Empty);
            Diagnostic firstError = parsed.GetDiagnostics()
                .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);

            return new FixPreview
            {
                FilePath = filePath,
                OriginalSource = originalSource,
                UpdatedSource = updatedSource,
                UnifiedDiff = UnifiedDiffBuilder.Build(filePath, originalSource, updatedSource),
                HasChanges = true,
                SyntaxValid = firstError == null,
                SyntaxError = firstError != null ? firstError.GetMessage() : null
            };
        }
    }

    public interface ISyncRule
    {
        string RuleId { get; }
        IEnumerable<SyncFinding> Analyze(SourceDocument doc, ClassInfo cls, ProjectTypeIndex index);
        FixPreview BuildFix(SourceDocument doc, SyncFinding finding, ProjectTypeIndex index);
    }
}

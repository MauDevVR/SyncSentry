using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Reporting;
using UnityEditor;
using UnityEngine;

namespace SyncSentry.Editor.UI
{
    public sealed class DiffConfirmDialog : EditorWindow
    {
        private string _summary;
        private List<FixPreview> _previews = new List<FixPreview>();
        private bool _allowConfirm;
        private Action _onConfirm;
        private Vector2 _scroll;
        private GUIStyle _monoStyle;

        public static void ShowDiff(
            string title,
            string summary,
            IReadOnlyList<FixPreview> previews,
            bool allowConfirm,
            Action onConfirm)
        {
            DiffConfirmDialog window = CreateInstance<DiffConfirmDialog>();
            window.titleContent = new GUIContent(string.IsNullOrEmpty(title) ? SyncSentryLoc.Get("diff.defaultTitle") : title);
            window._summary = summary ?? string.Empty;
            window._previews = previews != null ? previews.Where(p => p != null).ToList() : new List<FixPreview>();
            window._allowConfirm = allowConfirm;
            window._onConfirm = onConfirm;
            window.minSize = new Vector2(460f, 360f);
            window.ShowUtility();
        }

        private void OnGUI()
        {
            if (_monoStyle == null)
            {
                _monoStyle = new GUIStyle(EditorStyles.label)
                {
                    font = EditorStyles.standardFont,
                    richText = true,
                    wordWrap = false
                };
                Font mono = Font.CreateDynamicFontFromOSFont("Consolas", 12);
                if (mono != null) _monoStyle.font = mono;
            }

            if (!string.IsNullOrEmpty(_summary))
            {
                EditorGUILayout.HelpBox(_summary, _allowConfirm ? MessageType.Warning : MessageType.Info);
            }

            bool allValid = _previews.Count > 0 && _previews.All(p => p.SyntaxValid);
            bool anyChanges = _previews.Any(p => p.HasChanges);
            if (!anyChanges)
            {
                EditorGUILayout.HelpBox(SyncSentryLoc.Get("diff.noChanges"), MessageType.Info);
            }
            else if (!allValid)
            {
                FixPreview invalid = _previews.First(p => !p.SyntaxValid);
                EditorGUILayout.HelpBox(SyncSentryLoc.Format("diff.syntaxError", invalid.SyntaxError), MessageType.Error);
            }

            string projectRoot = Directory.GetCurrentDirectory();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (FixPreview preview in _previews)
            {
                string rel = ReportExporter.ToDisplayPath(preview.FilePath, projectRoot);
                EditorGUILayout.LabelField(rel, EditorStyles.boldLabel);

                string diff = string.IsNullOrEmpty(preview.UnifiedDiff) ? SyncSentryLoc.Get("diff.noDiff") : preview.UnifiedDiff;
                string colorized = ColorizeUnifiedDiff(diff);
                EditorGUILayout.SelectableLabel(colorized, _monoStyle, GUILayout.ExpandWidth(true), GUILayout.Height(Mathf.Max(60f, CountLines(diff) * 16f + 8f)));
                EditorGUILayout.Space(6f);
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (_allowConfirm)
                {
                    string cancelLabel = SyncSentryLoc.Get("diff.cancel");
                    float cancelW = Mathf.Max(110f, GUI.skin.button.CalcSize(new GUIContent(cancelLabel)).x + 24f);
                    if (GUILayout.Button(cancelLabel, GUILayout.Width(cancelW), GUILayout.Height(26f)))
                    {
                        Close();
                    }

                    using (new EditorGUI.DisabledScope(!anyChanges || !allValid))
                    {
                        string confirmLabel = SyncSentryLoc.Get("diff.confirmApply");
                        float confirmW = Mathf.Max(140f, GUI.skin.button.CalcSize(new GUIContent(confirmLabel)).x + 24f);
                        if (GUILayout.Button(confirmLabel, GUILayout.Width(confirmW), GUILayout.Height(26f)))
                        {
                            Action callback = _onConfirm;
                            Close();
                            callback?.Invoke();
                        }
                    }
                }
                else
                {
                    string closeLabel = SyncSentryLoc.Get("diff.close");
                    float closeW = Mathf.Max(110f, GUI.skin.button.CalcSize(new GUIContent(closeLabel)).x + 24f);
                    if (GUILayout.Button(closeLabel, GUILayout.Width(closeW), GUILayout.Height(26f)))
                    {
                        Close();
                    }
                }
            }
            EditorGUILayout.Space(4f);
        }

        private static string ColorizeUnifiedDiff(string diff)
        {
            string[] lines = diff.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string escaped = lines[i].Replace("<", "\u2039").Replace(">", "\u203A");
                if (escaped.StartsWith("+++", StringComparison.Ordinal) || escaped.StartsWith("---", StringComparison.Ordinal))
                {
                    lines[i] = $"<b>{escaped}</b>";
                }
                else if (escaped.StartsWith("@@", StringComparison.Ordinal))
                {
                    lines[i] = $"<color=#4FC1FF>{escaped}</color>";
                }
                else if (escaped.StartsWith("+", StringComparison.Ordinal))
                {
                    lines[i] = $"<color=#6CCB5F>{escaped}</color>";
                }
                else if (escaped.StartsWith("-", StringComparison.Ordinal))
                {
                    lines[i] = $"<color=#F48771>{escaped}</color>";
                }
                else
                {
                    lines[i] = escaped;
                }
            }
            return string.Join("\n", lines);
        }

        private static int CountLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') count++;
            }
            return count;
        }
    }
}

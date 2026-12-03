using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SyncSentry.Editor.Analysis;
using SyncSentry.Editor.Fixing;
using SyncSentry.Editor.Reporting;
using SyncSentry.Editor.Tools;
using SyncSentry.Runtime;
using UdonSharp;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;
using VRC.Udon;

namespace SyncSentry.Editor.UI
{
    public sealed class SyncSentryWindow : EditorWindow
    {
        private sealed class SceneUdonEntry
        {
            public GameObject Target;
            public UdonBehaviour Behaviour;
            public string ScriptName;
            public Networking.SyncType SyncMethod;
            public Networking.SyncType? ExpectedSyncMethod;
            public bool HasProgramSource;
            public bool IsMonitor;
            public int SyncedFieldCount;
            public SyncBudgetResult Budget;
            public int FindingCount;
        }

        private readonly SyncSentryAnalyzer _analyzer = new SyncSentryAnalyzer();
        private readonly BackupStore _backupStore = new BackupStore();

        private List<SourceDocument> _docs = new List<SourceDocument>();
        private ProjectTypeIndex _typeIndex;
        private IReadOnlyList<SyncFinding> _findings = Array.Empty<SyncFinding>();
        private IReadOnlyList<BackupEntry> _backups = Array.Empty<BackupEntry>();
        private readonly List<SceneUdonEntry> _sceneEntries = new List<SceneUdonEntry>();

        private bool _sceneHasMonitor;
        private SyncSentryMonitor _sceneMonitorInstance;
        private int _sceneManualCount;
        private int _sceneContinuousCount;
        private bool _sceneDirty = true;

        private int _selectedTab;
        private bool _filterSS001 = true;
        private bool _filterSS002 = true;
        private bool _filterSS003 = true;
        private bool _filterSS004 = true;
        private bool _filterSS005 = true;
        private bool _filterSS006 = true;
        private int _severityFilterIndex; // 0=All, 1=Info, 2=Warning, 3=Error
        private string _searchText = string.Empty;

        private Vector2 _scrollFindings;
        private Vector2 _scrollScene;
        private Vector2 _scrollToolkit;
        private Vector2 _scrollBackups;

        private GUIStyle _titleStyle;
        private GUIStyle _subtitleStyle;
        private GUIStyle _kpiNumberStyle;
        private GUIStyle _kpiTitleStyle;
        private GUIStyle _kpiSubStyle;
        private GUIStyle _pillTextStyle;
        private GUIStyle _mutedLabelStyle;
        private GUIStyle _cardTitleStyle;
        private GUIStyle _wrapStyle;
        private GUIStyle _wrapMiniStyle;
        private GUIStyle _linkStyle;

        [MenuItem("Tools/SyncSentry")]
        public static void OpenWindow()
        {
            SyncSentryWindow window = GetWindow<SyncSentryWindow>("SyncSentry");
            window.minSize = new Vector2(320f, 420f);
            window.RefreshAnalysis();
        }

        private void OnEnable()
        {
            FixTransactionManager.OnTransactionCompleted += HandleTransactionCompleted;
            EditorApplication.hierarchyChanged += HandleHierarchyChanged;
            RefreshAnalysis();
        }

        private void OnDisable()
        {
            FixTransactionManager.OnTransactionCompleted -= HandleTransactionCompleted;
            EditorApplication.hierarchyChanged -= HandleHierarchyChanged;
        }

        private void HandleTransactionCompleted(FixTransactionResult result)
        {
            RefreshAnalysis();
            Repaint();
        }

        private void HandleHierarchyChanged()
        {
            _sceneDirty = true;
            Repaint();
        }

        private void RefreshAnalysis()
        {
            _docs = FixTransactionManager.CollectProjectDocuments();
            _typeIndex = new ProjectTypeIndex(_docs);
            _findings = _analyzer.Analyze(_docs);
            _backups = _backupStore.ListBackups();
            ScanActiveScene();
        }

        private void ScanActiveScene()
        {
            _sceneDirty = false;
            _sceneEntries.Clear();
            _sceneHasMonitor = false;
            _sceneMonitorInstance = null;
            _sceneManualCount = 0;
            _sceneContinuousCount = 0;

            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.isLoaded) return;

            foreach (GameObject root in activeScene.GetRootGameObjects())
            {
                UdonBehaviour[] udons = root.GetComponentsInChildren<UdonBehaviour>(true);
                foreach (UdonBehaviour udon in udons)
                {
                    if (udon == null) continue;

                    string scriptName = SyncSentryLoc.Get("scene.noProgram");
                    bool hasProgram = udon.programSource != null;
                    if (udon.programSource is UdonSharpProgramAsset uspa)
                    {
                        scriptName = uspa.sourceCsScript != null ? uspa.sourceCsScript.name : uspa.name;
                    }
                    else if (hasProgram)
                    {
                        scriptName = udon.programSource.name;
                    }

                    SyncSentryMonitor monitor = udon.GetComponent<SyncSentryMonitor>();
                    bool isMonitor = monitor != null;
                    if (isMonitor)
                    {
                        _sceneHasMonitor = true;
                        if (_sceneMonitorInstance == null) _sceneMonitorInstance = monitor;
                    }

                    Networking.SyncType syncType = udon.SyncMethod;
                    if (syncType == Networking.SyncType.Manual) _sceneManualCount++;
                    else if (syncType == Networking.SyncType.Continuous) _sceneContinuousCount++;

                    ClassInfo cls = hasProgram ? _typeIndex?.FindClass(scriptName) : null;
                    Dictionary<string, string> fieldTypes = cls != null ? _typeIndex.GetAllSyncedFieldTypes(cls) : null;
                    int syncedFields = fieldTypes != null ? fieldTypes.Count : 0;
                    SyncBudgetResult budget = SyncBudgetEstimator.Estimate(fieldTypes, syncType);

                    Networking.SyncType? expectedSync = null;
                    if (cls != null && SceneSyncValidator.TryMapExpectedSyncType(_typeIndex.ResolveSyncMode(cls), out Networking.SyncType mapped) && mapped != syncType)
                    {
                        expectedSync = mapped;
                    }

                    int findingCount = hasProgram
                        ? _findings.Count(f => string.Equals(f.ClassName, scriptName, StringComparison.Ordinal))
                        : 0;

                    _sceneEntries.Add(new SceneUdonEntry
                    {
                        Target = udon.gameObject,
                        Behaviour = udon,
                        ScriptName = scriptName,
                        SyncMethod = syncType,
                        ExpectedSyncMethod = expectedSync,
                        HasProgramSource = hasProgram,
                        IsMonitor = isMonitor,
                        SyncedFieldCount = syncedFields,
                        Budget = budget,
                        FindingCount = findingCount
                    });
                }
            }
        }

        private void OnGUI()
        {
            EnsureStyles();
            if (_sceneDirty)
            {
                ScanActiveScene();
            }

            float innerWidth = Mathf.Max(260f, position.width - 16f);

            DrawHeaderBanner(innerWidth);
            GUILayout.Space(6f);
            DrawKpiRow(innerWidth);
            DrawLastOperationBanner();
            GUILayout.Space(6f);

            DrawTabBar(innerWidth);
            GUILayout.Space(6f);

            switch (_selectedTab)
            {
                case 0:
                    DrawAnalysisTab(innerWidth);
                    break;
                case 1:
                    DrawSceneTab(innerWidth);
                    break;
                case 2:
                    DrawToolkitTab(innerWidth);
                    break;
                case 3:
                    DrawBackupsTab(innerWidth);
                    break;
            }
        }

        private void DrawTabBar(float innerWidth)
        {
            string toolkitKey = position.width < 460f ? "tab.toolkitShort" : "tab.toolkit";
            string[] tabs =
            {
                SyncSentryLoc.Format("tab.analysis", _findings.Count),
                SyncSentryLoc.Format("tab.scene", _sceneEntries.Count),
                SyncSentryLoc.Get(toolkitKey),
                SyncSentryLoc.Format("tab.backups", _backups.Count)
            };

            float maxTabW = 0f;
            foreach (string t in tabs)
            {
                maxTabW = Mathf.Max(maxTabW, MeasureButtonWidth(t, 12f));
            }

            bool twoRows = maxTabW * 4f + 16f > innerWidth;

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                if (twoRows)
                {
                    _selectedTab = GUILayout.SelectionGrid(_selectedTab, tabs, 2, GUILayout.Width(innerWidth), GUILayout.Height(48f));
                }
                else
                {
                    _selectedTab = GUILayout.Toolbar(_selectedTab, tabs, GUILayout.Width(innerWidth), GUILayout.Height(25f));
                }
                GUILayout.Space(8f);
            }
        }

        private void DrawHeaderBanner(float innerWidth)
        {
            int safeCount = _findings.Count(f => f.Safety == FixSafety.Safe);
            int errorCount = _findings.Count(f => f.Severity == FindingSeverity.Error);

            Color healthColor;
            string healthLabel;
            if (errorCount > 0)
            {
                healthColor = AccentRed;
                healthLabel = SyncSentryLoc.Get("health.crit");
            }
            else if (_findings.Count > 0)
            {
                healthColor = AccentAmber;
                healthLabel = SyncSentryLoc.Get("health.warn");
            }
            else
            {
                healthColor = AccentGreen;
                healthLabel = SyncSentryLoc.Get("health.ok");
            }

            string scanText = SyncSentryLoc.Get("btn.scan");
            string fixFullText = SyncSentryLoc.Format("btn.fixSafe", safeCount);
            string fixShortText = SyncSentryLoc.Format("btn.fixSafeShort", safeCount);
            string jsonText = SyncSentryLoc.Get("btn.json");
            string mdText = SyncSentryLoc.Get("btn.md");

            float scanW = MeasureButtonWidth(scanText, 16f);
            float fixFullW = MeasureButtonWidth(fixFullText, 16f);
            float jsonW = MeasureButtonWidth(jsonText, 14f);
            float mdW = MeasureButtonWidth(mdText, 14f);
            float fullRowW = scanW + fixFullW + jsonW + mdW + 16f;

            float titleBlockMinW = 320f;
            bool sideBySide = innerWidth >= titleBlockMinW + fullRowW + 24f;
            bool stackTwoBtnRows = !sideBySide && fullRowW > innerWidth;

            Rect headerRect = EditorGUILayout.BeginVertical();
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(headerRect, HeaderBg);
                EditorGUI.DrawRect(new Rect(headerRect.x, headerRect.y, 4f, headerRect.height), healthColor);
                EditorGUI.DrawRect(new Rect(headerRect.x, headerRect.yMax - 1f, headerRect.width, 1f), CardBorder);
            }

            GUILayout.Space(7f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12f);
                using (new EditorGUILayout.VerticalScope())
                {
                    DrawHeaderTitleRow(healthLabel, healthColor, innerWidth);
                    string subtitleKey = innerWidth < 500f ? "header.subtitleShort" : "header.subtitle";
                    GUILayout.Label(SyncSentryLoc.Get(subtitleKey), _subtitleStyle);

                    if (!sideBySide)
                    {
                        GUILayout.Space(6f);
                        DrawHeaderButtons(safeCount, stackTwoBtnRows, fixShortText, fixFullText);
                    }
                }

                if (sideBySide)
                {
                    GUILayout.Space(8f);
                    using (new EditorGUILayout.VerticalScope(GUILayout.Width(fullRowW)))
                    {
                        GUILayout.Space(4f);
                        DrawHeaderButtons(safeCount, twoRows: false, fixShortText, fixFullText, scanW, fixFullW, jsonW, mdW);
                    }
                }
                GUILayout.Space(8f);
            }
            GUILayout.Space(7f);
            EditorGUILayout.EndVertical();
        }

        private void DrawHeaderTitleRow(string healthLabel, Color healthColor, float innerWidth)
        {
            bool showFullLang = innerWidth >= 500f;
            float langWidth = showFullLang ? 116f : 52f;
            int currentLang = (int)SyncSentryLoc.Current;

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("SyncSentry", _titleStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(6f);
                if (innerWidth >= 340f)
                {
                    DrawPill("v0.1.0", AccentSlate, Color.white);
                    GUILayout.Space(4f);
                }
                DrawPill(healthLabel, healthColor, Color.white);
                GUILayout.FlexibleSpace();

                string[] langOptions = showFullLang ? SyncSentryLoc.LanguageLabels : SyncSentryLoc.CompactLanguageLabels;
                int nextLang = EditorGUILayout.Popup(currentLang, langOptions, EditorStyles.toolbarPopup, GUILayout.Width(langWidth));
                if (nextLang != currentLang)
                {
                    SyncSentryLoc.Current = (SyncSentryLanguage)nextLang;
                    Repaint();
                }
            }
        }

        private void DrawHeaderButtons(
            int safeCount,
            bool twoRows,
            string fixShortText,
            string fixFullText,
            float scanW = 0f,
            float fixFullW = 0f,
            float jsonW = 0f,
            float mdW = 0f)
        {
            string scanText = SyncSentryLoc.Get("btn.scan");
            string jsonText = SyncSentryLoc.Get("btn.json");
            string mdText = SyncSentryLoc.Get("btn.md");

            if (twoRows)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(scanText, GUILayout.Height(23f), GUILayout.ExpandWidth(true)))
                    {
                        RefreshAnalysis();
                    }

                    using (new EditorGUI.DisabledScope(safeCount == 0))
                    {
                        if (GUILayout.Button(fixShortText, GUILayout.Height(23f), GUILayout.ExpandWidth(true)))
                        {
                            RunFixAllSafe();
                        }
                    }
                }
                GUILayout.Space(3f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(jsonText, GUILayout.Height(22f), GUILayout.ExpandWidth(true)))
                    {
                        ExportReport("json");
                    }
                    if (GUILayout.Button(mdText, GUILayout.Height(22f), GUILayout.ExpandWidth(true)))
                    {
                        ExportReport("md");
                    }
                }
            }
            else
            {
                bool expand = scanW <= 0f;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(scanText, GUILayout.Height(24f), expand ? GUILayout.ExpandWidth(true) : GUILayout.Width(scanW)))
                    {
                        RefreshAnalysis();
                    }

                    using (new EditorGUI.DisabledScope(safeCount == 0))
                    {
                        if (GUILayout.Button(fixFullText, GUILayout.Height(24f), expand ? GUILayout.ExpandWidth(true) : GUILayout.Width(fixFullW)))
                        {
                            RunFixAllSafe();
                        }
                    }

                    if (GUILayout.Button(jsonText, GUILayout.Height(24f), GUILayout.Width(jsonW > 0f ? jsonW : MeasureButtonWidth(jsonText, 14f))))
                    {
                        ExportReport("json");
                    }

                    if (GUILayout.Button(mdText, GUILayout.Height(24f), GUILayout.Width(mdW > 0f ? mdW : MeasureButtonWidth(mdText, 14f))))
                    {
                        ExportReport("md");
                    }
                }
            }
        }

        private void DrawKpiRow(float innerWidth)
        {
            int c1 = _findings.Count(f => f.RuleId == "SS001");
            int c2 = _findings.Count(f => f.RuleId == "SS002");
            int c3 = _findings.Count(f => f.RuleId == "SS003");
            int c4 = _findings.Count(f => f.RuleId == "SS004");
            int c5 = _findings.Count(f => f.RuleId == "SS005");
            int c6 = _findings.Count(f => f.RuleId == "SS006");

            int safe = _findings.Count(f => f.Safety == FixSafety.Safe);
            int approval = _findings.Count(f => f.Safety == FixSafety.RequiresApproval);
            int manual = _findings.Count(f => f.Safety == FixSafety.Manual);

            string t1 = SyncSentryLoc.Get("kpi.scripts");
            string s1 = SyncSentryLoc.Get("kpi.scriptsSub");
            string t2 = SyncSentryLoc.Get("kpi.findings");
            string s2 = $"01:{c1} 02:{c2} 03:{c3} 04:{c4} 05:{c5} 06:{c6}";
            string t3 = SyncSentryLoc.Get("kpi.safeFixes");
            string s3 = SyncSentryLoc.Format("kpi.safeFixesSub", approval, manual);
            string t4 = SyncSentryLoc.Get("kpi.scene");
            string s4 = SyncSentryLoc.Format("kpi.sceneSub", _sceneManualCount, _sceneContinuousCount, SyncSentryLoc.Get(_sceneHasMonitor ? "yes" : "no"));

            float neededPerCard = Mathf.Max(
                Mathf.Max(MeasureLabelWidth(t1, _kpiTitleStyle, 22f), MeasureLabelWidth(s1, _kpiSubStyle, 22f)),
                Mathf.Max(MeasureLabelWidth(t3, _kpiTitleStyle, 22f), MeasureLabelWidth(s3, _kpiSubStyle, 22f)));
            neededPerCard = Mathf.Max(neededPerCard, MeasureLabelWidth(s4, _kpiSubStyle, 22f));

            bool twoByTwo = innerWidth < Mathf.Max(580f, neededPerCard * 4f + 24f);

            if (twoByTwo)
            {
                float cardW = Mathf.Max(120f, (innerWidth - 6f) * 0.5f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    DrawKpiCard(t1, _docs.Count.ToString(), s1, AccentBlue, cardW);
                    GUILayout.Space(6f);
                    DrawKpiCard(t2, _findings.Count.ToString(), s2, _findings.Count == 0 ? AccentGreen : AccentAmber, cardW);
                    GUILayout.Space(8f);
                }

                GUILayout.Space(6f);

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    DrawKpiCard(t3, safe.ToString(), s3, safe > 0 ? AccentGreen : AccentSlate, cardW);
                    GUILayout.Space(6f);
                    DrawKpiCard(t4, _sceneEntries.Count.ToString(), s4, _sceneHasMonitor ? AccentPurple : AccentAmber, cardW);
                    GUILayout.Space(8f);
                }
            }
            else
            {
                float cardW = Mathf.Max(140f, (innerWidth - 18f) * 0.25f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    DrawKpiCard(t1, _docs.Count.ToString(), s1, AccentBlue, cardW);
                    GUILayout.Space(6f);
                    DrawKpiCard(t2, _findings.Count.ToString(), s2, _findings.Count == 0 ? AccentGreen : AccentAmber, cardW);
                    GUILayout.Space(6f);
                    DrawKpiCard(t3, safe.ToString(), s3, safe > 0 ? AccentGreen : AccentSlate, cardW);
                    GUILayout.Space(6f);
                    DrawKpiCard(t4, _sceneEntries.Count.ToString(), s4, _sceneHasMonitor ? AccentPurple : AccentAmber, cardW);
                    GUILayout.Space(8f);
                }
            }
        }

        private void DrawKpiCard(string title, string value, string caption, Color accent, float width)
        {
            Rect rect = EditorGUILayout.BeginVertical(GUILayout.Width(width));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, CardBg);
                DrawRectBorder(rect, CardBorder);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 3f), accent);
            }

            GUILayout.Space(7f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(9f);
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Label(title, _kpiTitleStyle);
                    GUILayout.Label(value, _kpiNumberStyle);
                    GUILayout.Label(caption, _kpiSubStyle);
                }
                GUILayout.Space(6f);
            }
            GUILayout.Space(5f);
            EditorGUILayout.EndVertical();
        }

        private void DrawLastOperationBanner()
        {
            FixTransactionResult last = FixTransactionManager.GetLastResult();
            if (last == null || string.IsNullOrEmpty(last.message)) return;

            GUILayout.Space(6f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                MessageType msgType = last.succeeded ? MessageType.Info : MessageType.Error;
                EditorGUILayout.HelpBox(SyncSentryLoc.Format("dialog.lastOp", last.message), msgType);
                GUILayout.Space(8f);
            }
        }

        private void DrawAnalysisTab(float innerWidth)
        {
            int c1 = _findings.Count(f => f.RuleId == "SS001");
            int c2 = _findings.Count(f => f.RuleId == "SS002");
            int c3 = _findings.Count(f => f.RuleId == "SS003");
            int c4 = _findings.Count(f => f.RuleId == "SS004");
            int c5 = _findings.Count(f => f.RuleId == "SS005");
            int c6 = _findings.Count(f => f.RuleId == "SS006");

            string sevLabel = SyncSentryLoc.Get("filter.severity");
            string searchLabel = SyncSentryLoc.Get("filter.search");
            float sevLabelW = MeasureLabelWidth(sevLabel, _mutedLabelStyle, 4f);
            float searchLabelW = MeasureLabelWidth(searchLabel, _mutedLabelStyle, 4f);
            float togglesW = 68f * 6f + 16f;
            bool compactFilter = innerWidth < togglesW + sevLabelW + 84f + searchLabelW + 120f;

            string[] severities = { SyncSentryLoc.Get("filter.all"), "Info", "Warning", "Error" };

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                Rect barRect = EditorGUILayout.BeginVertical();
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(barRect, CardBg);
                    DrawRectBorder(barRect, CardBorder);
                }

                GUILayout.Space(5f);
                if (compactFilter)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(6f);
                        _filterSS001 = GUILayout.Toggle(_filterSS001, $"SS001 ({c1})", EditorStyles.miniButtonLeft, GUILayout.ExpandWidth(true));
                        _filterSS002 = GUILayout.Toggle(_filterSS002, $"SS002 ({c2})", EditorStyles.miniButtonMid, GUILayout.ExpandWidth(true));
                        _filterSS003 = GUILayout.Toggle(_filterSS003, $"SS003 ({c3})", EditorStyles.miniButtonRight, GUILayout.ExpandWidth(true));
                        GUILayout.Space(6f);
                    }
                    GUILayout.Space(3f);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(6f);
                        _filterSS004 = GUILayout.Toggle(_filterSS004, $"SS004 ({c4})", EditorStyles.miniButtonLeft, GUILayout.ExpandWidth(true));
                        _filterSS005 = GUILayout.Toggle(_filterSS005, $"SS005 ({c5})", EditorStyles.miniButtonMid, GUILayout.ExpandWidth(true));
                        _filterSS006 = GUILayout.Toggle(_filterSS006, $"SS006 ({c6})", EditorStyles.miniButtonRight, GUILayout.ExpandWidth(true));
                        GUILayout.Space(6f);
                    }
                    GUILayout.Space(4f);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(6f);
                        _severityFilterIndex = EditorGUILayout.Popup(_severityFilterIndex, severities, GUILayout.Width(82f));
                        GUILayout.Space(6f);
                        EditorGUILayout.LabelField(searchLabel, _mutedLabelStyle, GUILayout.Width(searchLabelW));
                        _searchText = EditorGUILayout.TextField(_searchText, GUILayout.ExpandWidth(true));
                        if (!string.IsNullOrEmpty(_searchText) && GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f)))
                        {
                            _searchText = string.Empty;
                            GUI.FocusControl(null);
                        }
                        GUILayout.Space(6f);
                    }
                }
                else
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(6f);
                        _filterSS001 = GUILayout.Toggle(_filterSS001, $"SS001 ({c1})", EditorStyles.miniButtonLeft, GUILayout.Width(68f));
                        _filterSS002 = GUILayout.Toggle(_filterSS002, $"SS002 ({c2})", EditorStyles.miniButtonMid, GUILayout.Width(68f));
                        _filterSS003 = GUILayout.Toggle(_filterSS003, $"SS003 ({c3})", EditorStyles.miniButtonMid, GUILayout.Width(68f));
                        _filterSS004 = GUILayout.Toggle(_filterSS004, $"SS004 ({c4})", EditorStyles.miniButtonMid, GUILayout.Width(68f));
                        _filterSS005 = GUILayout.Toggle(_filterSS005, $"SS005 ({c5})", EditorStyles.miniButtonMid, GUILayout.Width(68f));
                        _filterSS006 = GUILayout.Toggle(_filterSS006, $"SS006 ({c6})", EditorStyles.miniButtonRight, GUILayout.Width(68f));

                        GUILayout.Space(10f);
                        EditorGUILayout.LabelField(sevLabel, _mutedLabelStyle, GUILayout.Width(sevLabelW));
                        _severityFilterIndex = EditorGUILayout.Popup(_severityFilterIndex, severities, GUILayout.Width(86f));

                        GUILayout.Space(10f);
                        EditorGUILayout.LabelField(searchLabel, _mutedLabelStyle, GUILayout.Width(searchLabelW));
                        _searchText = EditorGUILayout.TextField(_searchText, GUILayout.ExpandWidth(true));
                        if (!string.IsNullOrEmpty(_searchText) && GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f)))
                        {
                            _searchText = string.Empty;
                            GUI.FocusControl(null);
                        }
                        GUILayout.Space(6f);
                    }
                }
                GUILayout.Space(5f);
                EditorGUILayout.EndVertical();
                GUILayout.Space(8f);
            }

            GUILayout.Space(6f);

            List<SyncFinding> filtered = GetFilteredFindings();
            string projectRoot = Directory.GetCurrentDirectory();

            _scrollFindings = BeginVerticalOnlyScroll(_scrollFindings);
            if (filtered.Count == 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    Color emptyAccent = _findings.Count == 0 ? AccentGreen : AccentBlue;
                    BeginAccentCard(emptyAccent);
                    GUILayout.Label(
                        SyncSentryLoc.Get(_findings.Count == 0 ? "empty.cleanTitle" : "empty.filterTitle"),
                        _cardTitleStyle);
                    GUILayout.Label(
                        _findings.Count == 0
                            ? SyncSentryLoc.Format("empty.cleanBody", _docs.Count)
                            : SyncSentryLoc.Get("empty.filterBody"),
                        _wrapMiniStyle);
                    GUILayout.Space(5f);
                    DrawTwoAdaptiveButtons(
                        SyncSentryLoc.Get("btn.viewScene"), () => _selectedTab = 1,
                        SyncSentryLoc.Get("btn.openToolkit"), () => _selectedTab = 2,
                        innerWidth - 36f);
                    EndAccentCard();
                    GUILayout.Space(8f);
                }
            }
            else
            {
                foreach (SyncFinding f in filtered)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(8f);
                        DrawFindingCard(f, projectRoot, innerWidth);
                        GUILayout.Space(8f);
                    }
                    GUILayout.Space(4f);
                }
            }
            EndVerticalOnlyScroll();
        }

        private void DrawFindingCard(SyncFinding f, string projectRoot, float innerWidth)
        {
            string relPath = ReportExporter.ToDisplayPath(f.FilePath, projectRoot);
            Color sevColor = GetSeverityColor(f.Severity);
            Color ruleColor = GetRuleColor(f.RuleId);
            Color safetyColor = f.Safety == FixSafety.Safe
                ? AccentGreen
                : (f.Safety == FixSafety.RequiresApproval ? AccentAmber : AccentSlate);
            string safetyLabel = SyncSentryLoc.Get(
                f.Safety == FixSafety.Safe
                    ? "safety.safe"
                    : (f.Safety == FixSafety.RequiresApproval ? "safety.approval" : "safety.manual"));

            bool compact = innerWidth < 660f;
            string diffLabel = SyncSentryLoc.Get(compact ? "btn.diffShort" : "btn.diff");
            string fixLabel = SyncSentryLoc.Get("btn.fix");
            float diffW = MeasureButtonWidth(diffLabel, 14f);
            float fixW = MeasureButtonWidth(fixLabel, 14f);

            BeginAccentCard(sevColor);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawPill(f.RuleId, ruleColor, Color.white);
                GUILayout.Space(4f);
                DrawPill(f.Severity.ToString(), sevColor, Color.white);
                GUILayout.Space(4f);
                DrawPill(safetyLabel, safetyColor, Color.white);

                if (!compact)
                {
                    GUILayout.Space(8f);
                    if (GUILayout.Button($"{relPath}:{f.Line}  ({f.ClassName}.{f.MemberName})", _linkStyle))
                    {
                        InternalEditorUtility.OpenFileAtLineExternal(f.FilePath, f.Line);
                    }
                }

                GUILayout.FlexibleSpace();

                if (innerWidth >= 400f)
                {
                    using (new EditorGUI.DisabledScope(f.Safety == FixSafety.Manual))
                    {
                        if (GUILayout.Button(diffLabel, GUILayout.Width(diffW), GUILayout.Height(21f)))
                        {
                            PreviewSingleFix(f);
                        }
                        if (GUILayout.Button(fixLabel, GUILayout.Width(fixW), GUILayout.Height(21f)))
                        {
                            ApplySingleFixWithConfirm(f);
                        }
                    }
                }
            }

            if (compact)
            {
                GUILayout.Space(2f);
                if (GUILayout.Button($"{relPath}:{f.Line} ({f.ClassName}.{f.MemberName})", _linkStyle))
                {
                    InternalEditorUtility.OpenFileAtLineExternal(f.FilePath, f.Line);
                }
            }

            if (innerWidth < 400f)
            {
                GUILayout.Space(3f);
                using (new EditorGUI.DisabledScope(f.Safety == FixSafety.Manual))
                {
                    DrawTwoAdaptiveButtons(diffLabel, () => PreviewSingleFix(f), fixLabel, () => ApplySingleFixWithConfirm(f), innerWidth - 36f);
                }
            }

            GUILayout.Space(4f);
            GUILayout.Label($"{SyncSentryLoc.Get("label.reason")} {f.Reason}", _wrapStyle);
            GUILayout.Label($"{SyncSentryLoc.Get("label.fix")} {f.SuggestedFix}", _wrapMiniStyle);

            EndAccentCard();
        }

        private void DrawSceneTab(float innerWidth)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            string sceneTitle = activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.name)
                ? activeScene.name
                : SyncSentryLoc.Get("scene.untitled");

            string rescanText = SyncSentryLoc.Get("scene.rescan");
            string monitorActionText = SyncSentryLoc.Get(_sceneHasMonitor && _sceneMonitorInstance != null ? "scene.selectMonitor" : "scene.addMonitor");
            float actionsNeedW = MeasureButtonWidth(rescanText, 16f) + MeasureButtonWidth(monitorActionText, 16f) + 12f;
            bool compactHeader = innerWidth < actionsNeedW + 260f;

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                BeginAccentCard(_sceneHasMonitor ? AccentGreen : AccentAmber);

                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawPill(
                        SyncSentryLoc.Get(_sceneHasMonitor ? "scene.monitorActive" : "scene.noMonitor"),
                        _sceneHasMonitor ? AccentGreen : AccentAmber,
                        Color.white);
                    GUILayout.Space(8f);
                    GUILayout.Label($"{sceneTitle} ({_sceneEntries.Count})", _cardTitleStyle);
                    if (!compactHeader)
                    {
                        GUILayout.FlexibleSpace();
                        DrawSceneHeaderActions(false);
                    }
                }

                if (compactHeader)
                {
                    GUILayout.Space(5f);
                    DrawTwoAdaptiveButtons(
                        rescanText, ScanActiveScene,
                        monitorActionText, TriggerSceneMonitorAction,
                        innerWidth - 36f);
                }

                EndAccentCard();
                GUILayout.Space(8f);
            }

            GUILayout.Space(6f);

            _scrollScene = BeginVerticalOnlyScroll(_scrollScene);
            if (_sceneEntries.Count == 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    BeginAccentCard(AccentBlue);
                    GUILayout.Label(SyncSentryLoc.Get("scene.emptyTitle"), _cardTitleStyle);
                    GUILayout.Label(SyncSentryLoc.Get("scene.emptyBody"), _wrapMiniStyle);
                    EndAccentCard();
                    GUILayout.Space(8f);
                }
            }
            else
            {
                bool compactRow = innerWidth < 640f;
                foreach (SceneUdonEntry entry in _sceneEntries)
                {
                    bool hasMismatch = entry.ExpectedSyncMethod.HasValue;
                    bool overBudget = entry.Budget != null && entry.Budget.Level == SyncBudgetLevel.OverBudget;
                    bool warnBudget = entry.Budget != null && entry.Budget.Level == SyncBudgetLevel.Warning;

                    Color stripe = (!entry.HasProgramSource || overBudget)
                        ? AccentRed
                        : ((entry.FindingCount > 0 || hasMismatch || warnBudget) ? AccentAmber : (entry.IsMonitor ? AccentPurple : AccentBlue));

                    Color syncColor = entry.SyncMethod == Networking.SyncType.Manual
                        ? AccentBlue
                        : (entry.SyncMethod == Networking.SyncType.Continuous ? AccentAmber : AccentSlate);

                    string budgetLabel = entry.Budget != null
                        ? (overBudget
                            ? $"~{entry.Budget.EstimatedBytes}B {SyncSentryLoc.Get("scene.budgetOver")}"
                            : (warnBudget ? $"~{entry.Budget.EstimatedBytes}B {SyncSentryLoc.Get("scene.budgetWarn")}" : $"~{entry.Budget.EstimatedBytes}B"))
                        : "~0B";
                    Color budgetColor = overBudget ? AccentRed : (warnBudget ? AccentAmber : AccentSlate);

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(8f);
                        BeginAccentCard(stripe);

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            DrawPill(entry.SyncMethod.ToString(), syncColor, Color.white);
                            GUILayout.Space(4f);

                            if (!entry.HasProgramSource)
                            {
                                DrawPill(SyncSentryLoc.Get("scene.noProgramBadge"), AccentRed, Color.white);
                                GUILayout.Space(4f);
                            }
                            else if (entry.IsMonitor)
                            {
                                DrawPill(SyncSentryLoc.Get("scene.monitorBadge"), AccentPurple, Color.white);
                                GUILayout.Space(4f);
                            }

                            if (hasMismatch)
                            {
                                DrawPill("SS007", AccentAmber, Color.white);
                                GUILayout.Space(4f);
                            }

                            if (GUILayout.Button(entry.Target != null ? entry.Target.name : SyncSentryLoc.Get("scene.deleted"), _linkStyle, GUILayout.ExpandWidth(compactRow)))
                            {
                                if (entry.Target != null)
                                {
                                    Selection.activeGameObject = entry.Target;
                                    EditorGUIUtility.PingObject(entry.Target);
                                }
                            }

                            if (!compactRow)
                            {
                                GUILayout.Space(8f);
                                GUILayout.Label(SyncSentryLoc.Format("scene.script", entry.ScriptName), _wrapStyle, GUILayout.Width(160f));
                                DrawPill(SyncSentryLoc.Format("scene.syncedVars", entry.SyncedFieldCount), AccentSlate, Color.white);
                                GUILayout.Space(4f);
                                DrawPill(budgetLabel, budgetColor, Color.white);
                            }

                            GUILayout.FlexibleSpace();

                            if (hasMismatch && entry.Behaviour != null)
                            {
                                string fixModeText = SyncSentryLoc.Get("scene.fixModeBtn");
                                if (GUILayout.Button(fixModeText, GUILayout.Width(MeasureButtonWidth(fixModeText, 12f)), GUILayout.Height(21f)))
                                {
                                    Undo.RecordObject(entry.Behaviour, "SyncSentry Fix SyncMethod");
                                    entry.Behaviour.SyncMethod = entry.ExpectedSyncMethod.Value;
                                    EditorUtility.SetDirty(entry.Behaviour);
                                    ScanActiveScene();
                                }
                            }

                            if (entry.FindingCount > 0)
                            {
                                string alertText = SyncSentryLoc.Format("scene.alertsBtn", entry.FindingCount);
                                if (GUILayout.Button(alertText, GUILayout.Width(MeasureButtonWidth(alertText, 12f)), GUILayout.Height(21f)))
                                {
                                    _searchText = entry.ScriptName;
                                    _selectedTab = 0;
                                }
                            }
                            else if (!hasMismatch && !overBudget && entry.HasProgramSource)
                            {
                                DrawPill(SyncSentryLoc.Get("scene.ok"), AccentGreen, Color.white);
                            }
                        }

                        if (compactRow)
                        {
                            GUILayout.Space(3f);
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                GUILayout.Label(SyncSentryLoc.Format("scene.script", entry.ScriptName), _wrapMiniStyle);
                                GUILayout.FlexibleSpace();
                                DrawPill(SyncSentryLoc.Format("scene.syncedVars", entry.SyncedFieldCount), AccentSlate, Color.white);
                                GUILayout.Space(4f);
                                DrawPill(budgetLabel, budgetColor, Color.white);
                            }
                        }

                        if (hasMismatch)
                        {
                            GUILayout.Space(2f);
                            GUILayout.Label(
                                SyncSentryLoc.Format("scene.mismatchNote", entry.ExpectedSyncMethod.Value, entry.SyncMethod),
                                _wrapMiniStyle);
                        }

                        EndAccentCard();
                        GUILayout.Space(8f);
                    }
                    GUILayout.Space(3f);
                }
            }
            EndVerticalOnlyScroll();
        }

        private void DrawSceneHeaderActions(bool expand)
        {
            string rescanText = SyncSentryLoc.Get("scene.rescan");
            if (GUILayout.Button(rescanText, expand ? GUILayout.ExpandWidth(true) : GUILayout.Width(MeasureButtonWidth(rescanText, 16f)), GUILayout.Height(22f)))
            {
                ScanActiveScene();
            }

            string actionText = SyncSentryLoc.Get(_sceneHasMonitor && _sceneMonitorInstance != null ? "scene.selectMonitor" : "scene.addMonitor");
            if (GUILayout.Button(actionText, expand ? GUILayout.ExpandWidth(true) : GUILayout.Width(MeasureButtonWidth(actionText, 16f)), GUILayout.Height(22f)))
            {
                TriggerSceneMonitorAction();
            }
        }

        private void TriggerSceneMonitorAction()
        {
            if (_sceneHasMonitor && _sceneMonitorInstance != null)
            {
                Selection.activeGameObject = _sceneMonitorInstance.gameObject;
                EditorGUIUtility.PingObject(_sceneMonitorInstance.gameObject);
            }
            else
            {
                SyncSentryPrefabBuilder.InstantiateMonitorInScene();
                ScanActiveScene();
            }
        }

        private void DrawToolkitTab(float innerWidth)
        {
            bool singleColumn = innerWidth < 600f;
            float cardInnerW = singleColumn ? (innerWidth - 36f) : ((innerWidth - 6f) * 0.5f - 28f);

            _scrollToolkit = BeginVerticalOnlyScroll(_scrollToolkit);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Label(SyncSentryLoc.Get("toolkit.header"), _cardTitleStyle);
                    GUILayout.Space(4f);

                    if (singleColumn)
                    {
                        DrawTemplateCard("SyncSentryMonitor", SyncSentryLoc.Get("toolkit.monitorDesc"), SyncSentryPrefabBuilder.MonitorPrefabPath, AccentPurple, SyncSentryPrefabBuilder.InstantiateMonitorInScene, cardInnerW);
                        GUILayout.Space(5f);
                        DrawTemplateCard("SyncedButton", SyncSentryLoc.Get("toolkit.buttonDesc"), SyncSentryPrefabBuilder.ButtonPrefabPath, AccentBlue, SyncSentryPrefabBuilder.InstantiateButtonInScene, cardInnerW);
                        GUILayout.Space(5f);
                        DrawTemplateCard("SyncedDoor", SyncSentryLoc.Get("toolkit.doorDesc"), SyncSentryPrefabBuilder.DoorPrefabPath, AccentBlue, SyncSentryPrefabBuilder.InstantiateDoorInScene, cardInnerW);
                        GUILayout.Space(5f);
                        DrawTemplateCard("SyncedScoreboard", SyncSentryLoc.Get("toolkit.scoreboardDesc"), SyncSentryPrefabBuilder.ScoreboardPrefabPath, AccentBlue, SyncSentryPrefabBuilder.InstantiateScoreboardInScene, cardInnerW);
                        GUILayout.Space(5f);
                        DrawTemplateCard("SyncedTurnSystem", SyncSentryLoc.Get("toolkit.turnDesc"), SyncSentryPrefabBuilder.TurnSystemPrefabPath, AccentGreen, SyncSentryPrefabBuilder.InstantiateTurnSystemInScene, cardInnerW);
                        GUILayout.Space(5f);
                        DrawExampleWorldCard(cardInnerW);
                    }
                    else
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            DrawTemplateCard("SyncSentryMonitor", SyncSentryLoc.Get("toolkit.monitorDesc"), SyncSentryPrefabBuilder.MonitorPrefabPath, AccentPurple, SyncSentryPrefabBuilder.InstantiateMonitorInScene, cardInnerW);
                            GUILayout.Space(6f);
                            DrawTemplateCard("SyncedButton", SyncSentryLoc.Get("toolkit.buttonDesc"), SyncSentryPrefabBuilder.ButtonPrefabPath, AccentBlue, SyncSentryPrefabBuilder.InstantiateButtonInScene, cardInnerW);
                        }

                        GUILayout.Space(6f);

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            DrawTemplateCard("SyncedDoor", SyncSentryLoc.Get("toolkit.doorDesc"), SyncSentryPrefabBuilder.DoorPrefabPath, AccentBlue, SyncSentryPrefabBuilder.InstantiateDoorInScene, cardInnerW);
                            GUILayout.Space(6f);
                            DrawTemplateCard("SyncedScoreboard", SyncSentryLoc.Get("toolkit.scoreboardDesc"), SyncSentryPrefabBuilder.ScoreboardPrefabPath, AccentBlue, SyncSentryPrefabBuilder.InstantiateScoreboardInScene, cardInnerW);
                        }

                        GUILayout.Space(6f);

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            DrawTemplateCard("SyncedTurnSystem", SyncSentryLoc.Get("toolkit.turnDesc"), SyncSentryPrefabBuilder.TurnSystemPrefabPath, AccentGreen, SyncSentryPrefabBuilder.InstantiateTurnSystemInScene, cardInnerW);
                            GUILayout.Space(6f);
                            DrawExampleWorldCard(cardInnerW);
                        }
                    }

                    GUILayout.Space(10f);
                    DrawMultiplayerChecklistCard();
                }
                GUILayout.Space(8f);
            }

            EndVerticalOnlyScroll();
        }

        private void DrawTemplateCard(string title, string description, string prefabPath, Color accent, Action instantiateAction, float cardInnerW)
        {
            BeginAccentCard(accent);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(title, _cardTitleStyle);
                GUILayout.FlexibleSpace();
                DrawPill("Manual", accent, Color.white);
            }
            GUILayout.Label(description, _wrapMiniStyle);
            GUILayout.Space(4f);
            DrawTwoAdaptiveButtons(
                SyncSentryLoc.Get("toolkit.instantiate"),
                () =>
                {
                    instantiateAction?.Invoke();
                    ScanActiveScene();
                },
                SyncSentryLoc.Get("toolkit.viewPrefab"),
                () =>
                {
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                    if (prefab != null)
                    {
                        Selection.activeObject = prefab;
                        EditorGUIUtility.PingObject(prefab);
                    }
                },
                cardInnerW);
            EndAccentCard();
        }

        private void DrawExampleWorldCard(float cardInnerW)
        {
            BeginAccentCard(AccentAmber);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(SyncSentryLoc.Get("toolkit.demoTitle"), _cardTitleStyle);
                GUILayout.FlexibleSpace();
                DrawPill(SyncSentryLoc.Get("toolkit.demoBadge"), AccentAmber, Color.white);
            }
            GUILayout.Label(SyncSentryLoc.Get("toolkit.demoDesc"), _wrapMiniStyle);
            GUILayout.Space(4f);
            DrawTwoAdaptiveButtons(
                SyncSentryLoc.Get("toolkit.openGuide"),
                OpenTestingGuide,
                SyncSentryLoc.Get("toolkit.rebuildSample"),
                () =>
                {
                    string scenePath = SyncSentryPrefabBuilder.BuildExampleWorldScene();
                    ShowNotification(new GUIContent(SyncSentryLoc.Format("toolkit.generatedNotif", Path.GetFileName(scenePath))));
                },
                cardInnerW);
            EndAccentCard();
        }

        private void DrawMultiplayerChecklistCard()
        {
            const int checkCount = 5;
            string keyPrefix = $"SyncSentry_Checklist_{Directory.GetCurrentDirectory().GetHashCode()}_";
            int completed = 0;
            for (int i = 0; i < checkCount; i++)
            {
                if (EditorPrefs.GetBool(keyPrefix + i, false)) completed++;
            }

            float ratio = (float)completed / checkCount;
            Color barColor = completed == checkCount ? AccentGreen : AccentBlue;

            BeginAccentCard(barColor);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(SyncSentryLoc.Get("toolkit.checklistTitle"), _cardTitleStyle);
                GUILayout.FlexibleSpace();
                DrawPill($"{completed}/{checkCount}", barColor, Color.white);
            }

            GUILayout.Space(4f);
            Rect progressBg = GUILayoutUtility.GetRect(10f, 8f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(progressBg, ProgressBg);
                if (ratio > 0f)
                {
                    EditorGUI.DrawRect(new Rect(progressBg.x, progressBg.y, progressBg.width * ratio, progressBg.height), barColor);
                }
            }
            GUILayout.Space(6f);

            for (int i = 0; i < checkCount; i++)
            {
                bool current = EditorPrefs.GetBool(keyPrefix + i, false);
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool next = EditorGUILayout.Toggle(current, GUILayout.Width(16f));
                    if (next != current)
                    {
                        EditorPrefs.SetBool(keyPrefix + i, next);
                    }
                    GUILayout.Label(SyncSentryLoc.Get($"check.{i}"), _wrapStyle);
                }
                GUILayout.Space(2f);
            }

            GUILayout.Space(4f);
            string resetText = SyncSentryLoc.Get("toolkit.resetChecklist");
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(resetText, GUILayout.Width(MeasureButtonWidth(resetText, 18f)), GUILayout.Height(21f)))
                {
                    for (int i = 0; i < checkCount; i++)
                    {
                        EditorPrefs.DeleteKey(keyPrefix + i);
                    }
                }
            }
            EndAccentCard();
        }

        private void DrawBackupsTab(float innerWidth)
        {
            string projectRoot = Directory.GetCurrentDirectory();
            bool compact = innerWidth < 620f;
            _scrollBackups = BeginVerticalOnlyScroll(_scrollBackups);

            if (_backups.Count == 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    BeginAccentCard(AccentSlate);
                    GUILayout.Label(SyncSentryLoc.Get("backups.emptyTitle"), _cardTitleStyle);
                    GUILayout.Label(SyncSentryLoc.Get("backups.emptyBody"), _wrapMiniStyle);
                    EndAccentCard();
                    GUILayout.Space(8f);
                }
            }
            else
            {
                string undoText = SyncSentryLoc.Get("backups.undo");
                float undoW = MeasureButtonWidth(undoText, 16f);

                foreach (BackupEntry entry in _backups)
                {
                    string rel = ReportExporter.ToDisplayPath(entry.filePath, projectRoot);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(8f);
                        BeginAccentCard(GetRuleColor(entry.ruleId));

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            DrawPill(entry.ruleId, GetRuleColor(entry.ruleId), Color.white);
                            GUILayout.Space(8f);

                            if (!compact)
                            {
                                GUILayout.Label(rel, _cardTitleStyle);
                                GUILayout.Space(8f);
                                GUILayout.Label(entry.timestampUtc, _mutedLabelStyle);
                            }

                            GUILayout.FlexibleSpace();
                            if (GUILayout.Button(undoText, GUILayout.Width(undoW), GUILayout.Height(22f)))
                            {
                                if (FixTransactionManager.UndoBackup(entry.id))
                                {
                                    RefreshAnalysis();
                                    ShowNotification(new GUIContent(SyncSentryLoc.Get("backups.restored")));
                                }
                                else
                                {
                                    EditorUtility.DisplayDialog("SyncSentry", SyncSentryLoc.Get("backups.notFound"), SyncSentryLoc.Get("dialog.ok"));
                                }
                            }
                        }

                        if (compact)
                        {
                            GUILayout.Space(2f);
                            GUILayout.Label($"{rel}  ({entry.timestampUtc})", _wrapMiniStyle);
                        }

                        EndAccentCard();
                        GUILayout.Space(8f);
                    }
                    GUILayout.Space(3f);
                }
            }

            EndVerticalOnlyScroll();
        }

        private List<SyncFinding> GetFilteredFindings()
        {
            string query = (_searchText ?? string.Empty).Trim();
            return _findings.Where(f =>
            {
                if (f.RuleId == "SS001" && !_filterSS001) return false;
                if (f.RuleId == "SS002" && !_filterSS002) return false;
                if (f.RuleId == "SS003" && !_filterSS003) return false;
                if (f.RuleId == "SS004" && !_filterSS004) return false;
                if (f.RuleId == "SS005" && !_filterSS005) return false;
                if (f.RuleId == "SS006" && !_filterSS006) return false;

                if (_severityFilterIndex == 1 && f.Severity != FindingSeverity.Info) return false;
                if (_severityFilterIndex == 2 && f.Severity != FindingSeverity.Warning) return false;
                if (_severityFilterIndex == 3 && f.Severity != FindingSeverity.Error) return false;

                if (!string.IsNullOrEmpty(query))
                {
                    bool hit = (f.FilePath ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                               (f.ClassName ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                               (f.MemberName ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                               (f.Reason ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) return false;
                }
                return true;
            }).ToList();
        }

        private void PreviewSingleFix(SyncFinding f)
        {
            FixPreview preview = _analyzer.BuildFix(_docs, f);
            DiffConfirmDialog.ShowDiff(
                SyncSentryLoc.Format("dialog.previewTitle", f.RuleId),
                $"{f.ClassName}.{f.MemberName}: {f.SuggestedFix}",
                new[] { preview },
                allowConfirm: false,
                onConfirm: null);
        }

        private void ApplySingleFixWithConfirm(SyncFinding f)
        {
            FixPreview preview = _analyzer.BuildFix(_docs, f);
            if (!preview.HasChanges)
            {
                EditorUtility.DisplayDialog("SyncSentry", SyncSentryLoc.Get("dialog.ambiguous"), SyncSentryLoc.Get("dialog.ok"));
                return;
            }

            string safetyNote = f.Safety == FixSafety.RequiresApproval
                ? SyncSentryLoc.Get("dialog.requiresApprovalNote")
                : string.Empty;

            DiffConfirmDialog.ShowDiff(
                SyncSentryLoc.Format("dialog.confirmTitle", f.RuleId),
                $"{safetyNote}{f.SuggestedFix}",
                new[] { preview },
                allowConfirm: true,
                onConfirm: () =>
                {
                    try
                    {
                        FixTransactionManager.ApplyFix(preview, f);
                        RefreshAnalysis();
                    }
                    catch (Exception ex)
                    {
                        EditorUtility.DisplayDialog("SyncSentry", ex.Message, SyncSentryLoc.Get("dialog.ok"));
                    }
                });
        }

        private void RunFixAllSafe()
        {
            List<SyncFinding> safeFindings = _findings.Where(f => f.Safety == FixSafety.Safe).ToList();
            List<FixPreview> batch = FixBatchBuilder.BuildSafeBatch(_docs, safeFindings, _analyzer);
            if (batch.Count == 0)
            {
                EditorUtility.DisplayDialog("SyncSentry", SyncSentryLoc.Get("dialog.noSafeFixes"), SyncSentryLoc.Get("dialog.ok"));
                return;
            }

            DiffConfirmDialog.ShowDiff(
                SyncSentryLoc.Get("dialog.batchTitle"),
                SyncSentryLoc.Format("dialog.batchSummary", safeFindings.Count, batch.Count),
                batch,
                allowConfirm: true,
                onConfirm: () =>
                {
                    try
                    {
                        FixTransactionManager.ApplyBatch(batch, safeFindings);
                        RefreshAnalysis();
                    }
                    catch (Exception ex)
                    {
                        EditorUtility.DisplayDialog("SyncSentry", ex.Message, SyncSentryLoc.Get("dialog.ok"));
                    }
                });
        }

        private void ExportReport(string extension)
        {
            string defaultName = $"syncsentry-report.{extension}";
            string path = EditorUtility.SaveFilePanel(SyncSentryLoc.Get("dialog.exportTitle"), Directory.GetCurrentDirectory(), defaultName, extension);
            if (string.IsNullOrEmpty(path)) return;

            string projectRoot = Directory.GetCurrentDirectory();
            string content = extension == "json"
                ? ReportExporter.BuildJson(_findings, _docs.Count, projectRoot)
                : ReportExporter.BuildMarkdown(_findings, _docs.Count, projectRoot);

            File.WriteAllText(path, content);
            ShowNotification(new GUIContent(SyncSentryLoc.Format("dialog.exported", Path.GetFileName(path))));
        }

        private static void OpenTestingGuide()
        {
            UnityEditor.PackageManager.PackageInfo pkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SyncSentryWindow).Assembly);
            string root = pkg != null ? pkg.resolvedPath : Directory.GetCurrentDirectory();
            string guidePath = Path.Combine(root, "Docs", "TestingGuide.md");
            if (File.Exists(guidePath))
            {
                InternalEditorUtility.OpenFileAtLineExternal(guidePath, 1);
            }
            else
            {
                EditorUtility.DisplayDialog("SyncSentry", SyncSentryLoc.Get("dialog.noGuide"), SyncSentryLoc.Get("dialog.ok"));
            }
        }

        private static void DrawTwoAdaptiveButtons(string labelA, Action onA, string labelB, Action onB, float availableWidth)
        {
            float wA = MeasureButtonWidth(labelA, 14f);
            float wB = MeasureButtonWidth(labelB, 14f);
            bool stack = wA + wB + 10f > availableWidth;

            if (stack)
            {
                if (GUILayout.Button(labelA, GUILayout.ExpandWidth(true), GUILayout.Height(22f))) onA?.Invoke();
                GUILayout.Space(3f);
                if (GUILayout.Button(labelB, GUILayout.ExpandWidth(true), GUILayout.Height(22f))) onB?.Invoke();
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(labelA, GUILayout.ExpandWidth(true), GUILayout.Height(22f))) onA?.Invoke();
                    if (GUILayout.Button(labelB, GUILayout.ExpandWidth(true), GUILayout.Height(22f))) onB?.Invoke();
                }
            }
        }

        private static float MeasureButtonWidth(string text, float extraPadding = 16f)
        {
            return GUI.skin.button.CalcSize(new GUIContent(text ?? string.Empty)).x + extraPadding;
        }

        private static float MeasureLabelWidth(string text, GUIStyle style, float extraPadding = 6f)
        {
            return style.CalcSize(new GUIContent(text ?? string.Empty)).x + extraPadding;
        }

        private Vector2 BeginVerticalOnlyScroll(Vector2 scroll)
        {
            Vector2 next = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            EditorGUILayout.BeginVertical(GUILayout.Width(Mathf.Max(220f, position.width - 22f)));
            return next;
        }

        private static void EndVerticalOnlyScroll()
        {
            EditorGUILayout.EndVertical();
            GUILayout.EndScrollView();
        }

        private void BeginAccentCard(Color stripeColor)
        {
            Rect rect = EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, CardBg);
                DrawRectBorder(rect, CardBorder);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 4f, rect.height), stripeColor);
            }

            GUILayout.Space(6f);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(11f);
            EditorGUILayout.BeginVertical();
        }

        private static void EndAccentCard()
        {
            EditorGUILayout.EndVertical();
            GUILayout.Space(8f);
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6f);
            EditorGUILayout.EndVertical();
        }

        private void DrawPill(string text, Color bg, Color fg)
        {
            GUIContent content = new GUIContent(text);
            Vector2 size = _pillTextStyle.CalcSize(content);
            Rect rect = GUILayoutUtility.GetRect(size.x + 12f, 18f, GUILayout.ExpandWidth(false));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, bg);
                Color prev = GUI.contentColor;
                GUI.contentColor = fg;
                GUI.Label(rect, content, _pillTextStyle);
                GUI.contentColor = prev;
            }
        }

        private static void DrawRectBorder(Rect rect, Color color)
        {
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1f, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), color);
        }

        private void EnsureStyles()
        {
            if (_titleStyle != null) return;

            Color primaryText = EditorGUIUtility.isProSkin ? new Color(0.93f, 0.95f, 0.98f) : new Color(0.12f, 0.14f, 0.18f);
            Color mutedText = EditorGUIUtility.isProSkin ? new Color(0.68f, 0.72f, 0.78f) : new Color(0.38f, 0.42f, 0.48f);

            _titleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 15,
                normal = { textColor = primaryText }
            };

            _subtitleStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                fontSize = 11,
                wordWrap = true,
                normal = { textColor = mutedText }
            };

            _kpiTitleStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                fontSize = 11,
                normal = { textColor = mutedText }
            };

            _kpiNumberStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 20,
                normal = { textColor = primaryText }
            };

            _kpiSubStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                fontSize = 10,
                wordWrap = true,
                normal = { textColor = mutedText }
            };

            _pillTextStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                fontSize = 10,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };

            _mutedLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = mutedText }
            };

            _cardTitleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = primaryText }
            };

            _wrapStyle = new GUIStyle(EditorStyles.label)
            {
                wordWrap = true,
                normal = { textColor = primaryText }
            };

            _wrapMiniStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                wordWrap = true,
                fontSize = 11,
                normal = { textColor = mutedText }
            };

            _linkStyle = new GUIStyle(EditorStyles.linkLabel)
            {
                wordWrap = true
            };
        }

        private static Color HeaderBg => EditorGUIUtility.isProSkin ? new Color(0.16f, 0.18f, 0.22f) : new Color(0.86f, 0.88f, 0.91f);
        private static Color CardBg => EditorGUIUtility.isProSkin ? new Color(0.20f, 0.22f, 0.26f) : new Color(0.94f, 0.95f, 0.97f);
        private static Color CardBorder => EditorGUIUtility.isProSkin ? new Color(0.11f, 0.12f, 0.15f) : new Color(0.75f, 0.78f, 0.82f);
        private static Color ProgressBg => EditorGUIUtility.isProSkin ? new Color(0.13f, 0.14f, 0.17f) : new Color(0.82f, 0.84f, 0.88f);

        private static readonly Color AccentGreen = new Color(0.18f, 0.72f, 0.42f);
        private static readonly Color AccentAmber = new Color(0.86f, 0.56f, 0.12f);
        private static readonly Color AccentRed = new Color(0.84f, 0.28f, 0.28f);
        private static readonly Color AccentBlue = new Color(0.22f, 0.54f, 0.86f);
        private static readonly Color AccentPurple = new Color(0.56f, 0.36f, 0.82f);
        private static readonly Color AccentSlate = new Color(0.42f, 0.47f, 0.54f);

        private static Color GetSeverityColor(FindingSeverity severity)
        {
            switch (severity)
            {
                case FindingSeverity.Error: return AccentRed;
                case FindingSeverity.Warning: return AccentAmber;
                default: return AccentBlue;
            }
        }

        private static Color GetRuleColor(string ruleId)
        {
            switch (ruleId)
            {
                case "SS001": return AccentRed;
                case "SS002": return AccentAmber;
                case "SS003": return AccentPurple;
                case "SS004": return AccentBlue;
                case "SS005": return new Color(0.90f, 0.38f, 0.20f);
                case "SS006": return AccentRed;
                default: return AccentSlate;
            }
        }
    }
}

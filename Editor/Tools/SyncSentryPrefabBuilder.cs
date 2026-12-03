using System.IO;
using SyncSentry.Runtime;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

namespace SyncSentry.Editor.Tools
{
    public static class SyncSentryPrefabBuilder
    {
        public const string MonitorPrefabPath = "Packages/dev.maudevvr.syncsentry/Runtime/Monitor/SyncSentryMonitor.prefab";
        public const string ButtonPrefabPath = "Packages/dev.maudevvr.syncsentry/Runtime/Templates/SyncedButton.prefab";
        public const string DoorPrefabPath = "Packages/dev.maudevvr.syncsentry/Runtime/Templates/SyncedDoor.prefab";
        public const string ScoreboardPrefabPath = "Packages/dev.maudevvr.syncsentry/Runtime/Templates/SyncedScoreboard.prefab";
        public const string TurnSystemPrefabPath = "Packages/dev.maudevvr.syncsentry/Runtime/Templates/SyncedTurnSystem.prefab";

        [MenuItem("GameObject/SyncSentry/Create Monitor", false, 10)]
        public static void InstantiateMonitorInScene() => InstantiateOrBuild(MonitorPrefabPath, BuildMonitorPrefab, "Create SyncSentry Monitor");

        [MenuItem("GameObject/SyncSentry/Create Synced Button", false, 11)]
        public static void InstantiateButtonInScene() => InstantiateOrBuild(ButtonPrefabPath, BuildButtonPrefab, "Create Synced Button");

        [MenuItem("GameObject/SyncSentry/Create Synced Door", false, 12)]
        public static void InstantiateDoorInScene() => InstantiateOrBuild(DoorPrefabPath, BuildDoorPrefab, "Create Synced Door");

        [MenuItem("GameObject/SyncSentry/Create Synced Scoreboard", false, 13)]
        public static void InstantiateScoreboardInScene() => InstantiateOrBuild(ScoreboardPrefabPath, BuildScoreboardPrefab, "Create Synced Scoreboard");

        [MenuItem("GameObject/SyncSentry/Create Synced Turn System", false, 14)]
        public static void InstantiateTurnSystemInScene() => InstantiateOrBuild(TurnSystemPrefabPath, BuildTurnSystemPrefab, "Create Synced Turn System");

        [MenuItem("GameObject/SyncSentry/Rebuild Example World Sample", false, 50)]
        public static void RebuildExampleWorldMenu()
        {
            string outputPath = BuildExampleWorldScene();
            Debug.Log($"[SyncSentry] ExampleWorld.unity generated at: {outputPath}");
        }

        public static string BuildExampleWorldScene()
        {
            EnsurePrefabWithProgram(MonitorPrefabPath, typeof(SyncSentryMonitor), BuildMonitorPrefab);
            EnsurePrefabWithProgram(ButtonPrefabPath, typeof(SyncedButton), BuildButtonPrefab);
            EnsurePrefabWithProgram(DoorPrefabPath, typeof(SyncedDoor), BuildDoorPrefab);
            EnsurePrefabWithProgram(ScoreboardPrefabPath, typeof(SyncedScoreboard), BuildScoreboardPrefab);
            EnsurePrefabWithProgram(TurnSystemPrefabPath, typeof(SyncedTurnSystem), BuildTurnSystemPrefab);

            GameObject monitorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MonitorPrefabPath);
            GameObject buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPrefabPath);
            GameObject doorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DoorPrefabPath);
            GameObject scoreboardPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScoreboardPrefabPath);
            GameObject turnPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TurnSystemPrefabPath);

            Scene previousActive = SceneManager.GetActiveScene();
            bool useAdditive = previousActive.IsValid() && !string.IsNullOrEmpty(previousActive.path);
            Scene scene = EditorSceneManager.NewScene(
                NewSceneSetup.DefaultGameObjects,
                useAdditive ? NewSceneMode.Additive : NewSceneMode.Single);
            const string tempAssetPath = "Assets/_SyncSentryTempExampleWorld.unity";
            string tempFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", tempAssetPath));
            string sampleFolder = Path.Combine(ResolvePackageRoot(), "Samples~", "ExampleWorld");
            Directory.CreateDirectory(sampleFolder);
            string outputScenePath = Path.Combine(sampleFolder, "ExampleWorld.unity");

            try
            {
                GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
                floor.name = "Floor";
                floor.transform.position = Vector3.zero;
                floor.transform.localScale = new Vector3(2f, 1f, 2f);
                SceneManager.MoveGameObjectToScene(floor, scene);

                const string vrcWorldPrefabPath = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab";
                GameObject vrcWorldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(vrcWorldPrefabPath);
                if (vrcWorldPrefab != null)
                {
                    GameObject vrcWorld = (GameObject)PrefabUtility.InstantiatePrefab(vrcWorldPrefab, scene);
                    vrcWorld.transform.position = new Vector3(0f, 0.1f, -3.5f);
                }
                else
                {
                    var spawn = new GameObject("SpawnPoint");
                    spawn.transform.position = new Vector3(0f, 0.1f, -3.5f);
                    SceneManager.MoveGameObjectToScene(spawn, scene);
                }

                GameObject monitorGo = (GameObject)PrefabUtility.InstantiatePrefab(monitorPrefab, scene);
                monitorGo.transform.position = new Vector3(0f, 1.4f, 2.5f);

                GameObject buttonGo = (GameObject)PrefabUtility.InstantiatePrefab(buttonPrefab, scene);
                buttonGo.transform.position = new Vector3(-2.2f, 1.1f, 1.5f);

                GameObject doorGo = (GameObject)PrefabUtility.InstantiatePrefab(doorPrefab, scene);
                doorGo.transform.position = new Vector3(-0.8f, 0f, 1.8f);

                GameObject scoreboardGo = (GameObject)PrefabUtility.InstantiatePrefab(scoreboardPrefab, scene);
                scoreboardGo.transform.position = new Vector3(1.2f, 1.4f, 1.8f);

                GameObject turnGo = (GameObject)PrefabUtility.InstantiatePrefab(turnPrefab, scene);
                turnGo.transform.position = new Vector3(2.8f, 1.4f, 1.5f);

                SyncSentryMonitor monitor = monitorGo.GetComponent<SyncSentryMonitor>();
                SyncedButton button = buttonGo.GetComponent<SyncedButton>();
                SyncedDoor door = doorGo.GetComponent<SyncedDoor>();
                SyncedScoreboard scoreboard = scoreboardGo.GetComponent<SyncedScoreboard>();
                SyncedTurnSystem turnSystem = turnGo.GetComponent<SyncedTurnSystem>();

                monitor.monitoredTarget = buttonGo;
                button.monitor = monitor;
                door.monitor = monitor;
                scoreboard.monitor = monitor;
                turnSystem.monitor = monitor;

                SyncProxyToUdon(monitor);
                SyncProxyToUdon(button);
                SyncProxyToUdon(door);
                SyncProxyToUdon(scoreboard);
                SyncProxyToUdon(turnSystem);

                bool saved = EditorSceneManager.SaveScene(scene, tempAssetPath);
                if (!saved || !File.Exists(tempFullPath))
                {
                    throw new System.InvalidOperationException($"Failed to save temporary ExampleWorld scene at {tempAssetPath}");
                }
                File.Copy(tempFullPath, outputScenePath, overwrite: true);
                return outputScenePath;
            }
            finally
            {
                if (useAdditive)
                {
                    if (previousActive.IsValid() && previousActive != scene)
                    {
                        SceneManager.SetActiveScene(previousActive);
                    }
                    if (scene.IsValid())
                    {
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }

                if (File.Exists(tempFullPath))
                {
                    AssetDatabase.DeleteAsset(tempAssetPath);
                }
            }
        }

        private static void SyncProxyToUdon(UdonSharpBehaviour proxy)
        {
            if (proxy == null) return;
            PrefabUtility.RecordPrefabInstancePropertyModifications(proxy);
            UdonSharpEditorUtility.CopyProxyToUdon(proxy);
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            if (backing != null)
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(backing);
            }
        }

        public static void BuildAllPrefabs()
        {
            BuildMonitorPrefab();
            BuildButtonPrefab();
            BuildDoorPrefab();
            BuildScoreboardPrefab();
            BuildTurnSystemPrefab();
        }

        public static GameObject BuildMonitorPrefab()
        {
            UdonSharpProgramAsset programAsset = EnsureCompiledProgramAsset(typeof(SyncSentryMonitor));
            GameObject root = new GameObject("SyncSentryMonitor");
            try
            {
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.size = new Vector3(1.28f, 0.96f, 0.05f);

                Canvas canvas = CreateWorldCanvas(root.transform, new Vector2(640f, 480f), 0.002f, out Image bg);
                bg.color = new Color(0.08f, 0.1f, 0.14f, 0.92f);

                GameObject indicatorGo = CreateUiChild("CongestionIndicator", canvas.transform);
                Image indicator = indicatorGo.AddComponent<Image>();
                indicator.color = new Color(0.25f, 0.85f, 0.4f, 1f);
                RectTransform indRect = indicatorGo.GetComponent<RectTransform>();
                indRect.anchorMin = new Vector2(1f, 1f);
                indRect.anchorMax = new Vector2(1f, 1f);
                indRect.pivot = new Vector2(1f, 1f);
                indRect.anchoredPosition = new Vector2(-18f, -18f);
                indRect.sizeDelta = new Vector2(22f, 22f);

                Text statusText = CreatePanelText(canvas.transform, 20, "SyncSentry Monitor\nEsperando datos...");

                SyncSentryMonitor proxy = root.AddComponent<SyncSentryMonitor>();
                proxy.statusText = statusText;
                proxy.congestionIndicator = indicator;
                proxy.InteractionText = "SyncSentry: Tomar dueno y sincronizar";

                SetupUdonBacking(root, proxy, programAsset, Networking.SyncType.Manual);
                return SavePrefab(root, MonitorPrefabPath, "Runtime", "Monitor");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static GameObject BuildButtonPrefab()
        {
            UdonSharpProgramAsset programAsset = EnsureCompiledProgramAsset(typeof(SyncedButton));
            GameObject root = new GameObject("SyncedButton");
            try
            {
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.size = new Vector3(0.45f, 0.45f, 0.25f);

                GameObject onCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                onCube.name = "OnVisual";
                onCube.transform.SetParent(root.transform, false);
                onCube.transform.localScale = new Vector3(0.35f, 0.35f, 0.15f);
                Object.DestroyImmediate(onCube.GetComponent<Collider>());
                onCube.SetActive(false);

                GameObject offCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                offCube.name = "OffVisual";
                offCube.transform.SetParent(root.transform, false);
                offCube.transform.localScale = new Vector3(0.35f, 0.35f, 0.08f);
                Object.DestroyImmediate(offCube.GetComponent<Collider>());
                offCube.SetActive(true);

                Canvas canvas = CreateWorldCanvas(root.transform, new Vector2(300f, 120f), 0.002f, out Image bg);
                canvas.transform.localPosition = new Vector3(0f, 0.42f, 0f);
                bg.color = new Color(0.1f, 0.12f, 0.16f, 0.85f);
                Text statusText = CreatePanelText(canvas.transform, 28, "OFF (0)");
                statusText.alignment = TextAnchor.MiddleCenter;

                SyncedButton proxy = root.AddComponent<SyncedButton>();
                proxy.onVisual = onCube;
                proxy.offVisual = offCube;
                proxy.statusText = statusText;
                proxy.InteractionText = "Presionar boton";

                SetupUdonBacking(root, proxy, programAsset, Networking.SyncType.Manual);
                return SavePrefab(root, ButtonPrefabPath, "Runtime", "Templates");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static GameObject BuildDoorPrefab()
        {
            UdonSharpProgramAsset programAsset = EnsureCompiledProgramAsset(typeof(SyncedDoor));
            GameObject root = new GameObject("SyncedDoor");
            try
            {
                GameObject pivot = new GameObject("DoorPivot");
                pivot.transform.SetParent(root.transform, false);
                pivot.transform.localPosition = new Vector3(-0.55f, 0f, 0f);

                GameObject leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
                leaf.name = "DoorPanel";
                leaf.transform.SetParent(pivot.transform, false);
                leaf.transform.localPosition = new Vector3(0.55f, 1.1f, 0f);
                leaf.transform.localScale = new Vector3(1.1f, 2.2f, 0.1f);
                BoxCollider leafCollider = leaf.GetComponent<BoxCollider>();

                BoxCollider interactCollider = root.AddComponent<BoxCollider>();
                interactCollider.center = new Vector3(0f, 1.1f, 0f);
                interactCollider.size = new Vector3(1.1f, 2.2f, 0.14f);
                interactCollider.isTrigger = true;

                SyncedDoor proxy = root.AddComponent<SyncedDoor>();
                proxy.doorPivot = pivot.transform;
                proxy.blockingCollider = leafCollider;
                proxy.InteractionText = "Abrir / Cerrar puerta";

                SetupUdonBacking(root, proxy, programAsset, Networking.SyncType.Manual);
                return SavePrefab(root, DoorPrefabPath, "Runtime", "Templates");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static GameObject BuildScoreboardPrefab()
        {
            UdonSharpProgramAsset programAsset = EnsureCompiledProgramAsset(typeof(SyncedScoreboard));
            GameObject root = new GameObject("SyncedScoreboard");
            try
            {
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.size = new Vector3(1.2f, 0.6f, 0.05f);

                Canvas canvas = CreateWorldCanvas(root.transform, new Vector2(600f, 300f), 0.002f, out Image bg);
                bg.color = new Color(0.08f, 0.11f, 0.16f, 0.92f);
                Text scoreText = CreatePanelText(canvas.transform, 28, "Marcador\nEquipo A: 0  |  Equipo B: 0\nUltimo punto: -");
                scoreText.alignment = TextAnchor.MiddleCenter;

                SyncedScoreboard proxy = root.AddComponent<SyncedScoreboard>();
                proxy.scoreText = scoreText;
                proxy.InteractionText = "Sumar punto Equipo A";

                SetupUdonBacking(root, proxy, programAsset, Networking.SyncType.Manual);
                return SavePrefab(root, ScoreboardPrefabPath, "Runtime", "Templates");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static GameObject BuildTurnSystemPrefab()
        {
            UdonSharpProgramAsset programAsset = EnsureCompiledProgramAsset(typeof(SyncedTurnSystem));
            GameObject root = new GameObject("SyncedTurnSystem");
            try
            {
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.size = new Vector3(1.1f, 0.5f, 0.05f);

                Canvas canvas = CreateWorldCanvas(root.transform, new Vector2(550f, 250f), 0.002f, out Image bg);
                bg.color = new Color(0.11f, 0.09f, 0.16f, 0.92f);
                Text turnText = CreatePanelText(canvas.transform, 28, "Turno #0\nJugador actual: Nadie (#-1)");
                turnText.alignment = TextAnchor.MiddleCenter;

                SyncedTurnSystem proxy = root.AddComponent<SyncedTurnSystem>();
                proxy.turnText = turnText;
                proxy.InteractionText = "Siguiente turno";

                SetupUdonBacking(root, proxy, programAsset, Networking.SyncType.Manual);
                return SavePrefab(root, TurnSystemPrefabPath, "Runtime", "Templates");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        public static UdonSharpProgramAsset EnsureCompiledProgramAsset(System.Type behaviourType)
        {
            UdonSharpProgramAsset programAsset = UdonSharpEditorUtility.GetUdonSharpProgramAsset(behaviourType);
            if (programAsset == null)
            {
                MonoScript script = FindMonoScript(behaviourType);
                if (script != null)
                {
                    string scriptPath = AssetDatabase.GetAssetPath(script);
                    string assetPath = Path.ChangeExtension(scriptPath, ".asset");
                    programAsset = AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(assetPath);
                    if (programAsset == null)
                    {
                        programAsset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
                        programAsset.sourceCsScript = script;
                        programAsset.ScriptVersion = UdonSharpProgramVersion.CurrentVersion;
                        AssetDatabase.CreateAsset(programAsset, assetPath);
                    }
                    else if (programAsset.sourceCsScript == null)
                    {
                        programAsset.sourceCsScript = script;
                        EditorUtility.SetDirty(programAsset);
                    }

                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    UdonSharpEditorUtility.ResetAssemblyCaches();
                }
            }

            if (programAsset != null && programAsset.ScriptVersion < UdonSharpProgramVersion.CurrentVersion)
            {
                programAsset.ScriptVersion = UdonSharpProgramVersion.CurrentVersion;
                AssetDatabase.SaveAssets();
            }

            if (programAsset != null &&
                (programAsset.CompiledVersion < UdonSharpProgramVersion.CurrentVersion || programAsset.SerializedProgramAsset == null))
            {
                UdonSharpCompilerV1.CompileSync(new UdonSharpCompileOptions
                {
                    CurrentBuildTarget = EditorUserBuildSettings.activeBuildTarget
                });
                UdonSharpEditorUtility.ResetAssemblyCaches();
                AssetDatabase.SaveAssets();
                programAsset = UdonSharpEditorUtility.GetUdonSharpProgramAsset(behaviourType) ?? programAsset;
            }

            return programAsset;
        }

        private static GameObject EnsurePrefabWithProgram(string prefabPath, System.Type behaviourType, System.Func<GameObject> builder)
        {
            EnsureCompiledProgramAsset(behaviourType);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            UdonBehaviour udon = prefab != null ? prefab.GetComponent<UdonBehaviour>() : null;
            if (prefab == null || udon == null || udon.programSource == null)
            {
                prefab = builder();
            }
            return prefab;
        }

        private static MonoScript FindMonoScript(System.Type behaviourType)
        {
            foreach (MonoScript ms in MonoImporter.GetAllRuntimeMonoScripts())
            {
                if (ms != null && ms.GetClass() == behaviourType)
                {
                    return ms;
                }
            }
            return null;
        }

        public static void SetupUdonBacking(
            GameObject root,
            UdonSharpBehaviour proxy,
            UdonSharpProgramAsset programAsset,
            Networking.SyncType syncType)
        {
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            if (backing == null)
            {
                backing = root.AddComponent<UdonBehaviour>();
                if (programAsset != null)
                {
                    backing.programSource = programAsset;
                    var soBacking = new SerializedObject(backing);
                    SerializedProperty serProp = soBacking.FindProperty("serializedProgramAsset");
                    if (serProp != null)
                    {
                        serProp.objectReferenceValue = programAsset.SerializedProgramAsset;
                        soBacking.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                var soProxy = new SerializedObject(proxy);
                SerializedProperty backProp = soProxy.FindProperty("_udonSharpBackingUdonBehaviour");
                if (backProp != null)
                {
                    backProp.objectReferenceValue = backing;
                    soProxy.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            backing.SyncMethod = syncType;
            if (programAsset != null && programAsset.CompiledVersion >= UdonSharpProgramVersion.CurrentVersion)
            {
                UdonSharpEditorUtility.CopyProxyToUdon(proxy);
            }
        }

        private static void InstantiateOrBuild(string prefabPath, System.Func<GameObject> builder, string undoName)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) ?? builder();
            if (prefab != null)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                Undo.RegisterCreatedObjectUndo(instance, undoName);
                Selection.activeGameObject = instance;
            }
        }

        private static string ResolvePackageRoot()
        {
            UnityEditor.PackageManager.PackageInfo pkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SyncSentryPrefabBuilder).Assembly);
            return pkg != null ? pkg.resolvedPath : Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        }

        private static GameObject SavePrefab(GameObject root, string prefabPath, params string[] folderSegments)
        {
            string fullFolder = ResolvePackageRoot();
            foreach (string seg in folderSegments)
            {
                fullFolder = Path.Combine(fullFolder, seg);
            }
            Directory.CreateDirectory(fullFolder);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return saved;
        }

        private static Canvas CreateWorldCanvas(Transform parent, Vector2 size, float scale, out Image background)
        {
            GameObject canvasGo = CreateUiChild("Canvas", parent);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 10f;
            RectTransform rect = canvasGo.GetComponent<RectTransform>();
            rect.sizeDelta = size;
            rect.localScale = new Vector3(scale, scale, scale);

            GameObject bgGo = CreateUiChild("Background", canvasGo.transform);
            background = bgGo.AddComponent<Image>();
            StretchFull(bgGo.GetComponent<RectTransform>(), 0f);
            return canvas;
        }

        private static Text CreatePanelText(Transform canvasTransform, int fontSize, string initialText)
        {
            GameObject textGo = CreateUiChild("StatusText", canvasTransform);
            Text text = textGo.AddComponent<Text>();
            text.font = ResolveBuiltinFont();
            text.fontSize = fontSize;
            text.lineSpacing = 1.15f;
            text.color = Color.white;
            text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.text = initialText;
            StretchFull(textGo.GetComponent<RectTransform>(), 20f);
            return text;
        }

        private static GameObject CreateUiChild(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rect, float padding)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(padding, padding);
            rect.offsetMax = new Vector2(-padding, -padding);
        }

        private static Font ResolveBuiltinFont()
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return font;
        }
    }
}

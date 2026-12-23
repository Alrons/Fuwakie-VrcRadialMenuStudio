#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VrcRadialMenuStudio
{
    /// <summary>
    /// VRC Radial Menu Studio — полностью самостоятельный визуальный редактор и симулятор кругового меню VRChat.
    /// Работает с любыми шейдерами (Poiyomi, lilToon, Standard), без внешних зависимостей.
    /// </summary>
    public partial class VrcRadialMenuStudioWindow : EditorWindow
    {
        private static readonly Color VrcMainColor = new Color(0.14f, 0.18f, 0.20f, 0.96f);
        private static readonly Color VrcHoverColor = new Color(0.18f, 0.28f, 0.31f, 0.96f);
        private static readonly Color VrcBorderColor = new Color(0.10f, 0.38f, 0.42f, 1.0f);
        private static readonly Color VrcSelectedColor = new Color(0.07f, 0.52f, 0.56f, 0.98f);
        private static readonly Color VrcActiveRunningColor = new Color(0.09f, 0.44f, 0.48f, 0.96f);
        private static readonly Color VrcCenterIdleColor = new Color(0.06f, 0.24f, 0.27f, 1.0f);

        private static readonly int[] VrcControlTypeCodes = { 101, 102, 103, 201, 202, 203 };
        private static readonly string[] VrcControlTypeNames = { "Button", "Toggle", "SubMenu", "TwoAxisPuppet", "FourAxisPuppet", "RadialPuppet" };
        private static readonly string[] HandGestureNames = { "Neutral", "Fist", "Open", "Point", "Victory", "RockNRoll", "Gun", "ThumbsUp" };

        private const string LeftWidthPrefsKey = "VrcRadialStudio_LeftW_v1";
        private const string RightWidthPrefsKey = "VrcRadialStudio_RightW_v1";
        private const string LastAvatarGidPrefsKey = "VrcRadialStudio_LastAvatarGid_v1";
        private const string LastAvatarNamePrefsKey = "VrcRadialStudio_LastAvatarName_v1";
        private const float DefaultLeftW = 260f;
        private const float DefaultRightW = 440f;
        private const float MinWheelW = 310f;

        private GameObject avatarRoot;
        private GameObject lastScannedAvatar;
        private int lastAvatarMenuSignature = 0;
        private double lastMenuSignatureCheckTime = -10.0;
        private List<VrcRadialDissolveBridge.ExternalFuwakieConflictInfo> cachedFuwakieConflicts = new List<VrcRadialDissolveBridge.ExternalFuwakieConflictInfo>();
        private double lastFuwakieConflictCheckTime = -10.0;
        private GameObject lastFuwakieConflictAvatar;
        private string outputBaseFolder = "Assets/VrcRadialMenuStudio";

        private RadialMenuNode rootMenu;
        private readonly List<RadialMenuNode> navStack = new List<RadialMenuNode>();
        private int selectedChildIndex = 0;
        private int dragHoverVisualIdx = -1;
        private int lastHoveredVisualIdx = -1;

        private int leftTabIndex = 0;
        private bool showLeftPanel = false;
        private bool showPhysBoneFoldout = false;
        private bool showExternalBsFoldout = true;
        private RadialMenuNode cachedExternalBsNode;
        private int cachedExternalBsTargetHash;
        private double cachedExternalBsTime = -10.0;
        private readonly List<CaptureBlendShapesPopup.Entry> cachedNodeExternalBs = new List<CaptureBlendShapesPopup.Entry>();
        private string treeSearch = string.Empty;
        private readonly HashSet<RadialMenuNode> expandedFolders = new HashSet<RadialMenuNode>();
        private string paramSearch = string.Empty;

        private float leftPanelWidth = DefaultLeftW;
        private float rightPanelWidth = DefaultRightW;
        private bool draggingLeftSplit = false;
        private bool draggingRightSplit = false;

        private Vector2 treeScroll;
        private Vector2 inspectorScroll;
        private Vector2 nativeObjScroll;

        private readonly List<RadialParamDebugInfo> avatarParams = new List<RadialParamDebugInfo>();
        private readonly List<SkinnedMeshRenderer> avatarBlendShapeRenderers = new List<SkinnedMeshRenderer>();
        private int nativeSyncedBits = 0;

        // Live BlendShape Scene Preview
        private float radialSliderPreview01 = 0f;
        private readonly Dictionary<string, float> previewOrigBlendShapes = new Dictionary<string, float>();
        private readonly Dictionary<string, SkinnedMeshRenderer> previewBlendShapeRenderers = new Dictionary<string, SkinnedMeshRenderer>();

        private static VrcRadialMenuStudioWindow sharedBackend;

        public static VrcRadialMenuStudioWindow GetOrCreateSharedBackend()
        {
            if (sharedBackend == null)
            {
                sharedBackend = Resources.FindObjectsOfTypeAll<VrcRadialMenuStudioWindow>().FirstOrDefault();
                if (sharedBackend == null)
                {
                    sharedBackend = ScriptableObject.CreateInstance<VrcRadialMenuStudioWindow>();
                    sharedBackend.hideFlags = HideFlags.HideAndDontSave;
                    sharedBackend.InitializeSession();
                }
            }
            return sharedBackend;
        }

        [MenuItem("Tools/Fuwakie Radial Menu/Open Fuwakie Radial Menu (Inspector)", priority = 1)]
        public static void OpenInInspector()
        {
            var host = UnityEngine.Object.FindObjectOfType<FuwakieRadialMenuHost>(true);
            GameObject hostGo;
            if (host != null)
            {
                hostGo = host.gameObject;
                if (!hostGo.activeSelf) hostGo.SetActive(true);
            }
            else
            {
                hostGo = new GameObject("FuwakieRadialMenu");
                try { hostGo.tag = "EditorOnly"; } catch { }
                Undo.RegisterCreatedObjectUndo(hostGo, "Create FuwakieRadialMenu");
                host = hostGo.AddComponent<FuwakieRadialMenuHost>();
            }

            var backend = GetOrCreateSharedBackend();
            if (host.targetAvatar == null && backend.avatarRoot != null)
                host.targetAvatar = backend.avatarRoot;

            Selection.activeGameObject = hostGo;
            EditorGUIUtility.PingObject(hostGo);
            EditorApplication.ExecuteMenuItem("Window/General/Inspector");
        }

        [MenuItem("Tools/Fuwakie Radial Menu/Open Detachable Menu Tree", priority = 20)]
        public static void OpenTreeWindow() => VrcRadialMenuTreeWindow.Open();

        [MenuItem("Tools/Fuwakie Radial Menu/Open Detachable Slot Editor", priority = 21)]
        public static void OpenEditorWindow() => VrcRadialMenuInspectorWindow.Open();

        [MenuItem("Tools/Fuwakie Radial Menu/Open as Standalone Window", priority = 40)]
        public static void ShowWindow()
        {
            var win = GetWindow<VrcRadialMenuStudioWindow>("Fuwakie Radial Menu");
            win.minSize = new Vector2(720f, 580f);
            sharedBackend = win;
            win.Show();
        }

        private static string L(string en, string ru, string jp) => RadialLoc.Pick(en, ru, jp);

        private void OnEnable()
        {
            if (sharedBackend == null) sharedBackend = this;
            InitializeSession();
        }

        public void InitializeSession()
        {
            leftPanelWidth = Mathf.Clamp(EditorPrefs.GetFloat(LeftWidthPrefsKey, DefaultLeftW), 190f, 540f);
            rightPanelWidth = Mathf.Clamp(EditorPrefs.GetFloat(RightWidthPrefsKey, DefaultRightW), 330f, 780f);
            EnsureRoot();
            if (avatarRoot == null)
                avatarRoot = TryRestoreLastAvatarFromScene();
            if (avatarRoot == null && Selection.activeGameObject != null)
            {
                var anim = Selection.activeGameObject.GetComponentInParent<Animator>();
                if (anim != null) avatarRoot = anim.gameObject;
            }
            if (avatarRoot == null)
                avatarRoot = TryFindFirstAvatarInScene();
            SaveLastAvatarPrefs(avatarRoot);
            RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
        }

        private void OnDisable()
        {
            SaveLastAvatarPrefs(avatarRoot);
            RestoreBlendShapePreviews();
            VrcRadialGestureManagerHost.DisposeEditor();
        }

        private static void SaveLastAvatarPrefs(GameObject go)
        {
            if (go == null) return;
            try
            {
                string gid = GlobalObjectId.GetGlobalObjectIdSlow(go).ToString();
                if (!string.IsNullOrEmpty(gid))
                    EditorPrefs.SetString(LastAvatarGidPrefsKey, gid);
            }
            catch { }
            EditorPrefs.SetString(LastAvatarNamePrefsKey, go.name);
        }

        private static GameObject TryRestoreLastAvatarFromScene()
        {
            string savedGid = EditorPrefs.GetString(LastAvatarGidPrefsKey, string.Empty);
            if (!string.IsNullOrEmpty(savedGid) && GlobalObjectId.TryParse(savedGid, out var parsedGid))
            {
                var obj = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(parsedGid) as GameObject;
                if (obj != null && obj.scene.IsValid()) return obj;
            }

            string savedName = EditorPrefs.GetString(LastAvatarNamePrefsKey, string.Empty);
            if (!string.IsNullOrEmpty(savedName))
            {
                foreach (var comp in UnityEngine.Object.FindObjectsOfType<Component>(true))
                {
                    if (comp != null && comp.GetType().Name == "VRCAvatarDescriptor" && comp.gameObject.name == savedName)
                        return comp.gameObject;
                }
                foreach (var anim in UnityEngine.Object.FindObjectsOfType<Animator>(true))
                {
                    if (anim != null && anim.gameObject.name == savedName)
                        return anim.gameObject;
                }
            }
            return null;
        }

        private static GameObject TryFindFirstAvatarInScene()
        {
            foreach (var comp in UnityEngine.Object.FindObjectsOfType<Component>(false))
            {
                if (comp != null && comp.GetType().Name == "VRCAvatarDescriptor")
                    return comp.gameObject;
            }
            foreach (var comp in UnityEngine.Object.FindObjectsOfType<Component>(true))
            {
                if (comp != null && comp.GetType().Name == "VRCAvatarDescriptor")
                    return comp.gameObject;
            }
            return null;
        }

        private void Update()
        {
            if (EditorApplication.isPlaying || VrcRadialGestureManagerHost.IsInstallInProgress)
            {
                Repaint();
            }
            else
            {
                VrcRadialGestureManagerHost.DisposeEditor();
            }
        }

        private void EnsureRoot()
        {
            if (rootMenu == null)
            {
                rootMenu = new RadialMenuNode { title = "Expressions", slotKind = RadialSlotKind.SubMenu };
                rootMenu.EnsureChildren();
            }
            if (navStack.Count == 0) navStack.Add(rootMenu);
        }

        private RadialMenuNode CurrentFolder
        {
            get
            {
                EnsureRoot();
                var cur = navStack[navStack.Count - 1];
                cur.EnsureChildren();
                return cur;
            }
        }

        private RadialMenuNode SelectedNode
        {
            get
            {
                var cur = CurrentFolder;
                if (cur.children.Count == 0)
                    cur.children.Add(new RadialMenuNode { title = "New Slot", slotKind = RadialSlotKind.Empty });
                selectedChildIndex = Mathf.Clamp(selectedChildIndex, 0, cur.children.Count - 1);
                return cur.children[selectedChildIndex];
            }
        }

        // ==========================================================================================
        // КОМПАКТНЫЙ РЕЖИМ INSPECTOR (СВЕРХУ КОЛЕСО, СНИЗУ РЕДАКТОР + ОТКРЕПЛЯЕМЫЕ ДЕРЕВО И РЕДАКТОР)
        // ==========================================================================================
        public static void RepaintAllStudioViews()
        {
            if (sharedBackend != null) sharedBackend.Repaint();
            VrcRadialMenuTreeWindow.RepaintIfOpen();
            VrcRadialMenuInspectorWindow.RepaintIfOpen();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        public static bool HasAnyOpenStudioUnsavedChanges(out int unsavedCount)
        {
            unsavedCount = 0;
            var windows = new List<VrcRadialMenuStudioWindow>();
            if (sharedBackend != null) windows.Add(sharedBackend);
            foreach (var w in Resources.FindObjectsOfTypeAll<VrcRadialMenuStudioWindow>())
            {
                if (w != null && !windows.Contains(w))
                    windows.Add(w);
            }
            foreach (var w in windows)
            {
                if (w != null && w.avatarRoot != null && w.rootMenu != null)
                    unsavedCount += CountUnsavedRecursive(w.rootMenu, w.rootMenu);
            }
            return unsavedCount > 0;
        }

        public static void SaveAllOpenStudiosUnsavedChanges()
        {
            var windows = new List<VrcRadialMenuStudioWindow>();
            if (sharedBackend != null) windows.Add(sharedBackend);
            foreach (var w in Resources.FindObjectsOfTypeAll<VrcRadialMenuStudioWindow>())
            {
                if (w != null && !windows.Contains(w))
                    windows.Add(w);
            }
            foreach (var w in windows)
            {
                if (w != null && w.avatarRoot != null && w.rootMenu != null && CountUnsavedRecursive(w.rootMenu, w.rootMenu) > 0)
                    w.SaveAllUnsavedBeforePlay();
            }
        }

        private static int CountUnsavedRecursive(RadialMenuNode folder, RadialMenuNode root)
        {
            if (folder == null) return 0;
            int cnt = 0;
            if (folder != root && folder.slotKind != RadialSlotKind.Empty && !folder.isSaved)
                cnt++;
            if (folder.children != null)
            {
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (!c.isSaved) cnt++;
                    if (c.IsFolder) cnt += CountUnsavedRecursive(c, root);
                }
            }
            return cnt;
        }

        public static void RefreshAllOpenStudios(GameObject targetAvatar = null)
        {
            VrcRadialDissolveBridge.InvalidatePresetCache();
            VrcRadialDissolveBridge.RefreshDetection();

            var windows = new List<VrcRadialMenuStudioWindow>();
            if (sharedBackend != null) windows.Add(sharedBackend);
            foreach (var w in Resources.FindObjectsOfTypeAll<VrcRadialMenuStudioWindow>())
            {
                if (w != null && !windows.Contains(w))
                    windows.Add(w);
            }

            foreach (var w in windows)
            {
                if (w == null) continue;
                w.EnsureRoot();
                if (targetAvatar != null)
                {
                    if (w.avatarRoot == null || w.avatarRoot == targetAvatar)
                    {
                        w.avatarRoot = targetAvatar;
                        w.RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                    }
                }
                else if (w.avatarRoot != null)
                {
                    w.RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                }
            }

            RepaintAllStudioViews();
            try { UnityEditor.ActiveEditorTracker.sharedTracker.ForceRebuild(); } catch { }
        }

        private static int ComputeAvatarMenuSignature(GameObject root)
        {
            if (root == null) return 0;
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + root.GetInstanceID();
                foreach (var comp in root.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null) continue;
                    string tn = comp.GetType().Name;
                    if (tn == "VRCFury" || tn == "ModularAvatarMenuInstaller" ||
                        tn == "ModularAvatarParameters" || tn == "VRCAvatarDescriptor")
                    {
                        hash = hash * 31 + comp.GetInstanceID();
                        hash = hash * 31 + ((comp is Behaviour beh && beh.enabled) ? 1 : 0);
                        bool isRootOrInstaller = comp.transform == root.transform ||
                            (comp.transform.parent == root.transform &&
                             (comp.gameObject.name.IndexOf("Installer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              comp.gameObject.name.IndexOf("Dissolve", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              comp.gameObject.name.IndexOf("VrcRadial", StringComparison.OrdinalIgnoreCase) >= 0));
                        if (isRootOrInstaller)
                            hash = hash * 31 + (comp.gameObject.activeSelf ? 1 : 0);
                        if (tn == "VRCAvatarDescriptor")
                        {
                            var so = new SerializedObject(comp);
                            var mRef = so.FindProperty("expressionsMenu")?.objectReferenceValue;
                            var pRef = so.FindProperty("expressionParameters")?.objectReferenceValue;
                            hash = hash * 31 + (mRef != null ? mRef.GetInstanceID() : 0);
                            hash = hash * 31 + (pRef != null ? pRef.GetInstanceID() : 0);
                        }
                    }
                }
                return hash;
            }
        }

        private void SyncMenuIfAvatarOrInstallersChanged()
        {
            EnsureRoot();
            if (avatarRoot != lastScannedAvatar)
            {
                RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                return;
            }

            if (avatarRoot != null && Event.current != null && Event.current.type == EventType.Layout)
            {
                double now = EditorApplication.timeSinceStartup;
                if (now - lastMenuSignatureCheckTime > 0.35)
                {
                    lastMenuSignatureCheckTime = now;
                    int sig = ComputeAvatarMenuSignature(avatarRoot);
                    if (sig != lastAvatarMenuSignature)
                    {
                        if (HasUnsavedChangesRecursive(rootMenu))
                        {
                            lastAvatarMenuSignature = sig;
                            RefreshAvatarBlendShapeRenderers();
                        }
                        else
                        {
                            RebuildUnifiedMenu(preserveUnsavedNewNodes: true);
                        }
                    }
                }
            }
        }

        public void DrawInspectorModeGUI(FuwakieRadialMenuHost host, Action repaintHost)
        {
            sharedBackend = this;
            EnsureRoot();
            if (host != null && host.targetAvatar != null && avatarRoot == null)
                avatarRoot = host.targetAvatar;
            SyncMenuIfAvatarOrInstallersChanged();
            if (host != null && host.targetAvatar != avatarRoot)
                host.targetAvatar = avatarRoot;

            // В Play Mode показываем переход в Gesture Manager (если не переключилось автоматически)
            if (EditorApplication.isPlaying)
            {
                DrawPlayModeRedirectCard();
                return;
            }

            // Компактная шапка для Inspector (идеально помещается даже на узких экранах!)
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(L("Avatar:", "Аватар:", "アバター:"), GUILayout.Width(48));
            EditorGUI.BeginChangeCheck();
            avatarRoot = (GameObject)EditorGUILayout.ObjectField(avatarRoot, typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck())
            {
                RestoreBlendShapePreviews();
                if (host != null) host.targetAvatar = avatarRoot;
                RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                RepaintAllStudioViews();
            }
            if (GUILayout.Button("↻", EditorStyles.miniButton, GUILayout.Width(24)))
            {
                RebuildUnifiedMenu(preserveUnsavedNewNodes: true);
                RepaintAllStudioViews();
            }
            int lang = (int)RadialLoc.CurrentLang;
            int newLang = GUILayout.Toolbar(lang, new[] { "EN", "RU", "JP" }, EditorStyles.miniButton, GUILayout.Width(78));
            if (newLang != lang) { RadialLoc.CurrentLang = (RadialUiLanguage)newLang; RepaintAllStudioViews(); }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(3);
            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = new Color(0.45f, 0.78f, 0.96f);
            if (GUILayout.Button(L("▶ Test (GM)", "▶ Тест (GM)", "▶ テスト (GM)"), EditorStyles.miniButton, GUILayout.Height(22)))
                VrcRadialGestureManagerHost.LaunchTestWithGestureManager(L, avatarRoot, SaveAllUnsavedBeforePlay);
            GUI.backgroundColor = Color.white;

            bool treeOpen = VrcRadialMenuTreeWindow.IsOpen;
            GUI.backgroundColor = treeOpen ? new Color(0.42f, 0.80f, 0.72f) : Color.white;
            if (GUILayout.Button(L("☰ Tree", "☰ Дерево", "☰ ツリー"), EditorStyles.miniButton, GUILayout.Height(22)))
                VrcRadialMenuTreeWindow.Toggle();
            GUI.backgroundColor = Color.white;

            bool editorDetached = VrcRadialMenuInspectorWindow.IsOpen;
            GUI.backgroundColor = editorDetached ? new Color(0.42f, 0.80f, 0.72f) : Color.white;
            if (GUILayout.Button(editorDetached ? L("↙ Dock Editor", "↙ Вернуть редактор", "↙ 戻す") : L("⬈ Detach Editor", "⬈ Открепить редактор", "⬈ 分離"), EditorStyles.miniButton, GUILayout.Height(22)))
                VrcRadialMenuInspectorWindow.Toggle();
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            if (navStack.Count > 1)
            {
                EditorGUILayout.Space(2);
                EditorGUILayout.BeginHorizontal();
                int crumbClick = -1;
                for (int i = 0; i < navStack.Count; i++)
                {
                    if (i > 0) GUILayout.Label("›", EditorStyles.miniLabel, GUILayout.Width(10));
                    string lbl = RadialRichTextUtility.Shorten(navStack[i].title, 14);
                    if (GUILayout.Button(lbl, EditorStyles.miniButton, GUILayout.MaxWidth(110)))
                        crumbClick = i;
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                if (crumbClick >= 0)
                {
                    RestoreBlendShapePreviews();
                    while (navStack.Count > crumbClick + 1) navStack.RemoveAt(navStack.Count - 1);
                    selectedChildIndex = 0;
                    RepaintAllStudioViews();
                }
            }
            EditorGUILayout.EndVertical();

            DrawMemoryBar();
            DrawStandaloneFuwakieConflictBanner();
            VrcRadialGestureManagerHost.DrawInstallProgressBannerIfActive(L);

            // СВЕРХУ: компактное круговое меню VRChat по ширине Inspector!
            float wheelSize = Mathf.Clamp(EditorGUIUtility.currentViewWidth - 36f, 230f, 340f);
            DrawRadialWheelInsideRect(GUILayoutUtility.GetRect(wheelSize, wheelSize, GUILayout.ExpandWidth(true)), repaintHost);

            // СНИЗУ: редактор выбранного слота (если не откреплён в отдельное окно!)
            if (!VrcRadialMenuInspectorWindow.IsOpen)
            {
                EditorGUILayout.Space(6);
                DrawSlotEditorBody(inScrollView: false);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    L("Slot Editor is detached into a separate window. Close it or click «Dock Editor» above to bring it back here.",
                      "Редактор слота откреплён в отдельное окно. Закрой его или нажми «↙ Вернуть редактор» выше, чтобы вернуть его сюда.",
                      "スロットエディタは別ウィンドウに分離されています。"),
                    MessageType.Info);
            }
        }

        private void DrawStandaloneFuwakieConflictBanner()
        {
            if (avatarRoot == null || rootMenu == null || Application.isPlaying) return;
            double now = EditorApplication.timeSinceStartup;
            if (lastFuwakieConflictAvatar != avatarRoot || now - lastFuwakieConflictCheckTime > 1.5)
            {
                lastFuwakieConflictAvatar = avatarRoot;
                lastFuwakieConflictCheckTime = now;
                var allItems = new List<RadialMenuNode>();
                CollectStudioItemsRecursive(rootMenu, allItems);
                var managedObjs = new List<GameObject>();
                foreach (var it in allItems)
                    if (it?.targetObjects != null) managedObjs.AddRange(it.targetObjects);
                cachedFuwakieConflicts = VrcRadialDissolveBridge.FindConflictingStandaloneFuwakieItemEffects(avatarRoot, managedObjs);
            }

            if (cachedFuwakieConflicts == null || cachedFuwakieConflicts.Count == 0) return;

            VrcRadialDissolveBridge.ExternalFuwakieConflictInfo toRemove = null;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foreach (var c in cachedFuwakieConflicts)
            {
                string kind = c.isPoiyomi ? "Poiyomi" : "lilToon";
                string objList = string.Join(", ", c.overlappingObjectNames.Take(5));
                if (c.overlappingObjectNames.Count > 5) objList += "...";
                EditorGUILayout.HelpBox(
                    L($"Standalone Fuwakie {kind} effect '{c.effectName}' overlaps with Radial Menu objects ({objList}). This can cause conflicting FX animations or hide outfit meshes.",
                      $"Отдельный эффект Fuwakie {kind} «{c.effectName}» пересекается с объектами кругового меню ({objList}). Это может вызывать конфликты анимаций и скрывать одежду.",
                      $"単体の Fuwakie {kind} エフェクト「{c.effectName}」がラジアルメニューの対象 ({objList}) と競合しています。アニメーション競合や非表示化の原因になります。"),
                    MessageType.Warning);

                GUI.backgroundColor = new Color(0.95f, 0.62f, 0.42f);
                if (GUILayout.Button(
                    L($"🧹 Remove Conflicting Fuwakie Effect ({c.effectName})",
                      $"🧹 Удалить конфликтующий эффект Fuwakie ({c.effectName})",
                      $"🧹 競合するFuwakie設定を削除 ({c.effectName})"),
                    GUILayout.Height(22)))
                {
                    toRemove = c;
                }
                GUI.backgroundColor = Color.white;
            }
            EditorGUILayout.EndVertical();

            if (toRemove != null)
            {
                if (VrcRadialDissolveBridge.TryDeleteStandaloneFuwakieEffect(avatarRoot, toRemove))
                {
                    lastFuwakieConflictCheckTime = -10.0;
                    RebuildUnifiedMenu(preserveUnsavedNewNodes: true);
                    SceneView.RepaintAll();
                    RepaintAllStudioViews();
                }
            }
        }

        private void DrawPlayModeRedirectCard()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(
                L("Live Test via Gesture Manager (BlackStartx • MIT License)",
                  "Живой тест через Gesture Manager (автор: BlackStartx • MIT License)",
                  "Gesture Manager でテスト中 (BlackStartx • MIT License)"),
                EditorStyles.boldLabel);
            EditorGUILayout.Space(4);
            if (VrcRadialGestureManagerHost.IsInstalled)
            {
                EditorGUILayout.BeginHorizontal();
                GUI.backgroundColor = new Color(0.45f, 0.78f, 0.96f);
                if (GUILayout.Button(L("Show Gesture Manager in Inspector", "Показать Gesture Manager здесь", "Gesture Manager を表示"), GUILayout.Height(28)))
                {
                    var gm = VrcRadialGestureManagerHost.EnsureGestureManagerInScene();
                    if (gm != null) Selection.activeGameObject = gm.gameObject;
                }
                GUI.backgroundColor = new Color(0.95f, 0.52f, 0.48f);
                if (GUILayout.Button(L("⏹ Stop Test", "⏹ Стоп", "⏹ 停止"), GUILayout.Width(90), GUILayout.Height(28)))
                    EditorApplication.isPlaying = false;
                GUI.backgroundColor = Color.white;
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                VrcRadialGestureManagerHost.DrawEmbeddedPlayPanel(L, RepaintAllStudioViews);
            }
            EditorGUILayout.EndVertical();
        }

        public void DrawDetachedTreeGUI()
        {
            SyncMenuIfAvatarOrInstallersChanged();
            float savedW = leftPanelWidth;
            leftPanelWidth = Mathf.Max(220f, EditorGUIUtility.currentViewWidth - 12f);
            DrawLeftPanel();
            leftPanelWidth = savedW;
        }

        public void DrawDetachedSlotEditorGUI()
        {
            SyncMenuIfAvatarOrInstallersChanged();
            DrawSlotEditorBody(inScrollView: true);
        }

        private void DrawSlotEditorBody(bool inScrollView)
        {
            float prevLW = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.36f, 110f, 175f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandWidth(true));

            var node = SelectedNode;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"#{selectedChildIndex + 1} • {RadialRichTextUtility.Shorten(node.title, 26)}", EditorStyles.boldLabel);
            if (node.isExistingVrc) GUILayout.Label($"[{node.nativeSourceTag}]", EditorStyles.miniBoldLabel, GUILayout.Width(82));
            EditorGUILayout.EndHorizontal();

            if (inScrollView)
                inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll);

            if (node.slotKind == RadialSlotKind.ExistingVrcControl)
                DrawExistingControlInspector(node);
            else
                DrawNewSlotInspector(node);

            if (inScrollView)
                EditorGUILayout.EndScrollView();

            EditorGUILayout.EndVertical();
            EditorGUIUtility.labelWidth = prevLW;
        }

        private void OnGUI()
        {
            SyncMenuIfAvatarOrInstallersChanged();

            DrawTopToolbar();
            DrawMemoryBar();
            DrawStandaloneFuwakieConflictBanner();
            VrcRadialGestureManagerHost.DrawInstallProgressBannerIfActive(L);

            ClampPanelWidths();

            EditorGUILayout.BeginHorizontal();
            if (showLeftPanel)
            {
                DrawLeftPanel();
                DrawSplitter(isLeft: true);
            }
            if (EditorApplication.isPlaying)
                VrcRadialGestureManagerHost.DrawEmbeddedPlayPanel(L, Repaint);
            else
                DrawCenterRadialWheel();
            DrawSplitter(isLeft: false);
            DrawRightInspector();
            EditorGUILayout.EndHorizontal();

            HandleSplitterDrag();

            if (Event.current.type == EventType.DragUpdated || draggingLeftSplit || draggingRightSplit)
                Repaint();
        }

        // ==========================================================================================
        // ВЕРХНЯЯ ПАНЕЛЬ + ПАМЯТЬ + ПАНЕЛЬ ТЕСТА
        // ==========================================================================================
        private void DrawTopToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar, GUILayout.Height(28));

            GUILayout.Label(L("Avatar:", "Аватар:", "アバター:"), GUILayout.Width(50));
            EditorGUI.BeginChangeCheck();
            avatarRoot = (GameObject)EditorGUILayout.ObjectField(avatarRoot, typeof(GameObject), true, GUILayout.Width(190));
            if (EditorGUI.EndChangeCheck())
            {
                RestoreBlendShapePreviews();
                RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
            }

            if (GUILayout.Button("↻", EditorStyles.toolbarButton, GUILayout.Width(24)))
                RebuildUnifiedMenu(preserveUnsavedNewNodes: true);

            GUILayout.Space(6);
            int crumbClickIdx = -1;
            for (int i = 0; i < navStack.Count; i++)
            {
                if (i > 0) GUILayout.Label("›", GUILayout.Width(10));
                string lbl = i == 0 ? "🏠 " + RadialRichTextUtility.Shorten(navStack[i].title, 14) : "📁 " + RadialRichTextUtility.Shorten(navStack[i].title, 14);
                if (GUILayout.Button(lbl, EditorStyles.toolbarButton, GUILayout.MaxWidth(135)))
                    crumbClickIdx = i;
            }
            if (crumbClickIdx >= 0)
            {
                RestoreBlendShapePreviews();
                while (navStack.Count > crumbClickIdx + 1) navStack.RemoveAt(navStack.Count - 1);
                selectedChildIndex = 0;
            }

            GUILayout.FlexibleSpace();

            GUI.backgroundColor = EditorApplication.isPlaying ? new Color(0.95f, 0.52f, 0.48f) : new Color(0.45f, 0.78f, 0.96f);
            string testBtnLbl = EditorApplication.isPlaying
                ? L("⏹ Stop Test", "⏹ Стоп Тест", "⏹ テスト停止")
                : L("▶ Test (Gesture Manager)", "▶ Тест (Gesture Manager)", "▶ テスト (GM)");
            if (GUILayout.Button(testBtnLbl, EditorStyles.toolbarButton, GUILayout.Width(168)))
                VrcRadialGestureManagerHost.LaunchTestWithGestureManager(L, avatarRoot, SaveAllUnsavedBeforePlay);
            GUI.backgroundColor = Color.white;

            showLeftPanel = GUILayout.Toggle(showLeftPanel, L("☰ Tree", "☰ Дерево", "☰ ツリー"), EditorStyles.toolbarButton, GUILayout.Width(72));

            int lang = (int)RadialLoc.CurrentLang;
            int newLang = GUILayout.Toolbar(lang, new[] { "EN", "RU", "JP" }, EditorStyles.toolbarButton, GUILayout.Width(84));
            if (newLang != lang) { RadialLoc.CurrentLang = (RadialUiLanguage)newLang; RepaintAllStudioViews(); }



            EditorGUILayout.EndHorizontal();
        }

        private void DrawMemoryBar()
        {
            int newBits = EstimateNewBits(rootMenu);
            int total = nativeSyncedBits + newBits;
            Rect r = EditorGUILayout.GetControlRect(false, 18f);
            EditorGUI.DrawRect(r, new Color(0.12f, 0.14f, 0.17f, 1f));
            Color col = total > 256 ? new Color(0.90f, 0.28f, 0.30f, 0.85f) : (total > 210 ? new Color(0.95f, 0.72f, 0.22f, 0.85f) : new Color(0.12f, 0.56f, 0.58f, 0.85f));
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width * Mathf.Clamp01(total / 256f), r.height), col);

            string mode = EditorApplication.isPlaying
                ? L("LIVE TEST (Gesture Manager • BlackStartx MIT)", "ЖИВОЙ ТЕСТ (Gesture Manager • BlackStartx MIT)", "ライブテスト (Gesture Manager)")
                : L("EDIT MODE (1-click selects, 2nd click enters folder)", "РЕДАКТОР (1 клик выделяет, 2-й входит в папку)", "編集モード");
            string txt = r.width < 680f
                ? L($"VRChat Memory: {total}/256 bits (Native {nativeSyncedBits} + New {newBits})",
                    $"Память VRChat: {total}/256 бит (Родные {nativeSyncedBits} + Новые {newBits})",
                    $"メモリ: {total}/256 bit (既存 {nativeSyncedBits} + 新規 {newBits})")
                : L($"{mode}  |  VRChat Memory: {total}/256 bits (Native {nativeSyncedBits} + New {newBits})  |  BS Meshes: {avatarBlendShapeRenderers.Count}",
                    $"{mode}  |  Память VRChat: {total}/256 бит (Родные {nativeSyncedBits} + Новые {newBits})  |  Мешей с BS: {avatarBlendShapeRenderers.Count}",
                    $"{mode}  |  メモリ: {total}/256 bit (既存 {nativeSyncedBits} + 新規 {newBits})  |  BSメッシュ: {avatarBlendShapeRenderers.Count}");
            GUI.Label(r, txt, new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } });
        }

        // ==========================================================================================
        // СПЛИТТЕРЫ
        // ==========================================================================================
        private void ClampPanelWidths()
        {
            float w = position.width;
            if (w <= 100f) return;
            float maxComb = Mathf.Max(500f, w - MinWheelW - 20f);
            if (showLeftPanel)
            {
                leftPanelWidth = Mathf.Clamp(leftPanelWidth, 190f, Mathf.Min(540f, maxComb - 310f));
                rightPanelWidth = Mathf.Clamp(rightPanelWidth, 330f, Mathf.Min(780f, maxComb - leftPanelWidth));
            }
            else
                rightPanelWidth = Mathf.Clamp(rightPanelWidth, 330f, Mathf.Min(780f, maxComb));
        }

        private void DrawSplitter(bool isLeft)
        {
            Rect r = GUILayoutUtility.GetRect(6f, 100f, GUILayout.Width(6f), GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(r, MouseCursor.ResizeHorizontal);
            bool drag = isLeft ? draggingLeftSplit : draggingRightSplit;
            Color col = drag ? new Color(0.20f, 0.85f, 0.90f, 0.95f) : (r.Contains(Event.current.mousePosition) ? new Color(0.25f, 0.62f, 0.68f, 0.7f) : new Color(0.16f, 0.19f, 0.22f, 0.9f));
            EditorGUI.DrawRect(new Rect(r.x + 2f, r.y, 2f, r.height), col);

            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                if (e.clickCount == 2)
                {
                    if (isLeft) { leftPanelWidth = DefaultLeftW; EditorPrefs.SetFloat(LeftWidthPrefsKey, leftPanelWidth); }
                    else { rightPanelWidth = DefaultRightW; EditorPrefs.SetFloat(RightWidthPrefsKey, rightPanelWidth); }
                    e.Use(); Repaint(); return;
                }
                if (isLeft) draggingLeftSplit = true; else draggingRightSplit = true;
                e.Use();
            }
        }

        private void HandleSplitterDrag()
        {
            if (!draggingLeftSplit && !draggingRightSplit) return;
            Event e = Event.current;
            if (e.type == EventType.MouseDrag)
            {
                if (draggingLeftSplit) leftPanelWidth = Mathf.Clamp(e.mousePosition.x - 4f, 190f, 540f);
                else rightPanelWidth = Mathf.Clamp(position.width - e.mousePosition.x - 4f, 330f, 780f);
                ClampPanelWidths();
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseUp || e.rawType == EventType.MouseUp)
            {
                if (draggingLeftSplit) EditorPrefs.SetFloat(LeftWidthPrefsKey, leftPanelWidth);
                if (draggingRightSplit) EditorPrefs.SetFloat(RightWidthPrefsKey, rightPanelWidth);
                draggingLeftSplit = false; draggingRightSplit = false; Repaint();
            }
        }

    }

    [CustomEditor(typeof(FuwakieRadialMenuHost))]
    public class FuwakieRadialMenuHostEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var host = target as FuwakieRadialMenuHost;
            var backend = VrcRadialMenuStudioWindow.GetOrCreateSharedBackend();
            if (backend == null) return;
            backend.DrawInspectorModeGUI(host, Repaint);
        }
    }

    public class VrcRadialMenuTreeWindow : EditorWindow
    {
        private static VrcRadialMenuTreeWindow instance;
        public static bool IsOpen => instance != null;

        public static void Open()
        {
            instance = GetWindow<VrcRadialMenuTreeWindow>(RadialLoc.Pick("Menu Tree", "Дерево меню", "メニューツリー"));
            instance.minSize = new Vector2(230f, 320f);
            instance.Show();
        }

        public static void Toggle()
        {
            if (instance != null) { instance.Close(); instance = null; }
            else Open();
        }

        public static void RepaintIfOpen()
        {
            if (instance != null)
            {
                instance.titleContent = new GUIContent(RadialLoc.Pick("Menu Tree", "Дерево меню", "メニューツリー"));
                instance.Repaint();
            }
        }

        private void OnEnable() => instance = this;
        private void OnDisable() { if (instance == this) instance = null; }

        private void OnGUI()
        {
            var backend = VrcRadialMenuStudioWindow.GetOrCreateSharedBackend();
            if (backend != null) backend.DrawDetachedTreeGUI();
        }
    }

    public class VrcRadialMenuInspectorWindow : EditorWindow
    {
        private static VrcRadialMenuInspectorWindow instance;
        public static bool IsOpen => instance != null;

        public static void Open()
        {
            instance = GetWindow<VrcRadialMenuInspectorWindow>(RadialLoc.Pick("Slot Editor", "Редактор слота", "スロット編集"));
            instance.minSize = new Vector2(320f, 400f);
            instance.Show();
            VrcRadialMenuStudioWindow.RepaintAllStudioViews();
        }

        public static void Toggle()
        {
            if (instance != null) { instance.Close(); instance = null; VrcRadialMenuStudioWindow.RepaintAllStudioViews(); }
            else Open();
        }

        public static void RepaintIfOpen()
        {
            if (instance != null)
            {
                instance.titleContent = new GUIContent(RadialLoc.Pick("Slot Editor", "Редактор слота", "スロット編集"));
                instance.Repaint();
            }
        }

        private void OnEnable() { instance = this; VrcRadialMenuStudioWindow.RepaintAllStudioViews(); }
        private void OnDisable() { if (instance == this) instance = null; VrcRadialMenuStudioWindow.RepaintAllStudioViews(); }

        private void OnGUI()
        {
            var backend = VrcRadialMenuStudioWindow.GetOrCreateSharedBackend();
            if (backend != null) backend.DrawDetachedSlotEditorGUI();
        }
    }
}
#endif
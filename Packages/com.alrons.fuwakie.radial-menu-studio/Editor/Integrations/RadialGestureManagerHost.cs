#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Networking;

namespace VrcRadialMenuStudio
{
    /// <summary>
    /// Чистая интеграция с Gesture Manager (автор: BlackStartx, лицензия MIT: https://github.com/BlackStartx/VRC-Gesture-Manager):
    /// - 0 скопированного чужого кода: подключается к уже установленному в проекте компоненту GestureManager через стандартный Unity Editor.CreateEditor;
    /// - Если Gesture Manager не установлен в проекте, предлагает пользователю установить официальный релиз (MIT) автоматически в 1 клик;
    /// - Всегда отображает явное указание авторства BlackStartx (MIT License) и ссылку на оригинальный репозиторий.
    /// </summary>
    /// <summary>
    /// Автоматически переключает Inspector с FuwakieRadialMenu на GestureManager при входе в Play Mode
    /// и возвращает обратно на FuwakieRadialMenu при выходе из Play Mode!
    /// </summary>
    [InitializeOnLoad]
    public static class FuwakieRadialPlayModeSwitcher
    {
        private const string WasHostSelectedKey = "VrcRadialStudio_WasHostSelected_v1";

        static FuwakieRadialPlayModeSwitcher()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                bool alreadyRequested = EditorPrefs.GetBool(WasHostSelectedKey, false);
                if (!alreadyRequested && VrcRadialMenuStudioWindow.HasAnyOpenStudioUnsavedChanges(out int unsavedCnt))
                {
                    int choice = EditorUtility.DisplayDialogComplex(
                        RadialLoc.Pick("Unsaved Radial Menu Changes", "Несохранённые изменения в меню", "未保存のメニュー変更"),
                        RadialLoc.Pick(
                            $"You have {unsavedCnt} unsaved slot(s) in Fuwakie Radial Menu.\nNew toggles will NOT appear in Gesture Manager / Play Mode until saved.\n\nSave changes and start Play Mode?",
                            $"В Fuwakie Radial Menu есть несохранённые изменения ({unsavedCnt} шт.).\nНовые кнопки НЕ появятся в Gesture Manager / Play Mode, пока не нажато «Сохранить».\n\nСохранить изменения перед запуском?",
                            $"Fuwakie Radial Menu に未保存の変更が {unsavedCnt} 件あります。\n保存しない場合、Gesture Manager / 再生モードに新しいトグルが反映されません。\n\n保存してから再生しますか？"),
                        RadialLoc.Pick("Save & Play", "Сохранить и запустить", "保存して再生"),
                        RadialLoc.Pick("Cancel", "Отмена", "キャンセル"),
                        RadialLoc.Pick("Play Without Saving", "Запустить без сохранения", "保存せず再生"));

                    if (choice == 0)
                    {
                        EditorApplication.isPlaying = false;
                        bool hostSelSave = Selection.activeGameObject != null &&
                                           Selection.activeGameObject.GetComponent<FuwakieRadialMenuHost>() != null;
                        EditorPrefs.SetBool(WasHostSelectedKey, hostSelSave);
                        if (hostSelSave && VrcRadialGestureManagerHost.IsInstalled)
                            VrcRadialGestureManagerHost.EnsureGestureManagerInScene();
                        VrcRadialMenuStudioWindow.SaveAllOpenStudiosUnsavedChanges();
                        AssetDatabase.SaveAssets();
                        EditorApplication.delayCall += () => { EditorApplication.isPlaying = true; };
                        return;
                    }
                    else if (choice == 1)
                    {
                        EditorApplication.isPlaying = false;
                        return;
                    }
                }

                bool hostSelected = Selection.activeGameObject != null &&
                                    Selection.activeGameObject.GetComponent<FuwakieRadialMenuHost>() != null;
                bool shouldSwitch = alreadyRequested || hostSelected;
                EditorPrefs.SetBool(WasHostSelectedKey, shouldSwitch);
                if (shouldSwitch && VrcRadialGestureManagerHost.IsInstalled)
                    VrcRadialGestureManagerHost.EnsureGestureManagerInScene();
            }
            else if (state == PlayModeStateChange.EnteredPlayMode)
            {
                if (EditorPrefs.GetBool(WasHostSelectedKey, false) && VrcRadialGestureManagerHost.IsInstalled)
                {
                    EditorApplication.delayCall += () =>
                    {
                        var gm = VrcRadialGestureManagerHost.EnsureGestureManagerInScene();
                        if (gm != null) Selection.activeGameObject = gm.gameObject;
                    };
                }
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                VrcRadialGestureManagerHost.DisposeEditor();
                bool shouldReturn = EditorPrefs.GetBool(WasHostSelectedKey, false);
                EditorPrefs.SetBool(WasHostSelectedKey, false);
                if (shouldReturn)
                {
                    EditorApplication.delayCall += () =>
                    {
                        var host = UnityEngine.Object.FindObjectOfType<FuwakieRadialMenuHost>(true);
                        if (host != null)
                        {
                            Selection.activeGameObject = host.gameObject;
                            EditorApplication.ExecuteMenuItem("Window/General/Inspector");
                            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                        }
                    };
                }
            }
        }
    }

    public static class VrcRadialGestureManagerHost
    {
        public const string RepoUrl = "https://github.com/BlackStartx/VRC-Gesture-Manager";
        public const string OfficialReleaseZipUrl = "https://github.com/BlackStartx/VRC-Gesture-Manager/releases/download/v3.9.9/GestureManager3.9.9.zip";
        public const string PackageFolderName = "vrchat.blackstartx.gesture-manager";

        private static bool installInProgress = false;
        private static string installStatusMessage = string.Empty;
        private static float installProgress01 = 0f;
        private static UnityWebRequest activeDownload;
        private static UnityEditor.Editor cachedGmEditor;
        private static UnityEngine.Object cachedGmTarget;
        private static Vector2 gmScrollPos;

        public static bool IsInstallInProgress => installInProgress;

        public static Type FindGestureManagerComponentType()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var t in asm.GetTypes())
                    {
                        if (t != null && t.Name == "GestureManager" && typeof(MonoBehaviour).IsAssignableFrom(t))
                            return t;
                    }
                }
                catch { }
            }
            return null;
        }

        public static bool IsInstalled => FindGestureManagerComponentType() != null;

        public static MonoBehaviour FindGestureManagerInScene()
        {
            Type gmType = FindGestureManagerComponentType();
            if (gmType == null) return null;
            return UnityEngine.Object.FindObjectsOfType(gmType, true).FirstOrDefault() as MonoBehaviour;
        }

        public static MonoBehaviour EnsureGestureManagerInScene()
        {
            var existing = FindGestureManagerInScene();
            if (existing != null)
            {
                if (!existing.gameObject.activeSelf) existing.gameObject.SetActive(true);
                if (!existing.enabled) existing.enabled = true;
                return existing;
            }

            // Пробуем стандартный пункт меню Gesture Manager
            EditorApplication.ExecuteMenuItem("Tools/Gesture Manager Emulator");
            existing = FindGestureManagerInScene();
            if (existing != null) return existing;

            // Резервный вариант: создаём объект напрямую с компонентом GestureManager
            Type gmType = FindGestureManagerComponentType();
            if (gmType == null) return null;
            var go = new GameObject("GestureManager");
            Undo.RegisterCreatedObjectUndo(go, "Create GestureManager");
            return go.AddComponent(gmType) as MonoBehaviour;
        }

        public static void LaunchTestWithGestureManager(Func<string, string, string, string> loc, GameObject targetAvatar = null, Action saveUnsavedBeforePlay = null)
        {
            if (EditorApplication.isPlaying)
            {
                DisposeEditor();
                EditorApplication.isPlaying = false;
                return;
            }

            if (!IsInstalled)
            {
                int choice = EditorUtility.DisplayDialogComplex(
                    loc("Install Gesture Manager?", "Установить Gesture Manager?", "Gesture Manager をインストールしますか？"),
                    loc("Gesture Manager (by BlackStartx, MIT License) is not installed in this project.\n\nWould you like to download and install the official Gesture Manager package automatically?",
                        "Gesture Manager (автор: BlackStartx, лицензия MIT) не установлен в этом проекте.\n\nУстановить официальный пакет Gesture Manager автоматически прямо сейчас?",
                        "Gesture Manager（作: BlackStartx / MIT License）が見つかりません。\n\n公式パッケージを自動でダウンロード・インストールしますか？"),
                    loc("Install Automatically", "Установить автоматически", "自動インストール"),
                    loc("Cancel", "Отмена", "キャンセル"),
                    loc("Open GitHub", "Открыть GitHub", "GitHubを開く"));

                if (choice == 0) StartAutoInstall();
                else if (choice == 2) Application.OpenURL(RepoUrl);
                return;
            }

            try
            {
                saveUnsavedBeforePlay?.Invoke();
            }
            catch (Exception ex)
            {
                RadialLoc.LogWarning(
                    $"Auto-save before Gesture Manager test note: {ex.Message}",
                    $"Примечание автосохранения перед тестом в Gesture Manager: {ex.Message}",
                    $"Gesture Manager テスト前の自動保存注記: {ex.Message}");
            }

            var gm = EnsureGestureManagerInScene();
            if (gm != null)
            {
                if (targetAvatar != null)
                {
                    Component targetDesc = null;
                    foreach (var c in targetAvatar.GetComponents<Component>())
                    {
                        if (c != null && c.GetType().Name == "VRCAvatarDescriptor")
                        {
                            targetDesc = c;
                            break;
                        }
                    }
                    if (targetDesc != null)
                    {
                        var soGm = new SerializedObject(gm);
                        var favProp = soGm.FindProperty("settings.favourite");
                        if (favProp != null)
                        {
                            favProp.objectReferenceValue = targetDesc;
                            soGm.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(gm);
                        }
                    }
                }
                EditorPrefs.SetBool("VrcRadialStudio_WasHostSelected_v1", true);
            }
            AssetDatabase.SaveAssets();
            EditorApplication.delayCall += () => { EditorApplication.isPlaying = true; };
        }

        public static void DisposeEditor()
        {
            if (cachedGmEditor != null)
            {
                UnityEngine.Object.DestroyImmediate(cachedGmEditor);
                cachedGmEditor = null;
            }
            cachedGmTarget = null;
        }

        public static void DrawEmbeddedPlayPanel(Func<string, string, string, string> loc, Action repaint)
        {
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            // Шапка с указанием авторства BlackStartx (MIT License)
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label(
                loc("Live Test via Gesture Manager (by BlackStartx • MIT License)",
                    "Живой тест через Gesture Manager (автор: BlackStartx • MIT License)",
                    "Gesture Manager でテスト中 (作: BlackStartx • MIT License)"),
                EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("GitHub (MIT)", EditorStyles.miniButton, GUILayout.Width(86)))
                Application.OpenURL(RepoUrl);
            EditorGUILayout.EndHorizontal();

            if (installInProgress)
            {
                DrawInstallProgressBox(loc);
                EditorGUILayout.EndVertical();
                return;
            }

            if (!IsInstalled)
            {
                GUILayout.Space(24);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(
                    loc("Gesture Manager is not installed", "Gesture Manager не установлен", "Gesture Manager が未導入です"),
                    EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    loc("Avatar testing in Play Mode uses the official Gesture Manager by BlackStartx (MIT License). Exit Play Mode and click below to install it automatically.",
                        "Для тестирования аватара в Play Mode используется официальный Gesture Manager (автор: BlackStartx, лицензия MIT). Выйди из Play Mode и нажми кнопку ниже для автоматической установки.",
                        "Play Mode でのテストには公式の Gesture Manager（BlackStartx / MIT License）を使用します。"),
                    EditorStyles.wordWrappedLabel);
                GUILayout.Space(8);
                EditorGUILayout.BeginHorizontal();
                GUI.backgroundColor = new Color(0.38f, 0.84f, 0.58f);
                if (GUILayout.Button(loc("Install Gesture Manager Automatically", "Установить Gesture Manager автоматически", "自動インストール"), GUILayout.Height(28)))
                {
                    if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
                    StartAutoInstall();
                }
                GUI.backgroundColor = Color.white;
                if (GUILayout.Button("GitHub", GUILayout.Width(80), GUILayout.Height(28)))
                    Application.OpenURL(RepoUrl);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndVertical();
                return;
            }

            var gmComp = FindGestureManagerInScene();
            if (gmComp == null)
            {
                gmComp = EnsureGestureManagerInScene();
            }

            if (gmComp == null)
            {
                EditorGUILayout.HelpBox(
                    loc("Could not find or create GestureManager in the scene.", "Не удалось найти или создать GestureManager на сцене.", "GestureManager を作成できませんでした。"),
                    MessageType.Warning);
                EditorGUILayout.EndVertical();
                return;
            }

            if (cachedGmEditor == null || cachedGmTarget != gmComp)
            {
                DisposeEditor();
                cachedGmTarget = gmComp;
                cachedGmEditor = UnityEditor.Editor.CreateEditor(gmComp);
            }

            gmScrollPos = EditorGUILayout.BeginScrollView(gmScrollPos, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (cachedGmEditor != null)
            {
                try
                {
                    cachedGmEditor.OnInspectorGUI();
                }
                catch (ExitGUIException) { throw; }
                catch (Exception ex)
                {
                    EditorGUILayout.HelpBox($"Gesture Manager UI: {ex.Message}", MessageType.Info);
                }
            }
            EditorGUILayout.EndScrollView();

            if (repaint != null) repaint();
            EditorGUILayout.EndVertical();
        }

        public static void DrawInstallProgressBannerIfActive(Func<string, string, string, string> loc)
        {
            if (!installInProgress) return;
            DrawInstallProgressBox(loc);
        }

        private static void DrawInstallProgressBox(Func<string, string, string, string> loc)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(
                loc("Installing Gesture Manager (BlackStartx • MIT)...", "Установка Gesture Manager (BlackStartx • MIT)...", "Gesture Manager をインストール中..."),
                EditorStyles.boldLabel);
            Rect r = EditorGUILayout.GetControlRect(false, 16f);
            EditorGUI.ProgressBar(r, installProgress01, string.IsNullOrEmpty(installStatusMessage) ? $"{Mathf.RoundToInt(installProgress01 * 100f)}%" : installStatusMessage);
            EditorGUILayout.EndVertical();
        }

        public static void StartAutoInstall()
        {
            if (installInProgress) return;
            installInProgress = true;
            installProgress01 = 0.05f;
            installStatusMessage = "Downloading Gesture Manager 3.9.9 (MIT)...";

            activeDownload = UnityWebRequest.Get(OfficialReleaseZipUrl);
            activeDownload.SendWebRequest();
            EditorApplication.update += PollDownloadAndExtract;
        }

        private static void PollDownloadAndExtract()
        {
            if (activeDownload == null)
            {
                installInProgress = false;
                EditorApplication.update -= PollDownloadAndExtract;
                return;
            }

            installProgress01 = Mathf.Clamp(activeDownload.downloadProgress * 0.85f, 0.05f, 0.85f);

            if (!activeDownload.isDone) return;
            EditorApplication.update -= PollDownloadAndExtract;

            try
            {
                bool failed = activeDownload.result != UnityWebRequest.Result.Success;
                if (failed)
                {
                    RadialLoc.LogError(
                        $"Gesture Manager download failed: {activeDownload.error}",
                        $"Ошибка загрузки Gesture Manager: {activeDownload.error}",
                        $"Gesture Manager のダウンロードに失敗しました: {activeDownload.error}");
                    EditorUtility.DisplayDialog(
                        RadialLoc.Pick("Gesture Manager Install", "Установка Gesture Manager", "Gesture Manager インストール"),
                        RadialLoc.Pick(
                            $"Could not download Gesture Manager automatically ({activeDownload.error}).\nPlease install it via VRChat Creator Companion (VCC) or GitHub.",
                            $"Не удалось автоматически скачать Gesture Manager ({activeDownload.error}).\nУстановите его через VRChat Creator Companion (VCC) или GitHub.",
                            $"Gesture Manager を自動ダウンロードできませんでした（{activeDownload.error}）。\nVRChat Creator Companion (VCC) または GitHub からインストールしてください。"),
                        "OK");
                    return;
                }

                byte[] zipBytes = activeDownload.downloadHandler.data;
                if (zipBytes == null || zipBytes.Length < 1024)
                {
                    RadialLoc.LogError(
                        "Downloaded Gesture Manager archive is empty.",
                        "Скачанный архив Gesture Manager пуст.",
                        "ダウンロードした Gesture Manager のアーカイブが空です。");
                    return;
                }

                installStatusMessage = "Extracting to Packages/...";
                installProgress01 = 0.90f;

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string targetDir = Path.Combine(projectRoot, "Packages", PackageFolderName);
                string tempZip = Path.Combine(Path.GetTempPath(), $"vrc_gm_{Guid.NewGuid():N}.zip");

                File.WriteAllBytes(tempZip, zipBytes);
                try
                {
                    if (Directory.Exists(targetDir))
                        Directory.Delete(targetDir, true);
                    Directory.CreateDirectory(targetDir);
                    ZipFile.ExtractToDirectory(tempZip, targetDir);

                    // Если внутри архива все файлы лежат в одной подпапке, поднимаем их в корень пакета, чтобы Unity увидел package.json
                    if (!File.Exists(Path.Combine(targetDir, "package.json")))
                    {
                        var subDirs = Directory.GetDirectories(targetDir);
                        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "package.json")))
                        {
                            string inner = subDirs[0];
                            foreach (var file in Directory.GetFiles(inner))
                                File.Move(file, Path.Combine(targetDir, Path.GetFileName(file)));
                            foreach (var dir in Directory.GetDirectories(inner))
                                Directory.Move(dir, Path.Combine(targetDir, Path.GetFileName(dir)));
                            Directory.Delete(inner, true);
                        }
                    }
                }
                finally
                {
                    if (File.Exists(tempZip)) File.Delete(tempZip);
                }

                installProgress01 = 1f;
                installStatusMessage = RadialLoc.Pick("Done!", "Готово!", "完了！");
                RadialLoc.Log(
                    "Gesture Manager (BlackStartx, MIT License) installed into Packages/" + PackageFolderName,
                    "Gesture Manager (BlackStartx, лицензия MIT) установлен в Packages/" + PackageFolderName,
                    "Gesture Manager（BlackStartx / MIT License）を Packages/" + PackageFolderName + " にインストールしました。");
                Client.Resolve();
                AssetDatabase.Refresh();
            }
            catch (Exception ex)
            {
                RadialLoc.LogError(
                    $"Gesture Manager install error: {ex.Message}",
                    $"Ошибка установки Gesture Manager: {ex.Message}",
                    $"Gesture Manager のインストールエラー: {ex.Message}");
                EditorUtility.DisplayDialog(
                    RadialLoc.Pick("Gesture Manager Install Error", "Ошибка установки Gesture Manager", "Gesture Manager インストールエラー"),
                    RadialLoc.Pick(
                        ex.Message + "\n\nYou can also install Gesture Manager via VRChat Creator Companion (VCC).",
                        ex.Message + "\n\nВы также можете установить Gesture Manager через VRChat Creator Companion (VCC).",
                        ex.Message + "\n\nVRChat Creator Companion (VCC) からも Gesture Manager をインストールできます。"),
                    "OK");
            }
            finally
            {
                activeDownload.Dispose();
                activeDownload = null;
                installInProgress = false;
            }
        }
    }
}
#endif
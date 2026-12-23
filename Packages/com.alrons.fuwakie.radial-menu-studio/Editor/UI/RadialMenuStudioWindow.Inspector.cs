#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VrcRadialMenuStudio
{
    public partial class VrcRadialMenuStudioWindow : EditorWindow
    {
        // ==========================================================================================
        // ПРАВАЯ ПАНЕЛЬ: РЕДАКТОР СУЩЕСТВУЮЩИХ И НОВЫХ КНОПОК
        // ==========================================================================================
        private void DrawRightInspector()
        {
            float prevLW = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(rightPanelWidth * 0.35f, 115f, 185f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(rightPanelWidth), GUILayout.ExpandHeight(true));

            var node = SelectedNode;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"#{selectedChildIndex + 1} • {RadialRichTextUtility.Shorten(node.title, 24)}", EditorStyles.boldLabel);
            if (node.isExistingVrc) GUILayout.Label($"[{node.nativeSourceTag}]", EditorStyles.miniBoldLabel, GUILayout.Width(82));
            EditorGUILayout.EndHorizontal();


            inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll);

            if (node.slotKind == RadialSlotKind.ExistingVrcControl)
            {
                DrawExistingControlInspector(node);
            }
            else
            {
                DrawNewSlotInspector(node);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
            EditorGUIUtility.labelWidth = prevLW;
        }

        private void DrawExistingControlInspector(RadialMenuNode node)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(L("Edit VRChat Control", "Редактирование пункта VRChat", "VRChat項目の編集"), EditorStyles.boldLabel);

            GUI.enabled = !EditorApplication.isPlaying;
            EditorGUI.BeginChangeCheck();
            node.title = EditorGUILayout.TextField(L("Name", "Название", "名前"), node.title);
            node.customIcon = (Texture2D)EditorGUILayout.ObjectField(L("Icon", "Иконка", "アイコン"), node.customIcon, typeof(Texture2D), false);

            int normT = node.nativeControlType == 100 ? 101 : node.nativeControlType;
            int curIdx = Math.Max(0, Array.IndexOf(VrcControlTypeCodes, normT));
            int newIdx = EditorGUILayout.Popup(L("Type", "Тип", "タイプ"), curIdx, VrcControlTypeNames);
            if (newIdx != curIdx) node.nativeControlType = VrcControlTypeCodes[newIdx];

            bool isSubP = node.nativeControlType == 203 || node.nativeControlType == 201 || node.nativeControlType == 202;
            string curP = isSubP ? node.nativeSubParamName : node.nativeParamName;
            EditorGUILayout.BeginHorizontal();
            string edP = EditorGUILayout.TextField(L("Parameter", "Параметр", "パラメータ"), curP ?? string.Empty);
            if (edP != curP)
            {
                if (isSubP) node.nativeSubParamName = edP; else node.nativeParamName = edP;
                node.existingMetaScanned = false;
            }
            if (avatarParams.Count > 0 && GUILayout.Button("▾", GUILayout.Width(22)))
            {
                var gm = new GenericMenu();
                gm.AddItem(new GUIContent(L("(None)", "(Нет)", "(なし)")), string.IsNullOrEmpty(curP), () =>
                {
                    if (isSubP) node.nativeSubParamName = string.Empty; else node.nativeParamName = string.Empty;
                });
                foreach (var ap in avatarParams)
                {
                    string cap = ap.name;
                    gm.AddItem(new GUIContent($"{ap.name} [{ap.valueType}]"), curP == cap, () =>
                    {
                        if (isSubP) node.nativeSubParamName = cap; else node.nativeParamName = cap;
                        node.existingMetaScanned = false;
                    });
                }
                gm.ShowAsContext();
            }
            EditorGUILayout.EndHorizontal();

            if (node.nativeControlType == 101 || node.nativeControlType == 102)
                node.nativeControlValue = EditorGUILayout.FloatField(L("Value", "Значение", "値"), node.nativeControlValue);
            else if (node.nativeControlType == 103)
                node.nativeSubMenuAsset = (ScriptableObject)EditorGUILayout.ObjectField(L("SubMenu Asset", "Файл SubMenu", "サブメニュー"), node.nativeSubMenuAsset, typeof(ScriptableObject), false);
            if (EditorGUI.EndChangeCheck()) node.isSaved = false;
            GUI.enabled = true;

            if (node.nativeControlType == 103)
            {
                EditorGUILayout.Space(4);
                GUI.backgroundColor = new Color(0.45f, 0.80f, 0.96f);
                if (GUILayout.Button(L("📂 Open SubMenu", "📂 Открыть подменю", "📂 サブメニューを開く"), GUILayout.Height(26)))
                {
                    node.EnsureChildren();
                    navStack.Add(node);
                    selectedChildIndex = 0;
                }
                GUI.backgroundColor = Color.white;
            }

            EditorGUILayout.EndVertical();

            if (node.nativeControlType != 103)
            {
                if (!node.existingMetaScanned)
                {
                    node.existingMetaScanned = true;
                    VrcRadialMenuBuilder.ScanExistingNodeFxMetadata(avatarRoot, outputBaseFolder, node);
                }

                // Блок объектов: родные объекты из FX аватара + возможность докинуть свои объекты к этой кнопке!
                EditorGUILayout.Space(8);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(L("Objects on This Button", "Объекты на этой кнопке", "このボタンのオブジェクト"), EditorStyles.boldLabel);
                var existingPreviewObjs = new List<GameObject>();
                if (node.nativeLinkedObjects != null) existingPreviewObjs.AddRange(node.nativeLinkedObjects.Where(g => g != null && (node.disabledNativeObjects == null || !node.disabledNativeObjects.Contains(g))));
                if (node.targetObjects != null) existingPreviewObjs.AddRange(node.targetObjects.Where(g => g != null));
                DrawScenePreviewToggleButton(existingPreviewObjs);
                EditorGUILayout.EndHorizontal();

                if (node.disabledNativeObjects == null) node.disabledNativeObjects = new List<GameObject>();
                if (node.nativeLinkedObjects != null && node.nativeLinkedObjects.Count > 0)
                {
                    var activeNatives = node.nativeLinkedObjects.Where(g => g != null && !node.disabledNativeObjects.Contains(g)).ToList();
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(L($"Native FX objects ({activeNatives.Count}):", $"Родные объекты из FX ({activeNatives.Count}):", $"元のFXオブジェクト ({activeNatives.Count}):"), EditorStyles.miniLabel);
                    if (node.disabledNativeObjects.Count > 0)
                    {
                        GUI.backgroundColor = new Color(0.95f, 0.80f, 0.45f);
                        if (GUILayout.Button(L($"Restore ({node.disabledNativeObjects.Count})", $"Вернуть ({node.disabledNativeObjects.Count})", $"復元 ({node.disabledNativeObjects.Count})"), EditorStyles.miniButton, GUILayout.Width(96)))
                        {
                            node.disabledNativeObjects.Clear();
                            node.isSaved = false;
                        }
                        GUI.backgroundColor = Color.white;
                    }
                    EditorGUILayout.EndHorizontal();

                    GameObject toDisable = null;
                    bool useNativeScroll = activeNatives.Count > 5;
                    if (useNativeScroll)
                        nativeObjScroll = EditorGUILayout.BeginScrollView(nativeObjScroll, GUILayout.MaxHeight(125f));
                    for (int i = 0; i < activeNatives.Count; i++)
                    {
                        var ngo = activeNatives[i];
                        EditorGUILayout.BeginHorizontal();
                        GUILayout.Label($"• {ngo.name}", EditorStyles.miniLabel);
                        if (GUILayout.Button(L("Find", "Найти", "選択"), EditorStyles.miniButton, GUILayout.Width(50)))
                            EditorGUIUtility.PingObject(ngo);
                        GUI.backgroundColor = new Color(0.92f, 0.48f, 0.48f);
                        if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22)))
                            toDisable = ngo;
                        GUI.backgroundColor = Color.white;
                        EditorGUILayout.EndHorizontal();
                    }
                    if (useNativeScroll)
                        EditorGUILayout.EndScrollView();
                    if (toDisable != null)
                    {
                        if (!node.disabledNativeObjects.Contains(toDisable))
                            node.disabledNativeObjects.Add(toDisable);
                        node.isSaved = false;
                    }
                    EditorGUILayout.Space(4);
                }

                EditorGUI.BeginChangeCheck();
                EditorGUILayout.LabelField(
                    L("Extra objects (toggled ON/OFF together with this button, 0 extra bits):",
                      "Доп. объекты (будут включаться вместе с этой кнопкой, 0 доп. бит):",
                      "追加オブジェクト（このボタンと連動してON/OFF）:"),
                    EditorStyles.wordWrappedMiniLabel);
                if (node.targetObjects == null) node.targetObjects = new List<GameObject>();
                int remExtra = -1;
                for (int i = 0; i < node.targetObjects.Count; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    node.targetObjects[i] = (GameObject)EditorGUILayout.ObjectField(node.targetObjects[i], typeof(GameObject), true);
                    if (GUILayout.Button("×", GUILayout.Width(22))) remExtra = i;
                    EditorGUILayout.EndHorizontal();
                }
                if (remExtra >= 0) { node.targetObjects.RemoveAt(remExtra); node.isSaved = false; }
                if (GUILayout.Button(L("+ Add Object", "+ Добавить объект", "+ オブジェクト追加"), GUILayout.Height(20)))
                {
                    node.targetObjects.Add(null);
                    node.isSaved = false;
                }
                EditorGUILayout.EndVertical();

                bool isFuwakieAvatarDissolve = string.Equals(node.nativeSourceTag, "VRCFury", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(node.nativeParamName, "AvatarDissolve", StringComparison.OrdinalIgnoreCase);

                if (isFuwakieAvatarDissolve && (VrcRadialDissolveBridge.HasFullPoiyomiInstalled || VrcRadialDissolveBridge.HasFullLilToonInstalled))
                {
                    EditorGUILayout.Space(8);
                    DrawFuwakieFullAvatarDissolveEditCard(node);
                }

                // Блок BlendShapes (уже подгружены из VRCAvatarDescriptor + MA + VRCFury!)
                EditorGUILayout.Space(8);
                DrawBlendShapesCard(node);

                // Блок «Скрывать пока надето» (работает и на существующих кнопках аватара!)
                EditorGUILayout.Space(8);
                DrawHideOthersCard(node);

                // Блок «Включать вместе с этим»
                EditorGUILayout.Space(8);
                DrawEnableWhileActiveCard(node);

                if (EditorGUI.EndChangeCheck()) node.isSaved = false;

                // Блок связанных PhysBones
                if (node.linkedPhysBones != null && node.linkedPhysBones.Count > 0)
                {
                    EditorGUILayout.Space(8);
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField(L($"🦴 Linked PhysBones ({node.linkedPhysBones.Count})", $"🦴 Связанные PhysBones ({node.linkedPhysBones.Count})", $"🦴 関連PhysBone ({node.linkedPhysBones.Count})"), EditorStyles.boldLabel);
                    foreach (var pb in node.linkedPhysBones)
                    {
                        if (pb.physBoneObject == null) continue;
                        EditorGUILayout.BeginHorizontal();
                        string pTag = string.IsNullOrEmpty(pb.parameterName) ? pb.relation : $"{pb.relation} • {pb.parameterName}";
                        GUILayout.Label($"• {pb.physBoneObject.name} ({pTag})", EditorStyles.miniLabel);
                        if (GUILayout.Button(L("Find", "Найти", "選択"), EditorStyles.miniButton, GUILayout.Width(50)))
                            EditorGUIUtility.PingObject(pb.physBoneObject);
                        EditorGUILayout.EndHorizontal();
                    }
                    EditorGUILayout.EndVertical();
                }
            }

            if (node.nativeSourceMenuAsset != null && node.nativeControlIndex >= 0 && !EditorApplication.isPlaying)
            {
                EditorGUILayout.Space(10);
                EditorGUILayout.BeginHorizontal();
                GUI.backgroundColor = node.isSaved ? new Color(0.32f, 0.64f, 0.96f) : new Color(0.38f, 0.84f, 0.58f);
                string saveLbl = node.isSaved ? L("Saved", "Сохранено", "保存済み") : L("Save", "Сохранить", "保存");
                if (GUILayout.Button(saveLbl, GUILayout.Height(28)))
                {
                    SaveNativeControlToAsset(node);
                    bool hasFxEdits = (node.blendShapeRules != null && node.blendShapeRules.Count > 0)
                        || (node.targetObjects != null && node.targetObjects.Any(g => g != null))
                        || (node.disabledNativeObjects != null && node.disabledNativeObjects.Any(g => g != null))
                        || ResolveHiddenObjects(node).Count > 0;
                    if (hasFxEdits)
                        ExecuteBuild(keepSelection: true);
                    node.isSaved = true;
                }
                GUI.backgroundColor = Color.white;
                if (GUILayout.Button(L("File", "Файл", "表示"), GUILayout.Width(58), GUILayout.Height(28)))
                    EditorGUIUtility.PingObject(node.nativeSourceMenuAsset);
                GUI.backgroundColor = new Color(0.90f, 0.42f, 0.42f);
                if (GUILayout.Button(L("Delete", "Удалить", "削除"), GUILayout.Width(86), GUILayout.Height(28)))
                    DeleteNativeControlFromAsset(node);
                GUI.backgroundColor = Color.white;
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawFuwakieFullAvatarDissolveEditCard(RadialMenuNode node)
        {
            var avFamily = VrcRadialDissolveBridge.DetectShaderFamily(
                node.nativeLinkedObjects != null && node.nativeLinkedObjects.Count > 0
                    ? node.nativeLinkedObjects
                    : new List<GameObject> { avatarRoot });
            if (!VrcRadialDissolveBridge.IsFullInstalledFor(avFamily))
                avFamily = VrcRadialDissolveBridge.HasFullPoiyomiInstalled ? RadialShaderFamily.Poiyomi : RadialShaderFamily.LilToon;

            string shaderLabel = avFamily == RadialShaderFamily.LilToon ? "lilToon" : "Poiyomi";

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(
                L($"✨ AvatarDissolve Editor (Fuwakie {shaderLabel})",
                  $"✨ Редактирование AvatarDissolve (Fuwakie {shaderLabel})",
                  $"✨ AvatarDissolve 編集 (Fuwakie {shaderLabel})"),
                EditorStyles.boldLabel);

            EditorGUILayout.LabelField(
                L("Clicking × in 'Native FX objects' above excludes that mesh from AvatarDissolve (it stays visible). Pick a style and click Rebuild:",
                  "Кнопка × в списке «Родные объекты из FX» выше исключает меш из растворения аватара (он останется видимым). Выбери стиль и нажми «Пересобрать»:",
                  "上のリストの×でメッシュをディゾルブ対象から除外できます。スタイルを選んで再生成を押してください:"),
                EditorStyles.wordWrappedMiniLabel);

            var presets = VrcRadialDissolveBridge.GetAvailablePresets(avFamily, true);
            string[] presetNames = presets.Select(p => p.presetName).ToArray();
            int selIdx = presets.FindIndex(p => string.Equals(p.presetId, node.dissolvePresetId, StringComparison.OrdinalIgnoreCase));
            if (selIdx < 0) selIdx = 0;

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(L("Style", "Стиль", "スタイル"), GUILayout.Width(58));
            int nextPresetIdx = EditorGUILayout.Popup(selIdx, presetNames);
            if (nextPresetIdx != selIdx && nextPresetIdx >= 0 && nextPresetIdx < presets.Count)
            {
                node.dissolvePresetId = presets[nextPresetIdx].presetId;
                node.dissolveEnableParticles = presets[nextPresetIdx].enableParticles;
                node.dissolveEnableLaser = presets[nextPresetIdx].enableLaser;
            }
            bool prevChanged = GUI.changed;
            if (GUILayout.Button(new GUIContent("↻", L("Refresh custom presets", "Обновить стили", "更新")), EditorStyles.miniButton, GUILayout.Width(24)))
                VrcRadialDissolveBridge.InvalidatePresetCache();
            GUI.changed = prevChanged;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            node.dissolveEnableParticles = EditorGUILayout.ToggleLeft(L("✨ Particles", "✨ Частицы", "✨ パーティクル"), node.dissolveEnableParticles, GUILayout.Width(104));
            node.dissolveEnableLaser = EditorGUILayout.ToggleLeft(L("⚡ 3D Laser", "⚡ 3D-лазер", "⚡ 3Dレーザー"), node.dissolveEnableLaser, GUILayout.Width(104));
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            int exclCnt = node.disabledNativeObjects != null ? node.disabledNativeObjects.Count(g => g != null) : 0;
            if (exclCnt > 0)
            {
                EditorGUILayout.LabelField(
                    L($"Excluded from AvatarDissolve: {exclCnt} object(s)",
                      $"Исключено из растворения аватара: {exclCnt} шт.",
                      $"除外対象: {exclCnt} 件"),
                    EditorStyles.miniBoldLabel);
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !EditorApplication.isPlaying && avatarRoot != null;
            GUI.backgroundColor = new Color(0.32f, 0.80f, 0.56f);
            if (GUILayout.Button(L("⚡ Rebuild AvatarDissolve", "⚡ Пересобрать AvatarDissolve", "⚡ AvatarDissolveを再生成"), GUILayout.Height(25)))
            {
                var spec = VrcRadialDissolveBridge.ResolvePreset(node.dissolvePresetId, avFamily, true, node.dissolveEnableParticles, node.dissolveEnableLaser);
                var exclList = node.disabledNativeObjects != null
                    ? node.disabledNativeObjects.Where(g => g != null).Distinct().ToList()
                    : new List<GameObject>();
                bool ok = VrcRadialDissolveBridge.TryRebuildExternalFullAvatarDissolve(avatarRoot, avFamily, exclList, spec);
                if (ok)
                {
                    node.existingMetaScanned = false;
                    node.isSaved = true;
                    ShowNotification(new GUIContent(L("AvatarDissolve rebuilt!", "AvatarDissolve пересобран!", "AvatarDissolveを再生成しました！")));
                    RepaintAllStudioViews();
                }
            }
            bool prevChangedFullBtn = GUI.changed;
            GUI.backgroundColor = new Color(0.45f, 0.80f, 0.96f);
            if (GUILayout.Button(L("⚙ Full Window", "⚙ Окно", "⚙ 詳細"), GUILayout.Width(76), GUILayout.Height(25)))
            {
                VrcRadialDissolveBridge.OpenFullAvatarDissolveWindow(avFamily);
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
            GUI.changed = prevChangedFullBtn;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private void DrawNewSlotInspector(RadialMenuNode node)
        {
            string[] tabs = { L("Empty", "Пусто", "空"), L("Item / Outfit", "Вещь / Наряд", "衣装・小物"), L("BlendShape", "BlendShape", "BS"), L("SubMenu", "Папка", "フォルダ") };
            int curTab = (int)node.slotKind;
            int newTab = GUILayout.Toolbar(Mathf.Clamp(curTab, 0, 3), tabs, GUILayout.Height(22));
            if (newTab != curTab)
            {
                RestoreBlendShapePreviews();
                node.slotKind = (RadialSlotKind)newTab;
                if (node.slotKind == RadialSlotKind.SubMenu)
                {
                    node.EnsureChildren();
                    if (string.IsNullOrEmpty(node.title) || node.title.StartsWith("Slot ") || node.title == "Empty") node.title = "Folder";
                }
                else if (node.slotKind == RadialSlotKind.BlendShapeSlider)
                {
                    if (string.IsNullOrEmpty(node.title) || node.title.StartsWith("Slot ") || node.title == "Empty") node.title = "Body Shape";
                    node.radialControlMode = RadialBlendShapeControlMode.ToggleButton;
                    node.radialMinValue = 0f;
                    node.radialMaxValue = 100f;
                    if (node.radialBlendShapeRenderer == null && avatarBlendShapeRenderers.Count > 0)
                        node.radialBlendShapeRenderer = avatarBlendShapeRenderers[0];
                }
            }

            EditorGUILayout.Space(5);
            if (node.slotKind == RadialSlotKind.Empty)
            {
                EditorGUILayout.HelpBox(
                    L("Drag any clothing/accessory GameObject from Hierarchy onto the wheel, or choose a slot type above.",
                      "Перетащи любую вещь/одежду из Hierarchy прямо на сектор колеса, или выбери тип выше.",
                      "Hierarchyから衣装をドラッグするか、上のタイプを選択してください。"),
                    MessageType.Info);
                return;
            }

            EditorGUI.BeginChangeCheck();
            node.title = EditorGUILayout.TextField(L("Menu Name", "Имя в меню", "メニュー名"), node.title);
            node.customIcon = (Texture2D)EditorGUILayout.ObjectField(L("Icon", "Иконка", "アイコン"), node.customIcon, typeof(Texture2D), false);

            if (node.slotKind == RadialSlotKind.SubMenu)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField(L("Folder Type", "Тип папки", "フォルダ種別"), EditorStyles.boldLabel);
                string[] modeTabs = { L("Clothing Menu", "Меню одежды", "衣類メニュー"), L("Outfits Menu", "Меню нарядов", "衣装セット") };
                int curMode = (int)node.folderMode;
                int newMode = GUILayout.Toolbar(curMode, modeTabs, GUILayout.Height(24));
                if (newMode != curMode)
                {
                    node.folderMode = (RadialFolderMode)newMode;
                    node.isSaved = false;
                }

                EditorGUILayout.HelpBox(
                    node.folderMode == RadialFolderMode.Outfits
                        ? L("Outfits Menu: selecting any outfit automatically turns off the other outfits in this folder (1 shared Int parameter).",
                            "Меню нарядов: выбор нового наряда автоматически снимает предыдущий наряд в этой папке (1 общий Int-параметр).",
                            "衣装セット: 新しい衣装を選ぶと、このフォルダ内の他の衣装が自動で切り替わります（Intパラメータ1つ）。")
                        : L("Clothing Menu: each item toggles independently, with «Hide While Active» and cyclic A↔B swap support.",
                            "Меню одежды: каждая вещь включается отдельно, есть «Скрывать пока надето» и цикличная смена A↔B.",
                            "衣類メニュー: 各アイテムを個別にON/OFFでき、「着用中に隠す」や相互切替に対応します。"),
                    MessageType.Info);

                if (node.folderMode == RadialFolderMode.Outfits)
                {
                    EditorGUILayout.Space(6);
                    DrawTransitionModeCard(node, isOutfitFolder: true);
                }

                EditorGUILayout.Space(6);
                bool prevSubChanged = GUI.changed;
                if (GUILayout.Button(L("📂 Open SubMenu", "📂 Открыть подменю", "📂 サブメニューを開く"), GUILayout.Height(28)))
                {
                    node.EnsureChildren();
                    navStack.Add(node);
                    selectedChildIndex = 0;
                }
                GUI.changed = prevSubChanged;
                if (EditorGUI.EndChangeCheck()) node.isSaved = false;
                EditorGUILayout.Space(8);
                DrawPerItemSaveAndClearRow(node);
                return;
            }

            if (node.slotKind == RadialSlotKind.BlendShapeSlider)
            {
                DrawBlendShapeSliderEditor(node);
                if (EditorGUI.EndChangeCheck()) node.isSaved = false;
                return;
            }

            // Вещь / Наряд
            EditorGUILayout.Space(3);
            bool prevSpawn = node.defaultActiveAtSpawn;
            bool prevFallback = node.isDefaultFallbackInFolder;
            EditorGUILayout.BeginHorizontal();
            node.defaultActiveAtSpawn = EditorGUILayout.ToggleLeft(
                new GUIContent(
                    L("Active at Spawn", "Включено при спавне", "初期ON"),
                    L("Item is enabled when avatar spawns.", "Предмет надет сразу при спавне аватара.", "アバターロード時にONにします。")),
                node.defaultActiveAtSpawn,
                GUILayout.MinWidth(120));
            node.isDefaultFallbackInFolder = EditorGUILayout.ToggleLeft(
                new GUIContent(
                    L("Default (if all OFF)", "По умолчанию", "デフォルト(全OFF時)"),
                    L("Automatically turns ON when all other items in this folder are turned OFF. Cannot be removed until another item in the folder is enabled.",
                      "Автоматически включается, если все остальные предметы в этой папке выключены. Нельзя снять, пока не включён другой предмет в папке.",
                      "フォルダ内の他アイテムがすべてOFFの時に自動でONになります。別のアイテムをONにするまで外せません。")),
                node.isDefaultFallbackInFolder,
                GUILayout.MinWidth(115));
            EditorGUILayout.EndHorizontal();

            if (node.defaultActiveAtSpawn && !prevSpawn)
            {
                EnforceExclusiveDefaultSpawn(node);
            }
            if (node.isDefaultFallbackInFolder && !prevFallback)
            {
                EnforceExclusiveDefaultFallback(node);
                node.isSaved = false;
            }
            else if (node.isDefaultFallbackInFolder != prevFallback)
            {
                node.isSaved = false;
            }
            if (node.isDefaultFallbackInFolder)
            {
                EditorGUILayout.LabelField(
                    L("↳ Always ON when all other items in this folder are OFF.",
                      "↳ Включится сам, если снять всё остальное в папке (нельзя снять без замены).",
                      "↳ 他の全項目がOFFになると自動でONになります。"),
                    EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.Space(4);
                DrawDefaultIgnoreCard(node);
            }

            EditorGUILayout.Space(5);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(L("Target Objects", "Объекты в этом слоте", "対象オブジェクト"), EditorStyles.boldLabel);
            DrawScenePreviewToggleButton(node.targetObjects);
            EditorGUILayout.EndHorizontal();
            if (node.targetObjects == null) node.targetObjects = new List<GameObject>();
            node.SyncTargetObjectStatesLength();
            bool parentIsOutfitFolder = CurrentFolder != null && CurrentFolder.folderMode == RadialFolderMode.Outfits;
            int remObj = -1;
            string[] onOffLabels = { "OFF", "ON" };
            for (int i = 0; i < node.targetObjects.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                var nextGo = (GameObject)EditorGUILayout.ObjectField(node.targetObjects[i], typeof(GameObject), true);
                if (nextGo != node.targetObjects[i])
                {
                    node.targetObjects[i] = nextGo;
                    node.isSaved = false;
                }
                if (parentIsOutfitFolder)
                {
                    if (!node.targetObjectStates[i])
                    {
                        node.targetObjectStates[i] = true;
                        node.isSaved = false;
                    }
                }
                else
                {
                    int curState = node.targetObjectStates[i] ? 1 : 0;
                    int nextState = EditorGUILayout.Popup(curState, onOffLabels, GUILayout.Width(50));
                    if (nextState != curState)
                    {
                        node.targetObjectStates[i] = nextState == 1;
                        node.isSaved = false;
                    }
                }
                if (GUILayout.Button("×", GUILayout.Width(22))) remObj = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remObj >= 0)
            {
                node.targetObjects.RemoveAt(remObj);
                if (remObj < node.targetObjectStates.Count)
                    node.targetObjectStates.RemoveAt(remObj);
                node.isSaved = false;
            }
            if (GUILayout.Button(L("+ Add Object", "+ Добавить объект", "+ オブジェクト追加"), GUILayout.Height(20)))
            {
                node.targetObjects.Add(null);
                node.targetObjectStates.Add(true);
                node.isSaved = false;
            }

            if (avatarRoot != null && node.targetObjects.Any(g => g != null && (g == avatarRoot || !g.transform.IsChildOf(avatarRoot.transform))))
            {
                EditorGUILayout.HelpBox(
                    L("One or more objects do not belong to this avatar's Scene Hierarchy (or a Project prefab was dropped instead of a scene object) — those objects will be skipped during build.",
                      "Один или несколько объектов не находятся в иерархии этого аватара на сцене (возможно, перетащен префаб из Project вместо объекта из Hierarchy) — они не будут переключаться при сборке.",
                      "アバター階層外のオブジェクトが含まれています（ProjectのプレハブではなくHierarchy上のオブジェクトを指定してください）。"),
                    MessageType.Error);
            }

            if (!parentIsOutfitFolder)
            {
                bool nextInverse = EditorGUILayout.ToggleLeft(
                    L("Invert Condition (active when toggle is OFF)",
                      "Инвертировать условие (активно при выключенной кнопке)",
                      "条件を反転（トグルOFF時に有効）"),
                    node.inverseCondition);
                if (nextInverse != node.inverseCondition)
                {
                    node.inverseCondition = nextInverse;
                    node.isSaved = false;
                }
            }

            string overlapWarn = FindSharedObjectConflictWarning(node);
            if (!string.IsNullOrEmpty(overlapWarn))
                EditorGUILayout.HelpBox(overlapWarn, MessageType.Warning);

            DrawHiddenChildMeshesRecoveryBanner(node);

            // Режим переключения (в «Меню нарядов» эффект настраивается один раз на самой папке, в слотах его не дублируем!)
            if (!parentIsOutfitFolder)
            {
                EditorGUILayout.Space(6);
                DrawTransitionModeCard(node, isOutfitFolder: false);
            }

            EditorGUILayout.Space(8);
            DrawBlendShapesCard(node);

            EditorGUILayout.Space(8);
            bool inOutfitFolder = CurrentFolder != null && CurrentFolder.folderMode == RadialFolderMode.Outfits;
            if (inOutfitFolder)
            {
                EditorGUILayout.HelpBox(
                    L("Outfits Menu mode: enabling this outfit automatically switches off all other outfits in this folder. The transition effect is configured on the folder itself.",
                      "Режим «Меню нарядов»: включение этого наряда автоматически сменит остальные наряды в этой папке. Эффект переключения настраивается на самой папке.",
                      "衣装セットモード: この衣装をONにすると、同フォルダ内の他の衣装は自動でOFFになります。切替エフェクトはフォルダ本体で設定します。"),
                    MessageType.Info);
            }
            else
            {
                DrawHideOthersCard(node);
            }

            EditorGUILayout.Space(8);
            DrawEnableWhileActiveCard(node);

            EditorGUILayout.Space(8);
            DrawMaterialVariantsCard(node);

            EditorGUILayout.Space(6);
            EditorGUI.indentLevel++;
            bool prevPbFoldChanged = GUI.changed;
            showPhysBoneFoldout = EditorGUILayout.Foldout(showPhysBoneFoldout, L("PhysBone Pull Trigger", "Запуск по PhysBone", "PhysBone トリガー"), true);
            GUI.changed = prevPbFoldChanged;
            EditorGUI.indentLevel--;
            if (showPhysBoneFoldout)
            {
                EditorGUI.indentLevel++;
                node.enablePhysBoneTrigger = EditorGUILayout.ToggleLeft(L("Enable PhysBone Trigger", "Включить запуск по PhysBone", "有効化"), node.enablePhysBoneTrigger);
                if (node.enablePhysBoneTrigger)
                {
                    EditorGUI.BeginChangeCheck();
                    var pbGo = (GameObject)EditorGUILayout.ObjectField(L("Drop PhysBone Object", "Перетащи объект PhysBone", "PhysBoneオブジェクト"), node.physBoneTargetObject, typeof(GameObject), true);
                    if (EditorGUI.EndChangeCheck())
                    {
                        node.physBoneTargetObject = pbGo;
                        string det = VrcRadialMenuBuilder.TryReadPhysBoneParameter(pbGo);
                        if (!string.IsNullOrEmpty(det)) node.physBoneParameter = det;
                    }
                    node.physBoneParameter = EditorGUILayout.TextField(L("PB Parameter", "Параметр PB", "PBパラメータ"), node.physBoneParameter);
                    if (node.HasMaterialVariants)
                    {
                        EditorGUILayout.HelpBox(
                            L($"Each pull cycles sequentially: OFF → #0 Base → #{node.materialVariants.Count} → OFF (same rules as the Radial Dial).",
                              $"Каждое натяжение переключает расцветки по кругу: ВЫКЛ → #0 Базовый → #{node.materialVariants.Count} → ВЫКЛ (с учётом всех правил кругляшка).",
                              $"引っ張るたびに順番に切替わります: OFF → #0 ベース → #{node.materialVariants.Count} → OFF。"),
                            MessageType.Info);
                    }
                }
                EditorGUI.indentLevel--;
            }

            if (EditorGUI.EndChangeCheck()) node.isSaved = false;
            EditorGUILayout.Space(10);
            DrawPerItemSaveAndClearRow(node);
        }

        private void EnforceExclusiveDefaultSpawn(RadialMenuNode turnedOnNode)
        {
            if (turnedOnNode == null || rootMenu == null) return;

            bool IsLinkedEnablePair(RadialMenuNode a, RadialMenuNode b)
            {
                if (a == null || b == null || a == b) return false;
                var lA = new List<RadialMenuNode>();
                VrcRadialMenuBuilder.CollectEnableWhileActiveTargets(rootMenu, a, lA, null);
                if (lA.Contains(b)) return true;
                var lB = new List<RadialMenuNode>();
                VrcRadialMenuBuilder.CollectEnableWhileActiveTargets(rootMenu, b, lB, null);
                return lB.Contains(a);
            }

            // 1. Внутри папки «Меню нарядов» при спавне может быть включён только 1 наряд
            if (CurrentFolder != null && CurrentFolder.folderMode == RadialFolderMode.Outfits && CurrentFolder.children != null)
            {
                foreach (var sib in CurrentFolder.children)
                {
                    if (sib != null && sib != turnedOnNode && sib.defaultActiveAtSpawn && !IsLinkedEnablePair(turnedOnNode, sib))
                        sib.defaultActiveAtSpawn = false;
                }
            }

            // 2. Во взаимоисключающей паре A <-> B («Скрывать пока надето») при спавне может быть активен только 1 предмет
            var allItems = new List<RadialMenuNode>();
            CollectStudioItemsRecursive(rootMenu, allItems);
            var myHidden = ResolveHiddenObjects(turnedOnNode);
            foreach (var other in allItems)
            {
                if (other == null || other == turnedOnNode || !other.defaultActiveAtSpawn) continue;
                if (IsLinkedEnablePair(turnedOnNode, other)) continue;
                var otherHidden = ResolveHiddenObjects(other);
                bool aHidesB = (turnedOnNode.hideWhileActiveMenuNodes != null && turnedOnNode.hideWhileActiveMenuNodes.Contains(other))
                    || (other.targetObjects != null && other.targetObjects.Any(g => g != null && myHidden.Contains(g)));
                bool bHidesA = (other.hideWhileActiveMenuNodes != null && other.hideWhileActiveMenuNodes.Contains(turnedOnNode))
                    || (turnedOnNode.targetObjects != null && turnedOnNode.targetObjects.Any(g => g != null && otherHidden.Contains(g)));
                bool oneWayDialConflict = (turnedOnNode.HasMaterialVariants || other.HasMaterialVariants) && (aHidesB || bHidesA);
                if ((aHidesB && bHidesA) || oneWayDialConflict)
                    other.defaultActiveAtSpawn = false;
            }
        }

        private void DrawHiddenChildMeshesRecoveryBanner(RadialMenuNode node)
        {
            if (node == null || avatarRoot == null || rootMenu == null || node.targetObjects == null || Application.isPlaying) return;

            var allItems = new List<RadialMenuNode>();
            CollectStudioItemsRecursive(rootMenu, allItems);
            var otherTargetedGos = new HashSet<GameObject>();
            foreach (var other in allItems)
            {
                if (other == null || other == node || other.targetObjects == null) continue;
                foreach (var og in other.targetObjects)
                    if (og != null) otherTargetedGos.Add(og);
            }

            bool IsOwnedByOtherNode(Transform tr)
            {
                Transform walk = tr;
                while (walk != null && walk != avatarRoot.transform)
                {
                    if (otherTargetedGos.Contains(walk.gameObject)) return true;
                    walk = walk.parent;
                }
                return false;
            }

            var toRestoreByOutfit = new List<(GameObject outfitGo, List<Renderer> hiddenRenderers)>();
            foreach (var go in node.targetObjects)
            {
                if (go == null || go == avatarRoot || !go.transform.IsChildOf(avatarRoot.transform)) continue;

                var expectedChildRenderers = new List<Renderer>();
                int visibleCount = 0;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (!VrcRadialMenuBuilder.IsValidVisualRenderer(r)) continue;
                    if (r.gameObject == go) continue;
                    if (IsOwnedByOtherNode(r.transform)) continue;

                    var srcGo = PrefabUtility.GetCorrespondingObjectFromSource(r.gameObject);
                    if (srcGo != null && !srcGo.activeSelf) continue;

                    expectedChildRenderers.Add(r);
                    bool effVisible = r.enabled;
                    if (effVisible)
                    {
                        Transform walk = r.transform;
                        while (walk != null && walk != go.transform)
                        {
                            if (!walk.gameObject.activeSelf) { effVisible = false; break; }
                            walk = walk.parent;
                        }
                    }
                    if (effVisible) visibleCount++;
                }

                if (expectedChildRenderers.Count > 0 && visibleCount == 0)
                    toRestoreByOutfit.Add((go, expectedChildRenderers));
            }

            if (toRestoreByOutfit.Count == 0) return;

            string summary = string.Join(", ", toRestoreByOutfit.Select(x => $"{x.outfitGo.name} ({x.hiddenRenderers.Count})"));
            EditorGUILayout.HelpBox(
                L($"All outfit meshes inside {summary} are currently disabled in Hierarchy (commonly left behind after deleting an external Dissolve setup). Toggling the parent object will leave the avatar naked until they are re-enabled.",
                  $"Все внутренние меши одежды внутри {summary} сейчас выключены в иерархии (часто остаётся после удаления отдельного Dissolve). Включение родителя оставит аватара раздетым, пока эти объекты не включены.",
                  $"{summary} 内の衣装メッシュがすべて Hierarchy 上で無効になっています（単体ディゾルブ削除後に残ることがあります）。再有効化しないと親をONにしても表示されません。"),
                MessageType.Warning);

            GUI.backgroundColor = new Color(0.46f, 0.86f, 0.68f);
            if (GUILayout.Button(
                L("✨ Restore Hidden Outfit Meshes",
                  "✨ Включить скрытые меши одежды",
                  "✨ 非表示の衣装メッシュを復元"),
                GUILayout.Height(24)))
            {
                foreach (var entry in toRestoreByOutfit)
                {
                    foreach (var r in entry.hiddenRenderers)
                    {
                        if (r == null) continue;
                        if (!r.enabled)
                        {
                            Undo.RecordObject(r, "Restore Hidden Outfit Renderer");
                            r.enabled = true;
                            PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                            EditorUtility.SetDirty(r);
                        }
                        Transform walk = r.transform;
                        while (walk != null && walk != entry.outfitGo.transform)
                        {
                            if (!walk.gameObject.activeSelf)
                            {
                                Undo.RecordObject(walk.gameObject, "Restore Hidden Outfit Mesh");
                                walk.gameObject.SetActive(true);
                                PrefabUtility.RecordPrefabInstancePropertyModifications(walk.gameObject);
                            }
                            walk = walk.parent;
                        }
                    }
                }
                SceneView.RepaintAll();
                RepaintAllStudioViews();
            }
            GUI.backgroundColor = Color.white;
        }

        private string FindSharedObjectConflictWarning(RadialMenuNode node)
        {
            if (node == null || node.targetObjects == null || rootMenu == null) return string.Empty;
            var myObjs = node.targetObjects.Where(g => g != null).ToList();
            if (myObjs.Count == 0) return string.Empty;

            var allItems = new List<RadialMenuNode>();
            CollectStudioItemsRecursive(rootMenu, allItems);
            var myHidden = ResolveHiddenObjects(node);

            foreach (var other in allItems)
            {
                if (other == null || other == node || other.targetObjects == null) continue;
                // Если это наряды в одной папке «Меню нарядов» — шарить общую вещь между нарядами абсолютно нормально!
                if (CurrentFolder != null && CurrentFolder.folderMode == RadialFolderMode.Outfits &&
                    CurrentFolder.children != null && CurrentFolder.children.Contains(other))
                    continue;

                var shared = myObjs.FirstOrDefault(g => other.targetObjects.Contains(g));
                if (shared == null) continue;

                // Если это взаимоисключающая пара A <-> B, объединённая в пул, шарить вещь тоже безопасно
                var otherHidden = ResolveHiddenObjects(other);
                bool mutual = ((node.hideWhileActiveMenuNodes != null && node.hideWhileActiveMenuNodes.Contains(other)) || other.targetObjects.Any(g => g != null && myHidden.Contains(g)))
                           && ((other.hideWhileActiveMenuNodes != null && other.hideWhileActiveMenuNodes.Contains(node)) || myObjs.Any(g => g != null && otherHidden.Contains(g)));
                if (mutual) continue;

                return L(
                    $"Object '{shared.name}' is also controlled by '{RadialRichTextUtility.Shorten(other.title, 20)}'. Using both independent buttons at once may conflict.",
                    $"Объект «{shared.name}» уже используется в кнопке «{RadialRichTextUtility.Shorten(other.title, 20)}» — при одновременном включении они могут конфликтовать.",
                    $"「{shared.name}」は「{RadialRichTextUtility.Shorten(other.title, 20)}」でも使用されています。");
            }
            return string.Empty;
        }

        private static void CollectStudioItemsRecursive(RadialMenuNode folder, List<RadialMenuNode> dst)
        {
            if (folder == null || folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (c.slotKind == RadialSlotKind.ItemOrOutfit) dst.Add(c);
                else if (c.IsFolder) CollectStudioItemsRecursive(c, dst);
            }
        }

        private void DrawTransitionModeCard(RadialMenuNode node, bool isOutfitFolder)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(L("Transition Effect", "Эффект переключения", "切替エフェクト"), EditorStyles.boldLabel);

            RadialShaderFamily family = isOutfitFolder
                ? VrcRadialDissolveBridge.DetectFolderShaderFamily(node)
                : VrcRadialDissolveBridge.DetectShaderFamily(node.targetObjects);
            if (family == RadialShaderFamily.Unknown && avatarRoot != null)
                family = VrcRadialDissolveBridge.DetectShaderFamily(new[] { avatarRoot });
            bool fullInstalled = VrcRadialDissolveBridge.IsFullInstalledFor(family);

            string[] tabs = isOutfitFolder
                ? new[] { L("Instant (ON/OFF)", "Мгновенно", "即時"), L("Dissolve (Fuwakie)", "Растворение", "ディゾルブ") }
                : new[] { L("Instant", "Мгновенно", "即時"), L("Dissolve", "Растворение", "ディゾルブ"), L("Custom Clips", "Свои клипы", "カスタム") };

            int curIdx = Mathf.Clamp((int)node.transitionMode, 0, tabs.Length - 1);
            int nextIdx = GUILayout.Toolbar(curIdx, tabs, GUILayout.Height(22));
            if (nextIdx != curIdx)
            {
                node.transitionMode = (RadialTransitionMode)nextIdx;
                if (node.transitionMode == RadialTransitionMode.Dissolve && node.dissolveTier == RadialDissolveTier.Auto)
                    node.dissolveTier = fullInstalled ? RadialDissolveTier.Full : RadialDissolveTier.Lite;
                node.isSaved = false;
            }

            if (node.transitionMode == RadialTransitionMode.Dissolve)
            {
                EditorGUILayout.Space(4);
                string shaderLabel = family == RadialShaderFamily.LilToon ? "lilToon"
                    : (family == RadialShaderFamily.Poiyomi ? "Poiyomi" : L("Auto (lilToon / Poiyomi)", "Авто (lilToon / Poiyomi)", "自動"));

                bool isUsingFull = fullInstalled && node.dissolveTier != RadialDissolveTier.Lite;
                if (fullInstalled)
                {
                    int curTierIdx = isUsingFull ? 1 : 0;
                    string[] tierTabs =
                    {
                        L("Basic Lite (Free)", "Basic Lite (Бесплатная)", "Basic Lite (無料)"),
                        L($"Full Fuwakie ({shaderLabel})", $"Полная Fuwakie ({shaderLabel})", $"Full Fuwakie ({shaderLabel})")
                    };
                    int nextTierIdx = GUILayout.Toolbar(curTierIdx, tierTabs, GUILayout.Height(19));
                    if (nextTierIdx != curTierIdx)
                    {
                        node.dissolveTier = nextTierIdx == 1 ? RadialDissolveTier.Full : RadialDissolveTier.Lite;
                        node.isSaved = false;
                    }
                    EditorGUILayout.Space(3);
                    isUsingFull = node.dissolveTier != RadialDissolveTier.Lite;
                }

                if (isUsingFull)
                {
                    var presets = VrcRadialDissolveBridge.GetAvailablePresets(family, true);
                    string[] presetNames = presets.Select(p => p.presetName).ToArray();
                    int selIdx = presets.FindIndex(p => string.Equals(p.presetId, node.dissolvePresetId, StringComparison.OrdinalIgnoreCase));
                    if (selIdx < 0) selIdx = 0;

                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.LabelField(L("Dissolve Style", "Стиль растворения", "ディゾルブスタイル"), GUILayout.Width(122));
                    int nextPresetIdx = EditorGUILayout.Popup(selIdx, presetNames);
                    if (nextPresetIdx != selIdx && nextPresetIdx >= 0 && nextPresetIdx < presets.Count)
                    {
                        node.dissolvePresetId = presets[nextPresetIdx].presetId;
                        node.dissolveEnableParticles = presets[nextPresetIdx].enableParticles;
                        node.dissolveEnableLaser = presets[nextPresetIdx].enableLaser;
                        node.isSaved = false;
                    }
                    bool prevRefreshChanged = GUI.changed;
                    if (GUILayout.Button(new GUIContent("↻", L("Refresh custom presets from Assets/Fuwakie/Presets", "Обновить свои стили из Assets/Fuwakie/Presets", "プリセット再読込")), EditorStyles.miniButton, GUILayout.Width(24)))
                    {
                        VrcRadialDissolveBridge.InvalidatePresetCache();
                        RepaintAllStudioViews();
                    }
                    GUI.changed = prevRefreshChanged;
                    EditorGUILayout.EndHorizontal();

                    EditorGUILayout.BeginHorizontal();
                    bool nextParticles = EditorGUILayout.ToggleLeft(L("✨ Particles", "✨ Частицы", "✨ パーティクル"), node.dissolveEnableParticles, GUILayout.Width(108));
                    bool nextLaser = EditorGUILayout.ToggleLeft(L("⚡ 3D Laser", "⚡ 3D-лазер", "⚡ 3Dレーザー"), node.dissolveEnableLaser, GUILayout.Width(108));
                    if (nextParticles != node.dissolveEnableParticles || nextLaser != node.dissolveEnableLaser)
                    {
                        node.dissolveEnableParticles = nextParticles;
                        node.dissolveEnableLaser = nextLaser;
                        node.isSaved = false;
                    }
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.EndHorizontal();

                    EditorGUILayout.Space(2);
                    bool prevEditorBtnChanged = GUI.changed;
                    GUI.backgroundColor = new Color(0.45f, 0.80f, 0.96f);
                    if (GUILayout.Button(L($"⚙ Open Style Editor in Fuwakie ({shaderLabel})", $"⚙ Открыть редактор стиля в Fuwakie ({shaderLabel})", $"⚙ Fuwakie でスタイル編集 ({shaderLabel})"), GUILayout.Height(24)))
                    {
                        var studioTargets = isOutfitFolder
                            ? (node.children != null ? node.children.Where(c => c != null && c.targetObjects != null).SelectMany(c => c.targetObjects).Where(g => g != null).Distinct().ToList() : new List<GameObject>())
                            : (node.targetObjects != null ? node.targetObjects.Where(g => g != null).Distinct().ToList() : new List<GameObject>());
                        VrcRadialDissolveBridge.OpenFullStudioOrBooth(family, avatarRoot, studioTargets);
                    }
                    GUI.backgroundColor = Color.white;
                    GUI.changed = prevEditorBtnChanged;
                }
                else
                {
                    EditorGUILayout.BeginHorizontal();
                    float nextSeam = EditorGUILayout.Slider(
                        new GUIContent(
                            L("Line Seam Offset", "Стык линий", "ライン接合オフセット"),
                            L("Shifts the dissolve cut line forward (+) or backward (-) when swapping outfits.",
                              "Сдвигает линию среза вперёд (+) или назад (-) при смене одежды.",
                              "衣装切替時のディゾルブ境界線を前後（＋／−）に微調整します。")),
                        node.dissolveSeamOffset, -0.25f, 0.25f);
                    if (!Mathf.Approximately(nextSeam, node.dissolveSeamOffset))
                    {
                        node.dissolveSeamOffset = nextSeam;
                        node.isSaved = false;
                    }
                    if (!Mathf.Approximately(node.dissolveSeamOffset, 0.021f))
                    {
                        if (GUILayout.Button(new GUIContent("↺", L("Reset to default (0.021)", "Сбросить по умолчанию (0.021)", "デフォルトに戻す (0.021)")), EditorStyles.miniButton, GUILayout.Width(22)))
                        {
                            node.dissolveSeamOffset = 0.021f;
                            node.isSaved = false;
                        }
                    }
                    EditorGUILayout.EndHorizontal();

                    EditorGUILayout.HelpBox(
                        L($"Basic Dissolve Lite ({shaderLabel}): 1 built-in animation (White edge • 2.0s • Top-to-Bottom, no particles).\nWant custom dissolve styles, colors, particles and full-avatar dissolve? Get Full Fuwakie on BOOTH:",
                          $"Basic Dissolve Lite ({shaderLabel}): 1 встроенная анимация (Белый край • 2.0 с • Сверху вниз, без частиц).\nХочешь свои стили, цвета, частицы, гибкую настройку среза и полное растворение аватара? Полная версия Fuwakie доступна на BOOTH:",
                          $"Basic Dissolve Lite ({shaderLabel}): 標準アニメーション1種（白エッジ・2.0秒・上から下／パーティクルなし）。\nカスタムスタイル・カラー・パーティクル・アバター全体ディゾルブを使うには、BOOTHで Fuwakie 製品版を入手してください:"),
                        MessageType.None);

                    if (fullInstalled)
                    {
                        GUI.backgroundColor = new Color(0.45f, 0.80f, 0.96f);
                        if (GUILayout.Button(L("Upgrade to Full Fuwakie", "Перевести на полную версию Fuwakie", "Full Fuwakie にアップグレード"), GUILayout.Height(24)))
                        {
                            node.dissolveTier = RadialDissolveTier.Full;
                            node.isSaved = false;
                        }
                        GUI.backgroundColor = Color.white;
                    }
                    else
                    {
                        bool prevBoothChanged = GUI.changed;
                        GUI.backgroundColor = new Color(0.96f, 0.78f, 0.38f);
                        string boothBtn = family == RadialShaderFamily.Poiyomi
                            ? L("Get Full Fuwakie Poiyomi on BOOTH", "Полная версия Fuwakie Poiyomi на BOOTH", "BOOTHで Fuwakie Poiyomi を見る")
                            : (family == RadialShaderFamily.LilToon
                                ? L("Get Full Fuwakie lilToon on BOOTH", "Полная версия Fuwakie lilToon на BOOTH", "BOOTHで Fuwakie lilToon を見る")
                                : L("Get Full Fuwakie on BOOTH", "Полная версия Fuwakie на BOOTH", "BOOTHで Fuwakie を見る"));
                        if (GUILayout.Button(boothBtn, GUILayout.Height(24)))
                            VrcRadialDissolveBridge.OpenFullStudioOrBooth(family);
                        GUI.backgroundColor = Color.white;
                        GUI.changed = prevBoothChanged;
                    }
                }
            }
            else if (node.transitionMode == RadialTransitionMode.CustomClips && !isOutfitFolder)
            {
                EditorGUILayout.Space(4);
                node.customOnClip = (AnimationClip)EditorGUILayout.ObjectField(L("ON Clip", "Клип ВКЛ", "ON クリップ"), node.customOnClip, typeof(AnimationClip), false);
                node.customOffClip = (AnimationClip)EditorGUILayout.ObjectField(L("OFF Clip", "Клип ВЫКЛ", "OFF クリップ"), node.customOffClip, typeof(AnimationClip), false);
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawBlendShapesCard(RadialMenuNode node)
        {
            if (node.blendShapeRules == null) node.blendShapeRules = new List<RadialBlendShapeRule>();
            var detectedExt = GetCachedNodeExternalBlendShapes(node);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            string bsHeader = detectedExt.Count > 0
                ? $"🎭 BlendShapes ({node.blendShapeRules.Count} + {detectedExt.Count} MA/FX)"
                : $"🎭 BlendShapes ({node.blendShapeRules.Count})";
            EditorGUILayout.LabelField(bsHeader, EditorStyles.boldLabel);
            if (previewOrigBlendShapes.Count > 0)
            {
                bool prevResetBsChanged = GUI.changed;
                GUI.backgroundColor = new Color(1f, 0.82f, 0.55f);
                if (GUILayout.Button(L("⟲ Reset", "⟲ Сброс", "⟲ 戻す"), EditorStyles.miniButton, GUILayout.Width(60)))
                    RestoreBlendShapePreviews();
                GUI.backgroundColor = Color.white;
                GUI.changed = prevResetBsChanged;
            }
            if (node.blendShapeRules.Count > 0)
            {
                GUI.backgroundColor = new Color(0.92f, 0.48f, 0.48f);
                if (GUILayout.Button(L("Clear All", "Очистить все", "全削除"), EditorStyles.miniButton, GUILayout.Width(96)))
                {
                    RestoreBlendShapePreviews();
                    node.blendShapeRules.Clear();
                }
                GUI.backgroundColor = Color.white;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = new Color(0.56f, 0.88f, 0.72f);
            if (GUILayout.Button(L("+ Add", "+ Добавить", "+ 追加"), EditorStyles.miniButton, GUILayout.Height(21)))
            {
                var smr = avatarBlendShapeRenderers.Count > 0 ? avatarBlendShapeRenderers[0] : null;
                string first = (smr != null && smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 0) ? smr.sharedMesh.GetBlendShapeName(0) : string.Empty;
                node.blendShapeRules.Add(new RadialBlendShapeRule
                {
                    targetRenderer = smr,
                    targetRendererPath = smr != null && avatarRoot != null ? AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform) : string.Empty,
                    blendShapeName = first,
                    valueWhenOn = 100f,
                    valueWhenOff = 0f
                });
            }
            bool prevCapBsChanged = GUI.changed;
            GUI.backgroundColor = new Color(0.68f, 0.84f, 1.0f);
            Rect capR = GUILayoutUtility.GetRect(new GUIContent(L("📸 Capture from Scene", "📸 Захватить из сцены", "📸 シーンから取得")), EditorStyles.miniButton, GUILayout.Height(21));
            if (GUI.Button(capR, L("📸 Capture from Scene", "📸 Захватить из сцены", "📸 シーンから取得"), EditorStyles.miniButton))
                OpenCapturePopup(capR, node);
            GUI.backgroundColor = Color.white;
            GUI.changed = prevCapBsChanged;
            EditorGUILayout.EndHorizontal();

            if (detectedExt.Count > 0)
            {
                EditorGUILayout.Space(2);
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.86f, 0.93f, 1.0f);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                GUI.backgroundColor = prevBg;

                EditorGUILayout.BeginHorizontal();
                bool prevFoldChanged = GUI.changed;
                bool nextFold = EditorGUILayout.Foldout(
                    showExternalBsFoldout,
                    L($"🧩 Detected on outfit ({detectedExt.Count})", $"🧩 Найдено в системе одежды ({detectedExt.Count})", $"🧩 衣装システムで検出 ({detectedExt.Count})"),
                    true,
                    EditorStyles.foldoutHeader);
                if (nextFold != showExternalBsFoldout)
                {
                    showExternalBsFoldout = nextFold;
                    GUI.changed = prevFoldChanged;
                }

                int missingCount = detectedExt.Count(ext => !node.blendShapeRules.Any(r => r != null && r.targetRenderer == ext.smr && string.Equals(r.blendShapeName, ext.bsName, StringComparison.Ordinal)));
                GUI.enabled = missingCount > 0;
                GUI.backgroundColor = new Color(0.56f, 0.88f, 0.72f);
                if (GUILayout.Button(L("📥 Import All", "📥 Импортировать все", "📥 すべて取込"), EditorStyles.miniButton, GUILayout.Width(132), GUILayout.Height(19)))
                {
                    foreach (var ext in detectedExt)
                    {
                        var ex = node.blendShapeRules.FirstOrDefault(x => x != null && x.targetRenderer == ext.smr && string.Equals(x.blendShapeName, ext.bsName, StringComparison.Ordinal));
                        if (ex == null)
                        {
                            node.blendShapeRules.Add(new RadialBlendShapeRule
                            {
                                targetRenderer = ext.smr,
                                targetRendererPath = ext.relPath,
                                blendShapeName = ext.bsName,
                                valueWhenOn = ext.weight,
                                valueWhenOff = 0f
                            });
                        }
                    }
                    node.isSaved = false;
                    RepaintAllStudioViews();
                }
                GUI.backgroundColor = prevBg;
                GUI.enabled = true;
                EditorGUILayout.EndHorizontal();

                if (showExternalBsFoldout)
                {
                    EditorGUILayout.LabelField(
                        L("Driven by an outfit system (Modular Avatar Shape Changer / FX) so weights may read 0 in Scene. Import them to edit or override in the Radial Menu.",
                          "Управляются системой одежды (Modular Avatar Shape Changer / FX), поэтому в сцене на теле могут быть 0. Можно импортировать в слот для ручной правки.",
                          "衣装システム（MA Shape Changer / FX）で制御されているためシーン上では0表示になる場合があります。取込で手動調整できます。"),
                        EditorStyles.wordWrappedMiniLabel);

                    foreach (var ext in detectedExt)
                    {
                        bool alreadyAdded = node.blendShapeRules.Any(r => r != null && r.targetRenderer == ext.smr && string.Equals(r.blendShapeName, ext.bsName, StringComparison.Ordinal));
                        EditorGUILayout.BeginHorizontal();
                        string wStr = ext.isDelete ? "Delete→100" : $"{ext.weight:0}";
                        string smrName = ext.smr != null ? ext.smr.name : "?";
                        EditorGUILayout.LabelField($"• {ext.bsName}  [{wStr}]  ({smrName})  [{ext.sourceTag}]", EditorStyles.miniLabel);
                        if (alreadyAdded)
                        {
                            GUILayout.Label("✓", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(24));
                        }
                        else
                        {
                            GUI.backgroundColor = new Color(0.56f, 0.88f, 0.72f);
                            if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(24), GUILayout.Height(17)))
                            {
                                node.blendShapeRules.Add(new RadialBlendShapeRule
                                {
                                    targetRenderer = ext.smr,
                                    targetRendererPath = ext.relPath,
                                    blendShapeName = ext.bsName,
                                    valueWhenOn = ext.weight,
                                    valueWhenOff = 0f
                                });
                                node.isSaved = false;
                                RepaintAllStudioViews();
                            }
                            GUI.backgroundColor = prevBg;
                        }
                        EditorGUILayout.EndHorizontal();
                    }
                }
                EditorGUILayout.EndVertical();
            }

            string[] meshNames = avatarBlendShapeRenderers.Select(r => r != null ? r.name : "(Missing)").ToArray();
            int remBs = -1;
            for (int i = 0; i < node.blendShapeRules.Count; i++)
            {
                var rule = node.blendShapeRules[i];
                if (rule == null) continue;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                if (avatarBlendShapeRenderers.Count > 0)
                {
                    int ci = Math.Max(0, avatarBlendShapeRenderers.IndexOf(rule.targetRenderer));
                    int ni = EditorGUILayout.Popup(ci, meshNames);
                    if (ni >= 0 && ni < avatarBlendShapeRenderers.Count && avatarBlendShapeRenderers[ni] != rule.targetRenderer)
                    {
                        rule.targetRenderer = avatarBlendShapeRenderers[ni];
                        rule.targetRendererPath = avatarRoot != null ? AnimationUtility.CalculateTransformPath(rule.targetRenderer.transform, avatarRoot.transform) : string.Empty;
                    }
                }
                else rule.targetRenderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(rule.targetRenderer, typeof(SkinnedMeshRenderer), true);

                if (GUILayout.Button("×", GUILayout.Width(20))) remBs = i;
                EditorGUILayout.EndHorizontal();

                Rect pr = EditorGUILayout.GetControlRect(false, 20f);
                if (GUI.Button(pr, string.IsNullOrEmpty(rule.blendShapeName) ? "🔍 Select BlendShape..." : "🎭 " + rule.blendShapeName, EditorStyles.popup))
                {
                    int ci = i;
                    var extTags = BuildExternalShapeTagsForRenderer(rule.targetRenderer, node);
                    PopupWindow.Show(pr, new SearchableBlendShapePopup(rule.targetRenderer, rule.blendShapeName, picked =>
                    {
                        if (ci < node.blendShapeRules.Count) { node.blendShapeRules[ci].blendShapeName = picked; Repaint(); }
                    }, extTags));
                }

                EditorGUI.BeginChangeCheck();
                float nOn = EditorGUILayout.Slider(L("When ON", "Когда ON", "ON時"), rule.valueWhenOn, 0f, 100f);
                if (EditorGUI.EndChangeCheck()) { rule.valueWhenOn = nOn; PreviewBlendShape(rule.targetRenderer, rule.blendShapeName, nOn); }

                EditorGUI.BeginChangeCheck();
                float nOff = EditorGUILayout.Slider(L("When OFF", "Когда OFF", "OFF時"), rule.valueWhenOff, 0f, 100f);
                if (EditorGUI.EndChangeCheck()) { rule.valueWhenOff = nOff; PreviewBlendShape(rule.targetRenderer, rule.blendShapeName, nOff); }

                EditorGUILayout.EndVertical();
            }
            if (remBs >= 0) node.blendShapeRules.RemoveAt(remBs);
            EditorGUILayout.EndVertical();
        }

        private void DrawHideOthersCard(RadialMenuNode node)
        {
            if (node.hideWhileActiveMenuNodes == null) node.hideWhileActiveMenuNodes = new List<RadialMenuNode>();
            if (node.hideWhileActiveExtraObjects == null) node.hideWhileActiveExtraObjects = new List<GameObject>();
            node.hideWhileActiveMenuNodes.RemoveAll(n => n == null);

            int cnt = node.hideWhileActiveMenuNodes.Count + node.hideWhileActiveExtraObjects.Count(g => g != null);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(L($"🚫 Hide While Active ({cnt})", $"🚫 Скрывать пока надето ({cnt})", $"🚫 着用時非表示 ({cnt})"), EditorStyles.boldLabel);
            if (cnt > 0 && GUILayout.Button(L("Clear", "Очистить", "クリア"), EditorStyles.miniButton, GUILayout.Width(64)))
            {
                node.hideWhileActiveMenuNodes.Clear();
                node.hideWhileActiveExtraObjects.Clear();
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField(L("Hidden while ON (or Drag & Drop from Hierarchy here). When turned OFF, only what was ON before returns!", "Односторонне (можно просто перетащить объект из Hierarchy сюда): при снятии вернёт то, что было надето. Если указать друг на друга (A↔B) — вещи будут переключаться по кругу!", "外すと元の状態に戻ります（Hierarchyからここへドラッグ＆ドロップ可能）。"), EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = new Color(0.56f, 0.80f, 0.96f);
            if (GUILayout.Button(L("+ Pick from Menu / Folder ▾", "+ Выбрать из меню / папку ▾", "+ メニューから選択 ▾"), EditorStyles.miniButton, GUILayout.Height(21)))
                ShowHidePickerMenu(node);
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button(L("+ Scene Obj", "+ Объект сцены", "+ オブジェクト"), EditorStyles.miniButton, GUILayout.Height(21), GUILayout.Width(108)))
            {
                node.hideWhileActiveExtraObjects.Add(null);
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            int remNode = -1;
            for (int i = 0; i < node.hideWhileActiveMenuNodes.Count; i++)
            {
                var tn = node.hideWhileActiveMenuNodes[i];
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(tn.IsFolder ? $"📁 {RadialRichTextUtility.Shorten(tn.title, 22)}" : $"• {RadialRichTextUtility.Shorten(tn.title, 26)}", EditorStyles.miniLabel);
                if (GUILayout.Button("×", GUILayout.Width(20))) remNode = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remNode >= 0) { node.hideWhileActiveMenuNodes.RemoveAt(remNode); node.isSaved = false; }

            int remGo = -1;
            for (int i = 0; i < node.hideWhileActiveExtraObjects.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                var prevGo = node.hideWhileActiveExtraObjects[i];
                var nextGo = (GameObject)EditorGUILayout.ObjectField(prevGo, typeof(GameObject), true);
                if (nextGo != prevGo)
                {
                    node.hideWhileActiveExtraObjects[i] = nextGo;
                    node.isSaved = false;
                }
                if (GUILayout.Button("×", GUILayout.Width(20))) remGo = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remGo >= 0) { node.hideWhileActiveExtraObjects.RemoveAt(remGo); node.isSaved = false; }
            EditorGUILayout.EndVertical();

            // Прямой Drag & Drop объектов из Hierarchy прямо на карточку «Скрывать пока надето»!
            Rect hideCardRect = GUILayoutUtility.GetLastRect();
            Event he = Event.current;
            if (!EditorApplication.isPlaying && (he.type == EventType.DragUpdated || he.type == EventType.DragPerform) && hideCardRect.Contains(he.mousePosition))
            {
                var dragged = DragAndDrop.objectReferences.OfType<GameObject>()
                    .Where(g => g != null && g != avatarRoot && (avatarRoot == null || g.transform.IsChildOf(avatarRoot.transform)))
                    .ToList();
                if (dragged.Count > 0)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (he.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        bool anyAdded = false;
                        foreach (var g in dragged)
                        {
                            if (!node.hideWhileActiveExtraObjects.Contains(g))
                            {
                                node.hideWhileActiveExtraObjects.Add(g);
                                anyAdded = true;
                            }
                        }
                        if (anyAdded)
                        {
                            node.isSaved = false;
                            RepaintAllStudioViews();
                        }
                    }
                    he.Use();
                }
            }
        }

        private void DrawEnableWhileActiveCard(RadialMenuNode node)
        {
            VrcRadialMenuBuilder.EnsureEnableWhileActiveNodesHydrated(rootMenu, node);

            int cnt = node.enableWhileActiveMenuNodes.Count + node.enableWhileActiveExtraObjects.Count(g => g != null);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(L($"✨ Also Enable While Active ({cnt})", $"✨ Включать вместе с этим ({cnt})", $"✨ 着用時に同時にオン ({cnt})"), EditorStyles.boldLabel);
            if (cnt > 0 && GUILayout.Button(L("Clear", "Очистить", "クリア"), EditorStyles.miniButton, GUILayout.Width(64)))
            {
                node.enableWhileActiveMenuNodes.Clear();
                node.enableWhileActiveNodeKeys.Clear();
                node.enableWhileActiveExtraObjects.Clear();
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField(L("Automatically enables selected buttons/objects while this item is ON (or Drag & Drop from Hierarchy here). Restores their previous state when turned OFF!", "Автоматически включает выбранные кнопки/объекты, пока эта вещь надета (или перетащи объект из Hierarchy сюда). При снятии возвращает их прежнее состояние!", "このアイテムがONの間、選択したボタンやオブジェクトを自動でONにします（Hierarchyからドラッグ＆ドロップ可能）。外すと元の状態に戻ります！"), EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = new Color(0.56f, 0.90f, 0.72f);
            if (GUILayout.Button(L("+ Pick from Menu / Folder ▾", "+ Выбрать из меню / папку ▾", "+ メニューから選択 ▾"), EditorStyles.miniButton, GUILayout.Height(21)))
                ShowEnableWhileActivePickerMenu(node);
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button(L("+ Scene Obj", "+ Объект сцены", "+ オブジェクト"), EditorStyles.miniButton, GUILayout.Height(21), GUILayout.Width(108)))
            {
                node.enableWhileActiveExtraObjects.Add(null);
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            int remNode = -1;
            for (int i = 0; i < node.enableWhileActiveMenuNodes.Count; i++)
            {
                var tn = node.enableWhileActiveMenuNodes[i];
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(tn.IsFolder ? $"📁 {RadialRichTextUtility.Shorten(tn.title, 22)}" : $"• {RadialRichTextUtility.Shorten(tn.title, 26)}", EditorStyles.miniLabel);
                if (GUILayout.Button("×", GUILayout.Width(20))) remNode = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remNode >= 0)
            {
                node.enableWhileActiveMenuNodes.RemoveAt(remNode);
                VrcRadialMenuBuilder.SyncEnableWhileActiveKeys(rootMenu, node);
                node.isSaved = false;
            }

            int remGo = -1;
            for (int i = 0; i < node.enableWhileActiveExtraObjects.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                var prevGo = node.enableWhileActiveExtraObjects[i];
                var nextGo = (GameObject)EditorGUILayout.ObjectField(prevGo, typeof(GameObject), true);
                if (nextGo != prevGo)
                {
                    node.enableWhileActiveExtraObjects[i] = nextGo;
                    node.isSaved = false;
                }
                if (GUILayout.Button("×", GUILayout.Width(20))) remGo = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remGo >= 0) { node.enableWhileActiveExtraObjects.RemoveAt(remGo); node.isSaved = false; }
            EditorGUILayout.EndVertical();

            Rect enableCardRect = GUILayoutUtility.GetLastRect();
            Event ee = Event.current;
            if (!EditorApplication.isPlaying && (ee.type == EventType.DragUpdated || ee.type == EventType.DragPerform) && enableCardRect.Contains(ee.mousePosition))
            {
                var dragged = DragAndDrop.objectReferences.OfType<GameObject>()
                    .Where(g => g != null && g != avatarRoot && (avatarRoot == null || g.transform.IsChildOf(avatarRoot.transform)))
                    .ToList();
                if (dragged.Count > 0)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (ee.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        bool anyAdded = false;
                        foreach (var g in dragged)
                        {
                            if (!node.enableWhileActiveExtraObjects.Contains(g))
                            {
                                node.enableWhileActiveExtraObjects.Add(g);
                                anyAdded = true;
                            }
                        }
                        if (anyAdded)
                        {
                            node.isSaved = false;
                            RepaintAllStudioViews();
                        }
                    }
                    ee.Use();
                }
            }
        }

        private void DrawDefaultIgnoreCard(RadialMenuNode node)
        {
            VrcRadialMenuBuilder.EnsureDefaultIgnoreNodesHydrated(rootMenu, node);

            int cnt = node.defaultIgnoreMenuNodes.Count + node.defaultIgnoreExtraObjects.Count(g => g != null);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                L($"🛡 Ignore by Default ({cnt})",
                  $"🛡 Игнорировать для «По умолчанию» ({cnt})",
                  $"🛡 デフォルト対象外 ({cnt})"),
                EditorStyles.boldLabel);
            if (cnt > 0 && GUILayout.Button(L("Clear", "Очистить", "クリア"), EditorStyles.miniButton, GUILayout.Width(64)))
            {
                node.defaultIgnoreMenuNodes.Clear();
                node.defaultIgnoreNodeKeys.Clear();
                node.defaultIgnoreExtraObjects.Clear();
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField(
                L("Buttons/folders/objects in this list will NOT block Default — Default stays ON even while they are active (pick from any folder/subfolder, or Drag & Drop).",
                  "Кнопки, папки или объекты из этого списка НЕ мешают «По умолчанию» — наряд по умолчанию остаётся/включается, даже если они активны (из любой папки/подпапки или Drag & Drop).",
                  "ここに登録したボタン・フォルダ・オブジェクトがONでも「デフォルト」が維持／自動ONになります（全フォルダ対応・D&D可）。"),
                EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = new Color(0.56f, 0.80f, 0.96f);
            if (GUILayout.Button(L("+ Pick from Menu / Folder ▾", "+ Выбрать из меню / папку ▾", "+ メニューから選択 ▾"), EditorStyles.miniButton, GUILayout.Height(21)))
                ShowDefaultIgnorePickerMenu(node);
            GUI.backgroundColor = Color.white;
            if (GUILayout.Button(L("+ Scene Obj", "+ Объект сцены", "+ オブジェクト"), EditorStyles.miniButton, GUILayout.Height(21), GUILayout.Width(108)))
            {
                node.defaultIgnoreExtraObjects.Add(null);
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            int remNode = -1;
            for (int i = 0; i < node.defaultIgnoreMenuNodes.Count; i++)
            {
                var tn = node.defaultIgnoreMenuNodes[i];
                string disp = VrcRadialMenuBuilder.BuildNodeMenuPath(rootMenu, tn);
                if (string.IsNullOrEmpty(disp)) disp = RadialRichTextUtility.Shorten(tn.title, 26);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(tn.IsFolder ? $"📁 {disp}" : $"• {disp}", EditorStyles.miniLabel);
                if (GUILayout.Button("×", GUILayout.Width(20))) remNode = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remNode >= 0)
            {
                node.defaultIgnoreMenuNodes.RemoveAt(remNode);
                VrcRadialMenuBuilder.SyncDefaultIgnoreKeys(rootMenu, node);
                node.isSaved = false;
            }

            int remGo = -1;
            for (int i = 0; i < node.defaultIgnoreExtraObjects.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                var prevGo = node.defaultIgnoreExtraObjects[i];
                var nextGo = (GameObject)EditorGUILayout.ObjectField(prevGo, typeof(GameObject), true);
                if (nextGo != prevGo)
                {
                    node.defaultIgnoreExtraObjects[i] = nextGo;
                    node.isSaved = false;
                }
                if (GUILayout.Button("×", GUILayout.Width(20))) remGo = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remGo >= 0) { node.defaultIgnoreExtraObjects.RemoveAt(remGo); node.isSaved = false; }
            EditorGUILayout.EndVertical();

            Rect ignoreCardRect = GUILayoutUtility.GetLastRect();
            Event ie = Event.current;
            if (!EditorApplication.isPlaying && (ie.type == EventType.DragUpdated || ie.type == EventType.DragPerform) && ignoreCardRect.Contains(ie.mousePosition))
            {
                var dragged = DragAndDrop.objectReferences.OfType<GameObject>()
                    .Where(g => g != null && g != avatarRoot && (avatarRoot == null || g.transform.IsChildOf(avatarRoot.transform)))
                    .ToList();
                if (dragged.Count > 0)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (ie.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        bool anyAdded = false;
                        foreach (var g in dragged)
                        {
                            if (!node.defaultIgnoreExtraObjects.Contains(g))
                            {
                                node.defaultIgnoreExtraObjects.Add(g);
                                anyAdded = true;
                            }
                        }
                        if (anyAdded)
                        {
                            node.isSaved = false;
                            RepaintAllStudioViews();
                        }
                    }
                    ie.Use();
                }
            }
        }

        private void DrawBlendShapeSliderEditor(RadialMenuNode node)
        {
            // 1. Тип кнопки в VRChat: обычная кнопка ВКЛ/ВЫКЛ или круговой ползунок 0–100%
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(L("1. Control Type in VRChat", "1. Тип кнопки в VRChat", "1. VRChat 操作タイプ"), EditorStyles.boldLabel);
            string[] ctrlModes =
            {
                L("🎚 Dial Slider (0–100%) • 8b", "🎚 Ползунок (0–100%) • 8b", "🎚 スライダー (0–100%) • 8b"),
                L("🔘 Button (ON / OFF) • 1b", "🔘 Кнопка (ВКЛ / ВЫКЛ) • 1b", "🔘 ボタン (ON / OFF) • 1b")
            };
            int curMode = node.radialControlMode == RadialBlendShapeControlMode.ToggleButton ? 1 : 0;
            int nextMode = GUILayout.Toolbar(curMode, ctrlModes, GUILayout.Height(24));
            if (nextMode != curMode)
            {
                node.radialControlMode = nextMode == 1 ? RadialBlendShapeControlMode.ToggleButton : RadialBlendShapeControlMode.RadialSlider;
                node.isSaved = false;
                RestoreBlendShapePreviews();
                RepaintAllStudioViews();
            }
            EditorGUILayout.LabelField(
                node.radialControlMode == RadialBlendShapeControlMode.ToggleButton
                    ? L("Toggle button: turns BlendShape ON/OFF with 1 tap (uses only 1 bit).",
                        "Обычная кнопка: включает или выключает форму одним нажатием (всего 1 бит памяти).",
                        "トグルボタン: 1タップでON/OFFを切り替えます（1ビットのみ使用）。")
                    : L("Radial dial: smoothly drags BlendShape from 0% to 100% in the wheel (uses 8 bits).",
                        "Круговой регулятор: плавно крутится пальцем от 0% до 100% в меню (8 бит памяти).",
                        "ラジアル操作: ホイールで0%〜100%を滑らかに調整します（8ビット使用）。"),
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(5);

            // 2. Меш и сам BlendShape
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(L("2. Mesh & BlendShape", "2. Меш и форма (BlendShape)", "2. メッシュとBlendShape"), EditorStyles.boldLabel);
            if (avatarBlendShapeRenderers.Count > 0)
            {
                string[] mNames = avatarBlendShapeRenderers.Select(r => r != null ? r.name : "(Missing)").ToArray();
                int ci = Math.Max(0, avatarBlendShapeRenderers.IndexOf(node.radialBlendShapeRenderer));
                int ni = EditorGUILayout.Popup(L("Mesh", "Меш", "メッシュ"), ci, mNames);
                if (avatarBlendShapeRenderers[ni] != node.radialBlendShapeRenderer)
                {
                    node.radialBlendShapeRenderer = avatarBlendShapeRenderers[ni];
                    node.isSaved = false;
                }
            }
            else
            {
                var nextSmr = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(L("Mesh", "Меш", "メッシュ"), node.radialBlendShapeRenderer, typeof(SkinnedMeshRenderer), true);
                if (nextSmr != node.radialBlendShapeRenderer)
                {
                    node.radialBlendShapeRenderer = nextSmr;
                    node.isSaved = false;
                }
            }

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("BlendShape");
            Rect pr = EditorGUILayout.GetControlRect(false, 22f);
            if (GUI.Button(pr, string.IsNullOrEmpty(node.radialBlendShapeName) ? L("🔍 Pick BlendShape...", "🔍 Выбрать BlendShape...", "🔍 BlendShapeを選択...") : "🎭 " + node.radialBlendShapeName, EditorStyles.popup))
            {
                var extTags = BuildExternalShapeTagsForRenderer(node.radialBlendShapeRenderer, node);
                PopupWindow.Show(pr, new SearchableBlendShapePopup(node.radialBlendShapeRenderer, node.radialBlendShapeName, picked =>
                {
                    node.radialBlendShapeName = picked;
                    if (string.IsNullOrEmpty(node.title) || node.title == "Body Shape" || node.title.StartsWith("Slot ")) node.title = picked;
                    node.isSaved = false;
                    Repaint();
                }, extTags));
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(5);

            // 3. Понятные значения и предпросмотр
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(L("3. Values & Scene Preview", "3. Значения и предпросмотр", "3. 値とプレビュー"), EditorStyles.boldLabel);

            if (node.radialControlMode == RadialBlendShapeControlMode.ToggleButton)
            {
                EditorGUILayout.BeginHorizontal();
                float nextOn = EditorGUILayout.Slider(L("When ON (%)", "Когда ВКЛ (%)", "ON時の値 (%)"), node.radialMaxValue, 0f, 100f);
                if (!Mathf.Approximately(nextOn, node.radialMaxValue))
                {
                    node.radialMaxValue = nextOn;
                    node.isSaved = false;
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, nextOn);
                }
                bool prevEye1 = GUI.changed;
                if (GUILayout.Button(new GUIContent("👁", L("Preview ON value in Scene", "Показать ВКЛ в сцене", "ON状態をプレビュー")), EditorStyles.miniButton, GUILayout.Width(26)))
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, node.radialMaxValue);
                GUI.changed = prevEye1;
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                float nextOff = EditorGUILayout.Slider(L("When OFF (%)", "Когда ВЫКЛ (%)", "OFF時の値 (%)"), node.radialMinValue, 0f, 100f);
                if (!Mathf.Approximately(nextOff, node.radialMinValue))
                {
                    node.radialMinValue = nextOff;
                    node.isSaved = false;
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, nextOff);
                }
                bool prevEye2 = GUI.changed;
                if (GUILayout.Button(new GUIContent("👁", L("Preview OFF value in Scene", "Показать ВЫКЛ в сцене", "OFF状態をプレビュー")), EditorStyles.miniButton, GUILayout.Width(26)))
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, node.radialMinValue);
                GUI.changed = prevEye2;
                EditorGUILayout.EndHorizontal();

                bool nextSpawn = EditorGUILayout.ToggleLeft(
                    L("Active at Spawn (ON when avatar loads)", "Включено при спавне аватара", "初期ON（アバター読込時）"),
                    node.defaultActiveAtSpawn);
                if (nextSpawn != node.defaultActiveAtSpawn)
                {
                    node.defaultActiveAtSpawn = nextSpawn;
                    node.isSaved = false;
                }

                bool prevTestChanged = GUI.changed;
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(L("👁 Test ON", "👁 Проверить ВКЛ", "👁 ON表示"), EditorStyles.miniButton))
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, node.radialMaxValue);
                if (GUILayout.Button(L("👁 Test OFF", "👁 Проверить ВЫКЛ", "👁 OFF表示"), EditorStyles.miniButton))
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, node.radialMinValue);
                if (previewOrigBlendShapes.Count > 0 && GUILayout.Button(L("⟲ Reset", "⟲ Сброс", "⟲ 戻す"), EditorStyles.miniButton, GUILayout.Width(68)))
                    RestoreBlendShapePreviews();
                EditorGUILayout.EndHorizontal();
                GUI.changed = prevTestChanged;
            }
            else
            {
                float nextMin = EditorGUILayout.Slider(L("At 0% on Dial", "При 0% на колесе", "0%時の値"), node.radialMinValue, 0f, 100f);
                if (!Mathf.Approximately(nextMin, node.radialMinValue))
                {
                    node.radialMinValue = nextMin;
                    node.isSaved = false;
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, Mathf.Lerp(node.radialMinValue, node.radialMaxValue, radialSliderPreview01));
                }

                float nextMax = EditorGUILayout.Slider(L("At 100% on Dial", "При 100% на колесе", "100%時の値"), node.radialMaxValue, 0f, 100f);
                if (!Mathf.Approximately(nextMax, node.radialMaxValue))
                {
                    node.radialMaxValue = nextMax;
                    node.isSaved = false;
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, Mathf.Lerp(node.radialMinValue, node.radialMaxValue, radialSliderPreview01));
                }

                float spawnPct = Mathf.Clamp(node.radialDefault01 * 100f, 0f, 100f);
                float nextSpawnPct = EditorGUILayout.Slider(L("At Spawn (%)", "При спавне (%)", "初期位置 (%)"), spawnPct, 0f, 100f);
                if (!Mathf.Approximately(nextSpawnPct, spawnPct))
                {
                    node.radialDefault01 = nextSpawnPct / 100f;
                    node.isSaved = false;
                }

                bool prevLiveChanged = GUI.changed;
                float nextPrevPct = EditorGUILayout.Slider(L("👁 Live Preview (%)", "👁 Тест в сцене (%)", "👁 プレビュー (%)"), radialSliderPreview01 * 100f, 0f, 100f);
                if (!Mathf.Approximately(nextPrevPct, radialSliderPreview01 * 100f))
                {
                    radialSliderPreview01 = nextPrevPct / 100f;
                    PreviewBlendShape(node.radialBlendShapeRenderer, node.radialBlendShapeName, Mathf.Lerp(node.radialMinValue, node.radialMaxValue, radialSliderPreview01));
                }

                if (previewOrigBlendShapes.Count > 0 && GUILayout.Button(L("⟲ Reset Preview", "⟲ Сброс превью", "⟲ 戻す"), GUILayout.Height(20)))
                    RestoreBlendShapePreviews();
                GUI.changed = prevLiveChanged;
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(5);
            DrawTurnOffWhenActiveCard(node);

            EditorGUILayout.Space(10);
            DrawPerItemSaveAndClearRow(node);
        }

        private void DrawTurnOffWhenActiveCard(RadialMenuNode node)
        {
            VrcRadialMenuBuilder.EnsureTurnOffNodesHydrated(rootMenu, node);

            int cnt = node.turnOffWhenActiveMenuNodes.Count;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                L($"⚡ Turn OFF Other Buttons ({cnt})",
                  $"⚡ Выключать при нажатии ({cnt})",
                  $"⚡ ON時に他ボタンをOFF ({cnt})"),
                EditorStyles.boldLabel);
            if (cnt > 0 && GUILayout.Button(L("Clear", "Очистить", "クリア"), EditorStyles.miniButton, GUILayout.Width(64)))
            {
                node.turnOffWhenActiveMenuNodes.Clear();
                node.turnOffWhenActiveNodeKeys.Clear();
                node.isSaved = false;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField(
                node.radialControlMode == RadialBlendShapeControlMode.ToggleButton
                    ? L("When this button turns ON, the selected buttons/folders below turn OFF automatically.",
                        "Когда эта кнопка включается, выбранные ниже кнопки или папки автоматически выключаются.",
                        "このボタンがONになると、下の選択項目が自動でOFFになります。")
                    : L("When this slider is moved above 1%, the selected buttons/folders below turn OFF automatically.",
                        "Когда этот ползунок сдвигается выше 1%, выбранные ниже кнопки или папки автоматически выключаются.",
                        "スライダーが1%を超えると、下の選択項目が自動でOFFになります。"),
                EditorStyles.wordWrappedMiniLabel);

            GUI.backgroundColor = new Color(0.56f, 0.80f, 0.96f);
            if (GUILayout.Button(L("+ Pick Button / Folder ▾", "+ Выбрать кнопку / папку ▾", "+ ボタン/フォルダを選択 ▾"), EditorStyles.miniButton, GUILayout.Height(21)))
                ShowTurnOffPickerMenu(node);
            GUI.backgroundColor = Color.white;

            int remNode = -1;
            for (int i = 0; i < node.turnOffWhenActiveMenuNodes.Count; i++)
            {
                var tn = node.turnOffWhenActiveMenuNodes[i];
                string disp = VrcRadialMenuBuilder.BuildNodeMenuPath(rootMenu, tn);
                if (string.IsNullOrEmpty(disp)) disp = RadialRichTextUtility.Shorten(tn.title, 26);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(tn.IsFolder ? $"📁 {disp}" : $"• {disp}", EditorStyles.miniLabel);
                if (GUILayout.Button("×", GUILayout.Width(20))) remNode = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remNode >= 0)
            {
                node.turnOffWhenActiveMenuNodes.RemoveAt(remNode);
                VrcRadialMenuBuilder.SyncTurnOffKeys(rootMenu, node);
                node.isSaved = false;
            }
            EditorGUILayout.EndVertical();
        }

        // ==========================================================================================
        // СКАНЕР МЕНЮ АВАТАРА + СОХРАНЕНИЕ/УДАЛЕНИЕ + СБОРКА
        // ==========================================================================================
        private void RefreshAvatarBlendShapeRenderers()
        {
            avatarBlendShapeRenderers.Clear();
            if (avatarRoot == null) return;
            avatarBlendShapeRenderers.AddRange(
                avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(s => s != null && s.sharedMesh != null && s.sharedMesh.blendShapeCount > 0)
                    .OrderByDescending(s =>
                    {
                        string n = s.name.ToLowerInvariant();
                        return (n.Contains("body") || n.Contains("vrbase")) ? 100000 + s.sharedMesh.blendShapeCount : s.sharedMesh.blendShapeCount;
                    }));
        }

        private static bool SubtreeHasUnsavedUserNodes(RadialMenuNode folder)
        {
            if (folder == null || folder.children == null) return false;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (!c.isSaved && c.slotKind != RadialSlotKind.ExistingVrcControl) return true;
                if (c.IsFolder && SubtreeHasUnsavedUserNodes(c)) return true;
            }
            return false;
        }

        private static void CollectUnsavedUserNodeSnapshots(
            RadialMenuNode folder,
            List<(ScriptableObject menuAsset, string title)> currentPath,
            List<(List<(ScriptableObject menuAsset, string title)> parentPath, RadialMenuNode node)> snapshots)
        {
            if (folder == null || folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                bool isUnsavedLeaf = !c.isSaved && c.slotKind != RadialSlotKind.ExistingVrcControl && !c.IsFolder;
                bool isUnsavedFolder = c.IsFolder && (!c.isSaved || SubtreeHasUnsavedUserNodes(c));
                if (isUnsavedLeaf || (c.IsFolder && !c.isSaved))
                {
                    snapshots.Add((new List<(ScriptableObject, string)>(currentPath), c));
                }
                else if (isUnsavedFolder)
                {
                    currentPath.Add((c.folderMenuAsset ?? c.nativeSubMenuAsset, c.title));
                    CollectUnsavedUserNodeSnapshots(c, currentPath, snapshots);
                    currentPath.RemoveAt(currentPath.Count - 1);
                }
            }
        }

        private static RadialMenuNode FindOrCreateSnapshotFolder(
            RadialMenuNode root,
            List<(ScriptableObject menuAsset, string title)> path)
        {
            RadialMenuNode cursor = root;
            if (path == null) return cursor;
            for (int i = 0; i < path.Count; i++)
            {
                var key = path[i];
                cursor.EnsureChildren();
                RadialMenuNode match = cursor.children.FirstOrDefault(c =>
                    c != null && c.IsFolder &&
                    ((key.menuAsset != null && (c.folderMenuAsset == key.menuAsset || c.nativeSubMenuAsset == key.menuAsset)) ||
                     string.Equals(c.title, key.title, StringComparison.Ordinal)));
                if (match == null)
                {
                    var created = new RadialMenuNode
                    {
                        slotKind = RadialSlotKind.SubMenu,
                        title = string.IsNullOrEmpty(key.title) ? "Folder" : key.title,
                        folderMenuAsset = key.menuAsset,
                        isSaved = false
                    };
                    created.EnsureChildren();
                    int emptyIdx = cursor.children.FindIndex(x => x == null || x.slotKind == RadialSlotKind.Empty);
                    if (emptyIdx >= 0) cursor.children[emptyIdx] = created;
                    else cursor.children.Add(created);
                    match = created;
                }
                cursor = match;
            }
            return cursor;
        }

        private void RebuildUnifiedMenu(bool preserveUnsavedNewNodes)
        {
            bool sameAvatar = lastScannedAvatar != null && lastScannedAvatar == avatarRoot;
            var prevNavKeys = new List<(ScriptableObject menuAsset, string title)>();
            int prevSelectedIdx = selectedChildIndex;
            if (sameAvatar && navStack.Count > 1)
            {
                for (int i = 1; i < navStack.Count; i++)
                {
                    if (navStack[i] != null)
                        prevNavKeys.Add((navStack[i].folderMenuAsset, navStack[i].title));
                }
            }

            var unsavedSnapshots = new List<(List<(ScriptableObject menuAsset, string title)> parentPath, RadialMenuNode node)>();
            if (sameAvatar && preserveUnsavedNewNodes && rootMenu != null)
            {
                CollectUnsavedUserNodeSnapshots(rootMenu, new List<(ScriptableObject, string)>(), unsavedSnapshots);
            }

            lastScannedAvatar = avatarRoot;
            lastAvatarMenuSignature = ComputeAvatarMenuSignature(avatarRoot);
            lastMenuSignatureCheckTime = EditorApplication.timeSinceStartup;
            SaveLastAvatarPrefs(avatarRoot);
            avatarBlendShapeRenderers.Clear();
            avatarParams.Clear();
            nativeSyncedBits = 0;

            rootMenu = new RadialMenuNode { title = "Expressions", slotKind = RadialSlotKind.SubMenu, isSaved = true };
            rootMenu.EnsureChildren();
            navStack.Clear();
            navStack.Add(rootMenu);
            selectedChildIndex = 0;

            if (avatarRoot == null) return;

            RefreshAvatarBlendShapeRenderers();

            var visitedMenus = new HashSet<ScriptableObject>();
            var seenParams = new HashSet<string>(StringComparer.Ordinal);

            foreach (var comp in avatarRoot.GetComponents<Component>())
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                var so = new SerializedObject(comp);
                if (so.FindProperty("expressionsMenu")?.objectReferenceValue is ScriptableObject rm)
                {
                    rootMenu.title = rm.name;
                    rootMenu.folderMenuAsset = rm;
                    ReadVrcMenuRecursive(rm, rootMenu, "VRChat", visitedMenus, 0);
                }
                if (so.FindProperty("expressionParameters")?.objectReferenceValue is ScriptableObject pa)
                    ReadVrcParamsAsset(pa, "VRChat", seenParams);
            }

            var maInstallers = new List<Component>();
            foreach (var comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || !comp.gameObject.activeInHierarchy) continue;
                if (comp is Behaviour beh && !beh.enabled) continue;
                string tn = comp.GetType().Name;
                if (tn == "ModularAvatarMenuInstaller")
                {
                    maInstallers.Add(comp);
                }
                else if (tn == "ModularAvatarParameters")
                {
                    if (!IsInsideStudioInstaller(comp.transform, avatarRoot.transform))
                        ReadMaParams(comp, seenParams);
                }
                else if (tn == "VRCFury")
                {
                    ReadRootLevelVrcFuryMenus(comp, rootMenu, visitedMenus);
                }
            }

            // 1. Сначала корневые MA Menu Installer (installTargetMenu == null), затем целевые подменю (вплоть до нескольких проходов на случай вложенных инсталлеров)
            var pendingTargetedMa = new List<Component>();
            foreach (var inst in maInstallers)
            {
                var so = new SerializedObject(inst);
                var targetMenu = so.FindProperty("installTargetMenu")?.objectReferenceValue as ScriptableObject;
                if (targetMenu == null)
                    ImportMaInstallerIntoFolder(inst, so, rootMenu, visitedMenus);
                else
                    pendingTargetedMa.Add(inst);
            }
            for (int pass = 0; pass < 3 && pendingTargetedMa.Count > 0; pass++)
            {
                var nextPass = new List<Component>();
                bool progressed = false;
                foreach (var inst in pendingTargetedMa)
                {
                    var so = new SerializedObject(inst);
                    var targetMenu = so.FindProperty("installTargetMenu")?.objectReferenceValue as ScriptableObject;
                    var targetFolder = FindFolderByMenuAsset(rootMenu, targetMenu);
                    if (targetFolder != null)
                    {
                        ImportMaInstallerIntoFolder(inst, so, targetFolder, visitedMenus);
                        progressed = true;
                    }
                    else
                    {
                        nextPass.Add(inst);
                    }
                }
                pendingTargetedMa = nextPass;
                if (!progressed) break;
            }
            foreach (var inst in pendingTargetedMa)
            {
                var so = new SerializedObject(inst);
                ImportMaInstallerIntoFolder(inst, so, rootMenu, visitedMenus);
            }

            VrcRadialMenuBuilder.HydrateStudioNodesFromManifestAndFx(avatarRoot, outputBaseFolder, rootMenu);
            if (unsavedSnapshots.Count > 0)
            {
                foreach (var snap in unsavedSnapshots)
                {
                    if (snap.node == null) continue;
                    var parentFolder = FindOrCreateSnapshotFolder(rootMenu, snap.parentPath);
                    parentFolder.EnsureChildren();
                    bool duplicate = parentFolder.children.Any(c =>
                        c != null && c.slotKind == snap.node.slotKind &&
                        string.Equals(c.title, snap.node.title, StringComparison.Ordinal) &&
                        string.Equals(c.resolvedParamName ?? string.Empty, snap.node.resolvedParamName ?? string.Empty, StringComparison.Ordinal));
                    if (duplicate) continue;
                    int emptyIdx = parentFolder.children.FindIndex(x => x == null || x.slotKind == RadialSlotKind.Empty);
                    if (emptyIdx >= 0) parentFolder.children[emptyIdx] = snap.node;
                    else parentFolder.children.Add(snap.node);
                }
            }
            nativeSyncedBits = avatarParams.Where(p => p != null && !IsStudioOwnedParamName(p.name)).Sum(p => p.BitCost);

            // Восстанавливаем текущую открытую папку после удаления/обновления (если папка опустела — поднимаемся на уровень выше!)
            if (prevNavKeys.Count > 0)
            {
                RadialMenuNode cursor = rootMenu;
                for (int i = 0; i < prevNavKeys.Count; i++)
                {
                    var key = prevNavKeys[i];
                    RadialMenuNode match = cursor.children?.FirstOrDefault(c =>
                        c != null && c.IsFolder &&
                        ((key.menuAsset != null && (c.folderMenuAsset == key.menuAsset || c.nativeSubMenuAsset == key.menuAsset)) ||
                         string.Equals(c.title, key.title, StringComparison.Ordinal)));
                    if (match == null) break;

                    bool isTargetLeafFolder = (i == prevNavKeys.Count - 1);
                    bool hasRealChildren = match.children != null && match.children.Any(x => x != null && x.slotKind != RadialSlotKind.Empty);
                    if (!preserveUnsavedNewNodes && isTargetLeafFolder && !hasRealChildren)
                    {
                        // Папка стала пустой — остаёмся на папку выше (в cursor)!
                        break;
                    }

                    navStack.Add(match);
                    cursor = match;
                }

                int maxIdx = Math.Max(0, (cursor.children?.Count ?? 1) - 1);
                selectedChildIndex = Mathf.Clamp(prevSelectedIdx, 0, maxIdx);
            }
        }

        /// <summary>
        /// Читает корневые меню из активных компонентов VRCFury (FullController.menus с пустым prefix),
        /// чтобы в колесе отображалось 1-в-1 фактическое меню VRChat (включая Dissolve System и др.),
        /// но не вываливались в корень вложенные префабы с непустым prefix!
        /// </summary>
        private static ScriptableObject ExtractMenuAssetFromProperty(SerializedProperty prop)
        {
            if (prop == null) return null;
            if (prop.propertyType == SerializedPropertyType.ObjectReference)
            {
                var sobj = prop.objectReferenceValue as ScriptableObject;
                if (sobj != null && sobj.GetType().Name == "VRCExpressionsMenu") return sobj;
                return null;
            }

            // Универсальный обход обёртки VRCFury (GuidOrObject / Direct / objRef / guid)
            var copy = prop.Copy();
            var end = copy.GetEndProperty();
            bool enter = true;
            while (copy.NextVisible(enter) && !SerializedProperty.EqualContents(copy, end))
            {
                enter = true;
                if (copy.propertyType == SerializedPropertyType.ObjectReference)
                {
                    var sobj = copy.objectReferenceValue as ScriptableObject;
                    if (sobj != null && sobj.GetType().Name == "VRCExpressionsMenu") return sobj;
                }
                else if (copy.propertyType == SerializedPropertyType.String &&
                         (copy.name.IndexOf("guid", StringComparison.OrdinalIgnoreCase) >= 0) &&
                         !string.IsNullOrEmpty(copy.stringValue))
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(copy.stringValue);
                    if (!string.IsNullOrEmpty(assetPath))
                    {
                        var sobj = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
                        if (sobj != null && sobj.GetType().Name == "VRCExpressionsMenu") return sobj;
                    }
                }
            }
            return null;
        }

        private static Texture2D ExtractTexture2DFromProperty(SerializedProperty prop)
        {
            if (prop == null) return null;
            if (prop.propertyType == SerializedPropertyType.ObjectReference)
                return prop.objectReferenceValue as Texture2D;

            var copy = prop.Copy();
            var end = copy.GetEndProperty();
            bool enter = true;
            while (copy.NextVisible(enter) && !SerializedProperty.EqualContents(copy, end))
            {
                enter = true;
                if (copy.propertyType == SerializedPropertyType.ObjectReference &&
                    copy.objectReferenceValue is Texture2D tex)
                {
                    return tex;
                }
                else if (copy.propertyType == SerializedPropertyType.String &&
                         copy.name.IndexOf("guid", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         !string.IsNullOrEmpty(copy.stringValue))
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(copy.stringValue);
                    if (!string.IsNullOrEmpty(assetPath))
                    {
                        var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                        if (loaded != null) return loaded;
                    }
                }
            }
            return null;
        }

        private static void AddUniqueExistingControlNode(RadialMenuNode folder, RadialMenuNode node)
        {
            if (folder == null || node == null) return;
            folder.EnsureChildren();
            string cleanTitle = RadialRichTextUtility.StripRichText(node.title ?? string.Empty).Trim();
            bool exists = folder.children.Any(x =>
                x != null &&
                x.isExistingVrc &&
                x.nativeControlType == node.nativeControlType &&
                string.Equals(RadialRichTextUtility.StripRichText(x.title ?? string.Empty).Trim(), cleanTitle, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.nativeParamName ?? string.Empty, node.nativeParamName ?? string.Empty, StringComparison.Ordinal) &&
                string.Equals(x.nativeSubParamName ?? string.Empty, node.nativeSubParamName ?? string.Empty, StringComparison.Ordinal));
            if (!exists)
                folder.children.Add(node);
        }

        private static RadialMenuNode FindFolderByMenuAsset(RadialMenuNode folder, ScriptableObject targetAsset)
        {
            if (folder == null || targetAsset == null) return null;
            if (folder.folderMenuAsset == targetAsset || folder.nativeSubMenuAsset == targetAsset)
                return folder;
            if (folder.children == null) return null;
            foreach (var c in folder.children)
            {
                if (c != null && c.IsFolder)
                {
                    var found = FindFolderByMenuAsset(c, targetAsset);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static RadialMenuNode EnsureVirtualMenuPath(RadialMenuNode rootFolder, string prefixPath, string srcTag)
        {
            if (rootFolder == null || string.IsNullOrWhiteSpace(prefixPath)) return rootFolder;
            RadialMenuNode cur = rootFolder;
            string[] parts = prefixPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string seg = parts[i].Trim();
                if (string.IsNullOrEmpty(seg)) continue;
                cur.EnsureChildren();
                var existing = cur.children.FirstOrDefault(x =>
                    x != null && x.IsFolder &&
                    string.Equals(RadialRichTextUtility.StripRichText(x.title), seg, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    existing = new RadialMenuNode
                    {
                        title = seg,
                        slotKind = RadialSlotKind.ExistingVrcControl,
                        isExistingVrc = true,
                        isSaved = true,
                        nativeControlType = 103,
                        nativeSourceTag = srcTag
                    };
                    existing.EnsureChildren();
                    cur.children.Add(existing);
                }
                cur = existing;
            }
            return cur;
        }

        private static void ImportMaInstallerIntoFolder(Component installerComp, SerializedObject so, RadialMenuNode targetFolder, HashSet<ScriptableObject> visitedMenus)
        {
            if (installerComp == null || so == null || targetFolder == null) return;
            var maMenu = so.FindProperty("menuToAppend")?.objectReferenceValue as ScriptableObject;
            if (maMenu != null)
            {
                if (!visitedMenus.Contains(maMenu))
                    ReadVrcMenuRecursive(maMenu, targetFolder, "MA", visitedMenus, 0);
                return;
            }

            // Поддержка нового формата Modular Avatar (MA Menu Item / Menu Group без отдельного asset-файла)
            ReadModularAvatarMenuItemsFromGameObject(installerComp.gameObject, targetFolder, visitedMenus, 0, lookForSelfOrChildren: true, visitedGos: new HashSet<GameObject>());
        }

        private static void ReadModularAvatarMenuItemsFromGameObject(
            GameObject go,
            RadialMenuNode targetFolder,
            HashSet<ScriptableObject> visitedMenus,
            int depth,
            bool lookForSelfOrChildren,
            HashSet<GameObject> visitedGos = null)
        {
            if (go == null || targetFolder == null || depth > 6) return;
            if (visitedGos == null) visitedGos = new HashSet<GameObject>();
            if (!visitedGos.Add(go)) return;

            Component directMenuItem = null;
            Component menuGroup = null;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null || (c is Behaviour b && !b.enabled)) continue;
                string typeName = c.GetType().Name;
                if (directMenuItem == null && typeName == "ModularAvatarMenuItem")
                    directMenuItem = c;
                else if (menuGroup == null && typeName == "ModularAvatarMenuGroup")
                    menuGroup = c;
            }

            if (directMenuItem != null)
            {
                var so = new SerializedObject(directMenuItem);
                var ctrlProp = so.FindProperty("Control");
                string labelVal = so.FindProperty("label")?.stringValue;
                string ctrlName = ctrlProp?.FindPropertyRelative("name")?.stringValue;
                string title = !string.IsNullOrWhiteSpace(labelVal) ? labelVal : (!string.IsNullOrWhiteSpace(ctrlName) ? ctrlName : go.name);
                int cType = ctrlProp?.FindPropertyRelative("type")?.intValue ?? 102;
                float cVal = ctrlProp?.FindPropertyRelative("value")?.floatValue ?? 1f;
                Texture2D icon = ctrlProp?.FindPropertyRelative("icon")?.objectReferenceValue as Texture2D;
                string pName = ctrlProp?.FindPropertyRelative("parameter")?.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                var sp = ctrlProp?.FindPropertyRelative("subParameters");
                string subP = (sp != null && sp.isArray && sp.arraySize > 0)
                    ? (sp.GetArrayElementAtIndex(0).FindPropertyRelative("name")?.stringValue ?? string.Empty)
                    : string.Empty;
                var subMenu = ctrlProp?.FindPropertyRelative("subMenu")?.objectReferenceValue as ScriptableObject;
                int menuSource = so.FindProperty("MenuSource")?.intValue ?? 0;

                var node = new RadialMenuNode
                {
                    title = title,
                    slotKind = RadialSlotKind.ExistingVrcControl,
                    customIcon = icon,
                    isExistingVrc = true,
                    isSaved = true,
                    nativeControlType = cType,
                    nativeParamName = pName,
                    nativeSubParamName = subP,
                    nativeControlValue = cVal,
                    nativeSubMenuAsset = subMenu,
                    folderMenuAsset = subMenu,
                    nativeSourceTag = "MA"
                };

                if (cType == 103)
                {
                    node.EnsureChildren();
                    if (menuSource == 1)
                    {
                        var otherGo = so.FindProperty("menuSource_otherObjectChildren")?.objectReferenceValue as GameObject ?? go;
                        foreach (Transform ch in otherGo.transform)
                        {
                            if (ch != null && ch.gameObject.activeInHierarchy)
                                ReadModularAvatarMenuItemsFromGameObject(ch.gameObject, node, visitedMenus, depth + 1, lookForSelfOrChildren: true, visitedGos: visitedGos);
                        }
                    }
                    else if (subMenu != null)
                    {
                        ReadVrcMenuRecursive(subMenu, node, "MA", visitedMenus, depth + 1);
                    }
                }

                AddUniqueExistingControlNode(targetFolder, node);
                return;
            }

            if (menuGroup != null)
            {
                var gSo = new SerializedObject(menuGroup);
                var targetGo = gSo.FindProperty("targetObject")?.objectReferenceValue as GameObject ?? go;
                if (targetGo != null)
                {
                    foreach (Transform ch in targetGo.transform)
                    {
                        if (ch == null || !ch.gameObject.activeInHierarchy) continue;
                        if (HasEnabledComponentNamed(ch.gameObject, "ModularAvatarMenuInstaller")) continue;
                        ReadModularAvatarMenuItemsFromGameObject(ch.gameObject, targetFolder, visitedMenus, depth + 1, lookForSelfOrChildren: true, visitedGos: visitedGos);
                    }
                }
                return;
            }

            if (lookForSelfOrChildren)
            {
                foreach (Transform ch in go.transform)
                {
                    if (ch == null || !ch.gameObject.activeInHierarchy) continue;
                    if (HasEnabledComponentNamed(ch.gameObject, "ModularAvatarMenuInstaller")) continue;
                    ReadModularAvatarMenuItemsFromGameObject(ch.gameObject, targetFolder, visitedMenus, depth + 1, lookForSelfOrChildren: true, visitedGos: visitedGos);
                }
            }
        }

        private static bool HasEnabledComponentNamed(GameObject go, string componentTypeName)
        {
            if (go == null) return false;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c != null && !(c is Behaviour b && !b.enabled) && c.GetType().Name == componentTypeName)
                    return true;
            }
            return false;
        }

        private static bool TryProcessVrcFuryFeatureProperty(SerializedProperty featProp, RadialMenuNode rootFolder, HashSet<ScriptableObject> visited)
        {
            if (featProp == null || rootFolder == null) return false;

            // 1. FullController (content.menus / feature.menus)
            var menusProp = featProp.FindPropertyRelative("menus");
            if (menusProp != null && menusProp.isArray && menusProp.arraySize > 0)
            {
                for (int i = 0; i < menusProp.arraySize; i++)
                {
                    var el = menusProp.GetArrayElementAtIndex(i);
                    string prefix = el.FindPropertyRelative("prefix")?.stringValue ?? string.Empty;
                    var targetFolder = string.IsNullOrWhiteSpace(prefix)
                        ? rootFolder
                        : EnsureVirtualMenuPath(rootFolder, prefix, "VRCFury");

                    var menuObj = ExtractMenuAssetFromProperty(el.FindPropertyRelative("menu") ?? el);
                    if (menuObj != null && !visited.Contains(menuObj))
                        ReadVrcMenuRecursive(menuObj, targetFolder, "VRCFury", visited, 0);
                }
                return true;
            }

            string managedType = featProp.managedReferenceFullTypename ?? string.Empty;
            bool isToggle = managedType.EndsWith(".Toggle", StringComparison.Ordinal) ||
                            string.Equals(managedType, "Toggle", StringComparison.Ordinal);
            bool isPuppet = managedType.EndsWith(".Puppet", StringComparison.Ordinal) ||
                            string.Equals(managedType, "Puppet", StringComparison.Ordinal);
            bool isModes = managedType.EndsWith(".Modes", StringComparison.Ordinal) ||
                           string.Equals(managedType, "Modes", StringComparison.Ordinal);

            // 2. VRCFury Toggle / Puppet (including slider=true -> RadialPuppet 203)
            if (isToggle || isPuppet)
            {
                string rawName = featProp.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                if (string.IsNullOrWhiteSpace(rawName))
                    return true;

                bool isSlider = isPuppet || (featProp.FindPropertyRelative("slider")?.boolValue ?? false);
                int cType = isSlider ? 203 : 102;

                var enableIconProp = featProp.FindPropertyRelative("enableIcon");
                bool useIcon = enableIconProp == null || enableIconProp.boolValue;
                Texture2D icon = useIcon ? ExtractTexture2DFromProperty(featProp.FindPropertyRelative("icon")) : null;

                bool useGlobalParam = featProp.FindPropertyRelative("useGlobalParam")?.boolValue ?? false;
                string paramName = useGlobalParam ? (featProp.FindPropertyRelative("globalParam")?.stringValue ?? string.Empty) : string.Empty;

                string trimmedPath = rawName.Trim().Trim('/');
                if (string.IsNullOrEmpty(trimmedPath))
                    return true;

                RadialMenuNode targetFolder = rootFolder;
                string leafTitle = trimmedPath;
                int lastSlash = trimmedPath.LastIndexOf('/');
                if (lastSlash > 0)
                {
                    string prefix = trimmedPath.Substring(0, lastSlash);
                    leafTitle = trimmedPath.Substring(lastSlash + 1).Trim();
                    targetFolder = EnsureVirtualMenuPath(rootFolder, prefix, "VRCFury");
                }
                if (string.IsNullOrEmpty(leafTitle))
                    return true;

                var node = new RadialMenuNode
                {
                    title = leafTitle,
                    slotKind = RadialSlotKind.ExistingVrcControl,
                    customIcon = icon,
                    isExistingVrc = true,
                    isSaved = true,
                    nativeControlType = cType,
                    nativeParamName = cType == 203 ? string.Empty : paramName,
                    nativeSubParamName = cType == 203 ? paramName : string.Empty,
                    nativeControlValue = 1f,
                    nativeSourceTag = "VRCFury"
                };
                AddUniqueExistingControlNode(targetFolder, node);
                return true;
            }

            // 3. VRCFury Modes (SubMenu with mode entries)
            if (isModes)
            {
                string rawName = featProp.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                if (string.IsNullOrWhiteSpace(rawName))
                    return true;

                var modesFolder = EnsureVirtualMenuPath(rootFolder, rawName.Trim().Trim('/'), "VRCFury");
                var modesProp = featProp.FindPropertyRelative("modes");
                if (modesProp != null && modesProp.isArray)
                {
                    for (int i = 0; i < modesProp.arraySize; i++)
                    {
                        var mEl = modesProp.GetArrayElementAtIndex(i);
                        string modeName = mEl.FindPropertyRelative("name")?.stringValue;
                        if (string.IsNullOrWhiteSpace(modeName))
                            modeName = $"Mode {i + 1}";

                        var node = new RadialMenuNode
                        {
                            title = modeName,
                            slotKind = RadialSlotKind.ExistingVrcControl,
                            isExistingVrc = true,
                            isSaved = true,
                            nativeControlType = 102,
                            nativeControlValue = 1f,
                            nativeSourceTag = "VRCFury"
                        };
                        AddUniqueExistingControlNode(modesFolder, node);
                    }
                }
                return true;
            }

            return false;
        }

        private static void ReadRootLevelVrcFuryMenus(Component vfComp, RadialMenuNode rootFolder, HashSet<ScriptableObject> visited)
        {
            try
            {
                var so = new SerializedObject(vfComp);
                bool handledAny = false;

                var contentProp = so.FindProperty("content");
                if (contentProp != null && TryProcessVrcFuryFeatureProperty(contentProp, rootFolder, visited))
                    handledAny = true;

                var legacyFeatures = so.FindProperty("config.features");
                if (legacyFeatures != null && legacyFeatures.isArray && legacyFeatures.arraySize > 0)
                {
                    for (int i = 0; i < legacyFeatures.arraySize; i++)
                    {
                        if (TryProcessVrcFuryFeatureProperty(legacyFeatures.GetArrayElementAtIndex(i), rootFolder, visited))
                            handledAny = true;
                    }
                }

                if (handledAny)
                    return;

                // Fallback для других версий VRCFury: учитываем prefix / subMenuPath если он есть, вместо того чтобы отбрасывать!
                var it = so.GetIterator();
                bool enter = true;
                string foundPrefix = string.Empty;
                var foundMenus = new List<ScriptableObject>();
                while (it.NextVisible(enter))
                {
                    enter = true;
                    if (it.propertyType == SerializedPropertyType.String &&
                        (it.name == "prefix" || it.name == "menuPrefix" || it.name == "subMenuPath") &&
                        !string.IsNullOrWhiteSpace(it.stringValue) &&
                        string.IsNullOrEmpty(foundPrefix))
                    {
                        foundPrefix = it.stringValue;
                    }
                    else if (it.propertyType == SerializedPropertyType.ObjectReference &&
                             it.objectReferenceValue is ScriptableObject sobj &&
                             sobj.GetType().Name == "VRCExpressionsMenu")
                    {
                        foundMenus.Add(sobj);
                    }
                }
                var fbFolder = string.IsNullOrWhiteSpace(foundPrefix)
                    ? rootFolder
                    : EnsureVirtualMenuPath(rootFolder, foundPrefix, "VRCFury");
                foreach (var m in foundMenus)
                    if (!visited.Contains(m))
                        ReadVrcMenuRecursive(m, fbFolder, "VRCFury", visited, 0);
            }
            catch { }
        }

                private static void ReadVrcMenuRecursive(ScriptableObject asset, RadialMenuNode folder, string srcTag, HashSet<ScriptableObject> visited, int depth)
        {
            if (asset == null || folder == null || depth > 5 || visited.Contains(asset)) return;
            visited.Add(asset);
            folder.EnsureChildren();

            var so = new SerializedObject(asset);
            var ctrls = so.FindProperty("controls");
            if (ctrls == null || !ctrls.isArray) return;

            for (int i = 0; i < ctrls.arraySize; i++)
            {
                var el = ctrls.GetArrayElementAtIndex(i);
                string title = el.FindPropertyRelative("name")?.stringValue ?? $"Item {i + 1}";
                int cType = el.FindPropertyRelative("type")?.intValue ?? 102;
                float cVal = el.FindPropertyRelative("value")?.floatValue ?? 1f;
                Texture2D icon = el.FindPropertyRelative("icon")?.objectReferenceValue as Texture2D;
                string pName = el.FindPropertyRelative("parameter")?.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                var sp = el.FindPropertyRelative("subParameters");
                string subP = (sp != null && sp.isArray && sp.arraySize > 0) ? (sp.GetArrayElementAtIndex(0).FindPropertyRelative("name")?.stringValue ?? string.Empty) : string.Empty;
                var subMenu = el.FindPropertyRelative("subMenu")?.objectReferenceValue as ScriptableObject;

                // Скрываем авто-созданные кругляшки расцветок (RadialMatSwap_*) и их переполненные подменю *_Colors.asset из дерева редактирования
                bool isAutoMatSwapControl =
                    (cType == 203 && !string.IsNullOrEmpty(subP) && subP.StartsWith("RadialMatSwap_", StringComparison.Ordinal)) ||
                    (cType == 103 && subMenu != null && VrcRadialMenuBuilder.IsAutoMaterialSwapOverflowMenu(subMenu));
                if (isAutoMatSwapControl)
                    continue;

                var node = new RadialMenuNode
                {
                    title = title,
                    slotKind = RadialSlotKind.ExistingVrcControl,
                    customIcon = icon,
                    isExistingVrc = true,
                    isSaved = true,
                    nativeSourceMenuAsset = asset,
                    nativeControlIndex = i,
                    nativeControlType = cType,
                    nativeParamName = pName,
                    nativeSubParamName = subP,
                    nativeControlValue = cVal,
                    nativeSubMenuAsset = subMenu,
                    folderMenuAsset = subMenu,
                    nativeSourceTag = srcTag
                };

                if (cType == 103 && subMenu != null)
                    ReadVrcMenuRecursive(subMenu, node, srcTag, visited, depth + 1);

                string plainTitle = RadialRichTextUtility.StripRichText(node.title);
                bool alreadyExists = !string.Equals(srcTag, "VRChat", StringComparison.Ordinal) &&
                    !string.IsNullOrEmpty(plainTitle) && folder.children.Any(x =>
                    {
                        if (x == null || x.slotKind == RadialSlotKind.Empty) return false;
                        if (!string.Equals(RadialRichTextUtility.StripRichText(x.title), plainTitle, StringComparison.OrdinalIgnoreCase))
                            return false;
                        if (cType == 103)
                        {
                            // Два разных подменю с одинаковым названием (например, "Fuwakie" для lilToon и "Fuwakie" для Poiyomi) ОБА должны отображаться!
                            if (subMenu != null && x.nativeSubMenuAsset != null)
                                return x.nativeSubMenuAsset == subMenu;
                            return subMenu == null && x.nativeSubMenuAsset == null && x.nativeControlType == 103;
                        }
                        return x.nativeControlType == cType &&
                               string.Equals(x.nativeParamName ?? string.Empty, pName, StringComparison.Ordinal) &&
                               string.Equals(x.nativeSubParamName ?? string.Empty, subP, StringComparison.Ordinal) &&
                               Mathf.Approximately(x.nativeControlValue, cVal);
                    });
                if (!alreadyExists)
                    folder.children.Add(node);
            }
        }

        private void ReadVrcParamsAsset(ScriptableObject asset, string src, HashSet<string> seen)
        {
            var so = new SerializedObject(asset);
            var list = so.FindProperty("parameters");
            if (list == null || !list.isArray) return;
            for (int i = 0; i < list.arraySize; i++)
            {
                var el = list.GetArrayElementAtIndex(i);
                string n = el.FindPropertyRelative("name")?.stringValue;
                if (string.IsNullOrEmpty(n) || !seen.Add(n)) continue;
                var vt = el.FindPropertyRelative("valueType");
                string vtName = "Bool";
                if (vt != null)
                {
                    if (vt.propertyType == SerializedPropertyType.Enum && vt.enumNames != null && vt.enumValueIndex >= 0 && vt.enumValueIndex < vt.enumNames.Length)
                        vtName = vt.enumNames[vt.enumValueIndex];
                    else vtName = vt.intValue == 0 ? "Int" : (vt.intValue == 1 ? "Float" : "Bool");
                }
                avatarParams.Add(new RadialParamDebugInfo
                {
                    name = n,
                    valueType = vtName,
                    defaultValue = el.FindPropertyRelative("defaultValue")?.floatValue ?? 0f,
                    saved = el.FindPropertyRelative("saved")?.boolValue ?? true,
                    synced = el.FindPropertyRelative("networkSynced")?.boolValue ?? true,
                    source = src
                });
            }
        }

        private void ReadMaParams(Component comp, HashSet<string> seen)
        {
            var so = new SerializedObject(comp);
            var list = so.FindProperty("parameters");
            if (list == null || !list.isArray) return;
            for (int i = 0; i < list.arraySize; i++)
            {
                var el = list.GetArrayElementAtIndex(i);
                bool isPrefix = el.FindPropertyRelative("isPrefix")?.boolValue ?? false;
                if (isPrefix) continue;
                string n = el.FindPropertyRelative("nameOrPrefix")?.stringValue;
                if (string.IsNullOrEmpty(n) || !seen.Add(n)) continue;
                var sp = el.FindPropertyRelative("syncType");
                bool localOnly = el.FindPropertyRelative("localOnly")?.boolValue ?? false;
                string vt = "Bool"; bool synced = !localOnly;
                if (sp != null && sp.propertyType == SerializedPropertyType.Enum && sp.enumNames != null && sp.enumValueIndex >= 0 && sp.enumValueIndex < sp.enumNames.Length)
                {
                    string en = sp.enumNames[sp.enumValueIndex];
                    if (en == "NotSynced") synced = false; else vt = en;
                }
                else if (sp != null)
                {
                    int iv = sp.intValue;
                    if (iv == 0) synced = false;
                    else if (iv == 1) vt = "Int";
                    else if (iv == 2) vt = "Float";
                    else vt = "Bool";
                }
                if (localOnly) synced = false;
                avatarParams.Add(new RadialParamDebugInfo
                {
                    name = n, valueType = vt,
                    defaultValue = el.FindPropertyRelative("defaultValue")?.floatValue ?? 0f,
                    saved = el.FindPropertyRelative("saved")?.boolValue ?? true,
                    synced = synced, source = "MA"
                });
            }
        }

        private void SaveNativeControlToAsset(RadialMenuNode node)
        {
            if (node?.nativeSourceMenuAsset == null || node.nativeControlIndex < 0) return;
            Undo.RecordObject(node.nativeSourceMenuAsset, "Edit VRCExpressionsMenu");
            var so = new SerializedObject(node.nativeSourceMenuAsset);
            var ctrls = so.FindProperty("controls");
            if (ctrls != null && ctrls.isArray && node.nativeControlIndex < ctrls.arraySize)
            {
                var el = ctrls.GetArrayElementAtIndex(node.nativeControlIndex);
                if (el.FindPropertyRelative("name") != null) el.FindPropertyRelative("name").stringValue = node.title;
                if (el.FindPropertyRelative("icon") != null) el.FindPropertyRelative("icon").objectReferenceValue = node.customIcon;
                if (el.FindPropertyRelative("type") != null) el.FindPropertyRelative("type").intValue = node.nativeControlType;
                if (el.FindPropertyRelative("value") != null) el.FindPropertyRelative("value").floatValue = node.nativeControlValue;
                var pObj = el.FindPropertyRelative("parameter");
                if (pObj != null && pObj.FindPropertyRelative("name") != null) pObj.FindPropertyRelative("name").stringValue = node.nativeParamName ?? string.Empty;
                var sp = el.FindPropertyRelative("subParameters");
                if (sp != null && sp.isArray && !string.IsNullOrEmpty(node.nativeSubParamName))
                {
                    if (sp.arraySize == 0) sp.InsertArrayElementAtIndex(0);
                    sp.GetArrayElementAtIndex(0).FindPropertyRelative("name").stringValue = node.nativeSubParamName;
                }
                if (el.FindPropertyRelative("subMenu") != null) el.FindPropertyRelative("subMenu").objectReferenceValue = node.nativeSubMenuAsset;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(node.nativeSourceMenuAsset);
                VrcRadialMenuBuilder.MarkNativeMenuAsUserCustomized(node.nativeSourceMenuAsset);
                AssetDatabase.SaveAssets();
                ShowNotification(new GUIContent(L("Saved!", "Сохранено!", "保存しました！")));
            }
        }

        private void DeleteNativeControlFromAsset(RadialMenuNode node)
        {
            if (node?.nativeSourceMenuAsset == null || node.nativeControlIndex < 0) return;
            if (!EditorUtility.DisplayDialog(L("Delete Control?", "Удалить пункт?", "削除しますか？"),
                    L($"Delete '{RadialRichTextUtility.StripRichText(node.title)}' permanently from '{node.nativeSourceMenuAsset.name}'?",
                      $"Удалить «{RadialRichTextUtility.StripRichText(node.title)}» из «{node.nativeSourceMenuAsset.name}»?",
                      $"「{RadialRichTextUtility.StripRichText(node.title)}」を「{node.nativeSourceMenuAsset.name}」から完全に削除しますか？"),
                    L("Delete", "Удалить", "削除"), L("Cancel", "Отмена", "キャンセル")))
                return;

            Undo.RecordObject(node.nativeSourceMenuAsset, "Delete VRCExpressionsMenu Control");
            var so = new SerializedObject(node.nativeSourceMenuAsset);
            var ctrls = so.FindProperty("controls");
            if (ctrls != null && ctrls.isArray && node.nativeControlIndex < ctrls.arraySize)
            {
                ctrls.DeleteArrayElementAtIndex(node.nativeControlIndex);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(node.nativeSourceMenuAsset);
                VrcRadialMenuBuilder.MarkNativeMenuAsUserCustomized(node.nativeSourceMenuAsset);
                AssetDatabase.SaveAssets();
                RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                ShowNotification(new GUIContent(L("Deleted permanently!", "Удалено навсегда!", "削除しました！")));
            }
        }

        private void DrawPerItemSaveAndClearRow(RadialMenuNode node)
        {
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = avatarRoot != null && !EditorApplication.isPlaying;
            GUI.backgroundColor = node.isSaved ? new Color(0.32f, 0.64f, 0.96f) : new Color(0.38f, 0.84f, 0.58f);
            string lbl = node.isSaved ? L("Saved", "Сохранено", "保存済み") : L("Save", "Сохранить", "保存");
            if (GUILayout.Button(lbl, GUILayout.Height(28)))
            {
                ExecuteBuild(keepSelection: true);
                node.isSaved = true;
            }
            GUI.enabled = true;
            GUI.backgroundColor = new Color(0.90f, 0.42f, 0.42f);
            if (GUILayout.Button(L("Delete", "Удалить", "削除"), GUILayout.Width(96), GUILayout.Height(28)))
            {
                ClearNewNode(node);
            }
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();
        }

        private void DrawScenePreviewToggleButton(List<GameObject> objs)
        {
            if (EditorApplication.isPlaying || objs == null) return;
            var valid = objs.Where(g => g != null).Distinct().ToList();
            if (valid.Count == 0) return;

            bool prevChanged = GUI.changed;
            bool anyVisible = valid.Any(VrcRadialMenuBuilder.IsSafeObjectVisibleInScene);
            var prevBg = GUI.backgroundColor;
            GUI.backgroundColor = anyVisible ? new Color(0.95f, 0.78f, 0.42f) : new Color(0.42f, 0.84f, 0.90f);
            string lbl = anyVisible
                ? L("◎ Hide", "◎ Скрыть", "◎ 非表示")
                : L("◉ Preview", "◉ Показать", "◉ 表示");
            string tip = anyVisible
                ? L("Hide item in Scene View", "Скрыть предмет в Scene для предпросмотра", "Sceneで非表示")
                : L("Show item in Scene View (useful when picking BlendShapes)", "Показать предмет в Scene (удобно для подбора BlendShapes)", "Sceneで表示（BlendShape調整に便利）");
            if (GUILayout.Button(new GUIContent(lbl, tip), EditorStyles.miniButton, GUILayout.Width(84), GUILayout.Height(18)))
            {
                bool targetState = !anyVisible;
                foreach (var go in valid)
                {
                    VrcRadialMenuBuilder.ApplySafeSpawnVisibilityInScene(go, targetState);
                }
                if (avatarRoot != null)
                {
                    lastAvatarMenuSignature = ComputeAvatarMenuSignature(avatarRoot);
                    lastMenuSignatureCheckTime = EditorApplication.timeSinceStartup;
                }
                SceneView.RepaintAll();
            }
            GUI.backgroundColor = prevBg;
            GUI.changed = prevChanged;
        }

        private void EnforceExclusiveDefaultFallback(RadialMenuNode chosen)
        {
            if (chosen == null || CurrentFolder == null || CurrentFolder.children == null) return;
            foreach (var c in CurrentFolder.children)
            {
                if (c != null && c != chosen && c.isDefaultFallbackInFolder)
                {
                    c.isDefaultFallbackInFolder = false;
                    c.isSaved = false;
                }
            }
        }

        private void DiscardAllUnsavedChanges(int count)
        {
            if (avatarRoot == null || EditorApplication.isPlaying) return;
            RestoreBlendShapePreviews();
            RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
            MarkSubtreeSavedRecursive(rootMenu);
            RepaintAllStudioViews();
            ShowNotification(new GUIContent(L(
                $"Cancelled {count} unsaved change(s)",
                $"Отменено несохранённых изменений: {count}",
                $"未保存の変更 {count} 件を取り消しました")));
        }

        private void SaveAllUnsavedInCurrentFolder()
        {
            if (avatarRoot == null || EditorApplication.isPlaying) return;
            var cur = CurrentFolder;
            if (cur != null && cur.children != null)
            {
                foreach (var c in cur.children)
                {
                    if (c != null && c.slotKind == RadialSlotKind.ExistingVrcControl && !c.isSaved &&
                        c.nativeSourceMenuAsset != null && c.nativeControlIndex >= 0)
                    {
                        SaveNativeControlToAsset(c);
                    }
                }
            }
            ExecuteBuild(keepSelection: true);
            MarkSubtreeSavedRecursive(rootMenu);
            RepaintAllStudioViews();
        }

        private static void MarkSubtreeSavedRecursive(RadialMenuNode folder)
        {
            if (folder == null) return;
            folder.isSaved = true;
            if (folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                c.isSaved = true;
                if (c.IsFolder) MarkSubtreeSavedRecursive(c);
            }
        }

        private void ExecuteBuild(bool keepSelection = false)
        {
            if (avatarRoot == null) return;
            RestoreBlendShapePreviews();
            if (!ConfirmLiteUpgradeIfNeeded()) return;
            var summary = VrcRadialMenuBuilder.BuildAll(avatarRoot, outputBaseFolder, rootMenu, avatarParams, ResolveHiddenObjects);
            lastAvatarMenuSignature = ComputeAvatarMenuSignature(avatarRoot);
            lastMenuSignatureCheckTime = EditorApplication.timeSinceStartup;
            if (!keepSelection)
                RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
            else
                MarkSubtreeSavedRecursive(rootMenu);
            ShowNotification(new GUIContent(L(
                $"Saved! Items: {summary.itemsBuilt}, Sliders: {summary.slidersBuilt}, BS: {summary.existingOverridesBuilt}",
                $"Сохранено! Вещей: {summary.itemsBuilt}, Слайдеров: {summary.slidersBuilt}, BS: {summary.existingOverridesBuilt}",
                $"保存完了！({summary.itemsBuilt} / {summary.slidersBuilt} / {summary.existingOverridesBuilt})")));
        }

        private bool ConfirmLiteUpgradeIfNeeded()
        {
            if (avatarRoot == null || rootMenu == null) return true;
            string prefKey = $"VrcRadialStudio_LiteChoice_{VrcRadialMenuBuilder.GetAvatarUniqueId(avatarRoot)}";
            if (EditorPrefs.GetBool(prefKey, false)) return true;

            string liteDir = VrcRadialMenuBuilder.GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder) + "/LiteMaterials";
            if (!Directory.Exists(liteDir)) return true;

            var candidates = new List<RadialMenuNode>();
            void Collect(RadialMenuNode folder)
            {
                if (folder == null) return;
                if (folder != rootMenu && folder.IsFolder && folder.folderMode == RadialFolderMode.Outfits
                    && folder.transitionMode == RadialTransitionMode.Dissolve
                    && folder.dissolveTier == RadialDissolveTier.Auto)
                {
                    var objs = folder.children != null
                        ? folder.children.Where(c => c != null && c.targetObjects != null).SelectMany(c => c.targetObjects).Where(g => g != null).ToList()
                        : new List<GameObject>();
                    var fam = VrcRadialDissolveBridge.DetectShaderFamily(objs);
                    if (VrcRadialDissolveBridge.IsFullInstalledFor(fam))
                        candidates.Add(folder);
                }

                if (folder.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ItemOrOutfit
                        && c.transitionMode == RadialTransitionMode.Dissolve
                        && c.dissolveTier == RadialDissolveTier.Auto)
                    {
                        var fam = VrcRadialDissolveBridge.DetectShaderFamily(c.targetObjects);
                        if (VrcRadialDissolveBridge.IsFullInstalledFor(fam))
                            candidates.Add(c);
                    }
                    else if (c.IsFolder)
                    {
                        Collect(c);
                    }
                }
            }
            Collect(rootMenu);
            if (candidates.Count == 0) return true;

            int choice = EditorUtility.DisplayDialogComplex(
                L("Fuwakie Full Version Detected", "Обнаружена полная версия Fuwakie", "Fuwakie 製品版を検出"),
                L($"This avatar has {candidates.Count} slot(s)/folder(s) previously configured with Basic Dissolve Lite.\n\nUpgrade them to Full Fuwakie or keep them on Lite?",
                  $"На этом аватаре найдено слотов/папок ({candidates.Count} шт.), ранее настроенных на бесплатном Basic Dissolve Lite.\n\nПеревести их на полную версию Fuwakie или оставить на Lite?",
                  $"このアバターには Basic Dissolve Lite で設定されたスロット／フォルダが {candidates.Count} 件あります。\n\n製品版にアップグレードしますか？Liteのまま維持しますか？"),
                L("Upgrade All to Full", "Перевести всё на Full", "すべてFullへ"),
                L("Cancel", "Отмена", "キャンセル"),
                L("Keep Existing on Lite", "Оставить на Lite", "既存のLiteを維持"));

            if (choice == 1) return false;
            var pickedTier = choice == 0 ? RadialDissolveTier.Full : RadialDissolveTier.Lite;
            foreach (var cand in candidates)
                cand.dissolveTier = pickedTier;
            EditorPrefs.SetBool(prefKey, true);
            return true;
        }

        private static bool HasUnsavedChangesRecursive(RadialMenuNode folder)
        {
            if (folder == null) return false;
            if (folder.slotKind != RadialSlotKind.Empty && !folder.isSaved)
                return true;
            if (folder.children == null) return false;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (!c.isSaved) return true;
                if (c.IsFolder && HasUnsavedChangesRecursive(c)) return true;
            }
            return false;
        }

        private void SaveAllUnsavedBeforePlay()
        {
            if (avatarRoot == null || EditorApplication.isPlaying || rootMenu == null) return;
            if (HasUnsavedChangesRecursive(rootMenu) || VrcRadialMenuBuilder.NeedsSilentRevisionRebuildForPhysBones(avatarRoot, outputBaseFolder, rootMenu))
                SaveAllUnsavedInCurrentFolder();
        }

        // ==========================================================================================
        // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ (LIVE PLAY MODE, PREVIEW, HIDE PICKER, GEOMETRY)
        // ==========================================================================================
        private static bool IsVrcAvatarObject(GameObject go)
        {
            if (go == null) return false;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCAvatarDescriptor")
                    return true;
            }
            return false;
        }

        private static GameObject FindParentVrcAvatar(GameObject go)
        {
            Transform t = go != null ? go.transform : null;
            while (t != null)
            {
                if (IsVrcAvatarObject(t.gameObject)) return t.gameObject;
                t = t.parent;
            }
            return null;
        }

        private void HandleDropGameObjects(int childIdx, List<GameObject> dropped)
        {
            var cur = CurrentFolder;
            if (childIdx < 0 || childIdx >= cur.children.Count) return;
            var node = cur.children[childIdx];
            if (node.slotKind == RadialSlotKind.ExistingVrcControl)
            {
                ShowNotification(new GUIContent(L("Drop onto '+ Add' slot!", "Кидай на слот «+ Добавить»!", "「+ 追加」へドロップしてください！")));
                return;
            }

            // Защита от перетаскивания объекта с ДРУГОГО аватара в сцене (частый случай в сценах с 3-4 вариантами аватара!):
            // если в выбранном avatarRoot есть объект с тем же именем — авто-подставляем его; иначе предупреждаем и не создаём пустой слот!
            var resolved = new List<GameObject>();
            int remappedCount = 0;
            int rejectedCount = 0;
            foreach (var g in dropped)
            {
                if (g == null) continue;
                if (avatarRoot == null || g.transform.IsChildOf(avatarRoot.transform))
                {
                    if (!resolved.Contains(g)) resolved.Add(g);
                }
                else
                {
                    Transform match = avatarRoot.transform.Find(g.name);
                    if (match == null)
                    {
                        foreach (var tr in avatarRoot.GetComponentsInChildren<Transform>(true))
                        {
                            if (tr != avatarRoot.transform && string.Equals(tr.name, g.name, StringComparison.Ordinal))
                            {
                                match = tr;
                                break;
                            }
                        }
                    }
                    if (match != null)
                    {
                        if (!resolved.Contains(match.gameObject)) resolved.Add(match.gameObject);
                        remappedCount++;
                    }
                    else
                    {
                        rejectedCount++;
                    }
                }
            }

            if (resolved.Count == 0)
            {
                ShowNotification(new GUIContent(L(
                    $"Object belongs to another avatar! Drop from '{avatarRoot?.name}'.",
                    $"Объект от другого аватара! Перетащи объект из «{avatarRoot?.name}».",
                    $"別のアバターのオブジェクトです！「{avatarRoot?.name}」からドロップしてください。")));
                return;
            }

            if (remappedCount > 0)
            {
                ShowNotification(new GUIContent(L(
                    $"Auto-matched {remappedCount} object(s) inside '{avatarRoot?.name}'!",
                    $"Авто-подставлено из «{avatarRoot?.name}» ({remappedCount} шт.)!",
                    $"「{avatarRoot?.name}」内のオブジェクトに自動紐付けしました ({remappedCount})！")));
            }
            else if (rejectedCount > 0)
            {
                ShowNotification(new GUIContent(L(
                    $"Skipped {rejectedCount} object(s) from another avatar.",
                    $"Пропущено {rejectedCount} чужих объект(а) от другого аватара.",
                    $"別アバターのオブジェクトを {rejectedCount} 件スキップしました。")));
            }

            if (node.slotKind == RadialSlotKind.Empty)
            {
                node.slotKind = RadialSlotKind.ItemOrOutfit;
                node.title = resolved[0].name;
                node.defaultActiveAtSpawn = false;
                node.isDefaultFallbackInFolder = false;
            }
            foreach (var g in resolved)
                if (g != null && !node.targetObjects.Contains(g)) node.targetObjects.Add(g);
            node.isSaved = false;
            selectedChildIndex = childIdx;
            RepaintAllStudioViews();
        }

        private void OpenCapturePopup(Rect r, RadialMenuNode node)
        {
            var found = new List<CaptureBlendShapesPopup.Entry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (node != null && node.targetObjects != null)
            {
                foreach (var go in node.targetObjects)
                {
                    if (go != null)
                        CollectExternalBlendShapesFromScope(go, false, found, seen);
                }
            }

            if (avatarRoot != null)
                CollectExternalBlendShapesFromScope(avatarRoot, true, found, seen);

            foreach (var smr in avatarBlendShapeRenderers)
            {
                if (smr == null || smr.sharedMesh == null || avatarRoot == null) continue;
                string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    float w = smr.GetBlendShapeWeight(i);
                    if (w <= 0.1f) continue;
                    string bsName = smr.sharedMesh.GetBlendShapeName(i);
                    if (!seen.Add(rp + "\n" + bsName)) continue;
                    found.Add(new CaptureBlendShapesPopup.Entry { smr = smr, relPath = rp, bsName = bsName, weight = w, selected = true });
                }
            }

            if (found.Count == 0)
            {
                ShowNotification(new GUIContent(L(
                    "No non-zero or MA Shape Changer BlendShapes found.",
                    "Нет ненулевых BlendShapes или MA Shape Changer в сцене.",
                    "0より大きいBlendShapeおよびMA Shape Changerが見つかりません。")));
                return;
            }

            PopupWindow.Show(r, new CaptureBlendShapesPopup(found, chosen =>
            {
                foreach (var e in chosen)
                {
                    var ex = node.blendShapeRules.FirstOrDefault(x => x != null && x.targetRenderer == e.smr && x.blendShapeName == e.bsName);
                    if (ex != null) ex.valueWhenOn = e.weight;
                    else node.blendShapeRules.Add(new RadialBlendShapeRule { targetRenderer = e.smr, targetRendererPath = e.relPath, blendShapeName = e.bsName, valueWhenOn = e.weight, valueWhenOff = 0f });
                }
                node.isSaved = false;
                RepaintAllStudioViews();
            }));
        }

        private List<CaptureBlendShapesPopup.Entry> GetCachedNodeExternalBlendShapes(RadialMenuNode node)
        {
            if (node == null || avatarRoot == null || node.targetObjects == null || node.targetObjects.Count == 0)
            {
                cachedNodeExternalBs.Clear();
                cachedExternalBsNode = node;
                return cachedNodeExternalBs;
            }

            int h = 17;
            for (int i = 0; i < node.targetObjects.Count; i++)
            {
                var go = node.targetObjects[i];
                h = h * 31 + (go != null ? go.GetInstanceID() : 0);
            }

            double now = EditorApplication.timeSinceStartup;
            if (node == cachedExternalBsNode && h == cachedExternalBsTargetHash && (now - cachedExternalBsTime) < 0.6)
                return cachedNodeExternalBs;

            cachedNodeExternalBs.Clear();
            cachedExternalBsNode = node;
            cachedExternalBsTargetHash = h;
            cachedExternalBsTime = now;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var go in node.targetObjects)
            {
                if (go != null)
                    CollectExternalBlendShapesFromScope(go, false, cachedNodeExternalBs, seen);
            }
            return cachedNodeExternalBs;
        }

        private Dictionary<string, string> BuildExternalShapeTagsForRenderer(SkinnedMeshRenderer smr, RadialMenuNode node)
        {
            if (smr == null || avatarRoot == null) return null;
            var all = new List<CaptureBlendShapesPopup.Entry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            if (node != null && node.targetObjects != null)
            {
                foreach (var go in node.targetObjects)
                {
                    if (go != null)
                        CollectExternalBlendShapesFromScope(go, false, all, seen);
                }
            }
            CollectExternalBlendShapesFromScope(avatarRoot, true, all, seen);

            Dictionary<string, string> tags = null;
            foreach (var e in all)
            {
                if (e.smr != smr || string.IsNullOrEmpty(e.bsName) || string.IsNullOrEmpty(e.sourceTag)) continue;
                if (tags == null) tags = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!tags.ContainsKey(e.bsName))
                    tags[e.bsName] = e.isDelete ? e.sourceTag : $"{e.sourceTag}: {e.weight:0}";
            }
            return tags;
        }

        private static GameObject ResolveMaAvatarObjectReference(SerializedProperty objProp, GameObject root)
        {
            if (objProp == null || root == null) return null;
            var targetGo = objProp.FindPropertyRelative("targetObject")?.objectReferenceValue as GameObject;
            if (targetGo != null && targetGo.transform.IsChildOf(root.transform))
                return targetGo;

            string refPath = objProp.FindPropertyRelative("referencePath")?.stringValue;
            if (string.IsNullOrEmpty(refPath)) return null;
            if (refPath == "$$$AVATAR_ROOT$$$") return root;
            Transform foundTf = root.transform.Find(refPath);
            return foundTf != null ? foundTf.gameObject : null;
        }

        private void CollectExternalBlendShapesFromScope(
            GameObject scopeRoot,
            bool requireActiveInHierarchy,
            List<CaptureBlendShapesPopup.Entry> dst,
            HashSet<string> seenKeys)
        {
            if (scopeRoot == null || avatarRoot == null || dst == null || seenKeys == null) return;

            foreach (var comp in scopeRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                if (requireActiveInHierarchy)
                {
                    if (!comp.gameObject.activeInHierarchy) continue;
                    if (comp is Behaviour beh && !beh.enabled) continue;
                }

                string tn = comp.GetType().Name;
                if (tn == "ModularAvatarShapeChanger")
                {
                    var so = new SerializedObject(comp);
                    var shapesProp = so.FindProperty("m_shapes");
                    if (shapesProp == null || !shapesProp.isArray) continue;

                    for (int i = 0; i < shapesProp.arraySize; i++)
                    {
                        var elem = shapesProp.GetArrayElementAtIndex(i);
                        string shapeName = elem.FindPropertyRelative("ShapeName")?.stringValue;
                        if (string.IsNullOrEmpty(shapeName)) continue;

                        int changeType = elem.FindPropertyRelative("ChangeType")?.intValue ?? 0;
                        float rawVal = elem.FindPropertyRelative("Value")?.floatValue ?? 0f;
                        bool isDelete = changeType == 0;
                        if (requireActiveInHierarchy && !isDelete && rawVal <= 0.1f) continue;

                        var targetGo = ResolveMaAvatarObjectReference(elem.FindPropertyRelative("Object"), avatarRoot);
                        var smr = targetGo != null ? targetGo.GetComponent<SkinnedMeshRenderer>() : null;
                        if (smr == null || smr.sharedMesh == null) continue;
                        if (smr.sharedMesh.GetBlendShapeIndex(shapeName) < 0) continue;

                        string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                        if (!seenKeys.Add(rp + "\n" + shapeName)) continue;

                        dst.Add(new CaptureBlendShapesPopup.Entry
                        {
                            smr = smr,
                            relPath = rp,
                            bsName = shapeName,
                            weight = isDelete ? 100f : Mathf.Clamp(rawVal, 0f, 100f),
                            selected = true,
                            sourceTag = isDelete ? "MA Delete" : "MA Shape",
                            isDelete = isDelete
                        });
                    }
                }
                else if (tn == "RemoveMeshByBlendShape")
                {
                    var smr = comp.GetComponent<SkinnedMeshRenderer>();
                    if (smr == null || smr.sharedMesh == null) continue;

                    var so = new SerializedObject(comp);
                    var namesProp = so.FindProperty("blendShapeNames") ?? so.FindProperty("names");
                    if (namesProp == null || !namesProp.isArray) continue;

                    string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                    for (int i = 0; i < namesProp.arraySize; i++)
                    {
                        string shapeName = namesProp.GetArrayElementAtIndex(i)?.stringValue;
                        if (string.IsNullOrEmpty(shapeName) || smr.sharedMesh.GetBlendShapeIndex(shapeName) < 0) continue;
                        if (!seenKeys.Add(rp + "\n" + shapeName)) continue;

                        dst.Add(new CaptureBlendShapesPopup.Entry
                        {
                            smr = smr,
                            relPath = rp,
                            bsName = shapeName,
                            weight = 100f,
                            selected = true,
                            sourceTag = "AAO",
                            isDelete = true
                        });
                    }
                }
                else if (!requireActiveInHierarchy && tn == "ModularAvatarMergeAnimator")
                {
                    var so = new SerializedObject(comp);
                    var ctrl = so.FindProperty("animator")?.objectReferenceValue as RuntimeAnimatorController;
                    if (ctrl == null || ctrl.animationClips == null) continue;

                    foreach (var clip in ctrl.animationClips)
                    {
                        if (clip == null) continue;
                        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                        {
                            if (binding.type != typeof(SkinnedMeshRenderer) ||
                                string.IsNullOrEmpty(binding.propertyName) ||
                                !binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
                                continue;

                            var curve = AnimationUtility.GetEditorCurve(clip, binding);
                            if (curve == null || curve.keys == null || curve.keys.Length == 0) continue;

                            float maxVal = 0f;
                            for (int k = 0; k < curve.keys.Length; k++)
                                maxVal = Mathf.Max(maxVal, curve.keys[k].value);
                            if (maxVal <= 0.1f) continue;

                            Transform tf = string.IsNullOrEmpty(binding.path) ? avatarRoot.transform : avatarRoot.transform.Find(binding.path);
                            var smr = tf != null ? tf.GetComponent<SkinnedMeshRenderer>() : null;
                            if (smr == null || smr.sharedMesh == null) continue;

                            string shapeName = binding.propertyName.Substring("blendShape.".Length);
                            if (smr.sharedMesh.GetBlendShapeIndex(shapeName) < 0) continue;

                            string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                            if (!seenKeys.Add(rp + "\n" + shapeName)) continue;

                            dst.Add(new CaptureBlendShapesPopup.Entry
                            {
                                smr = smr,
                                relPath = rp,
                                bsName = shapeName,
                                weight = Mathf.Clamp(maxVal, 0f, 100f),
                                selected = true,
                                sourceTag = "Outfit FX",
                                isDelete = false
                            });
                        }
                    }
                }
            }
        }

        private void ShowHidePickerMenu(RadialMenuNode curNode)
        {
            var gm = new GenericMenu();
            PopulateHideMenu(gm, rootMenu, "", curNode, 0);
            gm.ShowAsContext();
        }

        private void ShowEnableWhileActivePickerMenu(RadialMenuNode curNode)
        {
            VrcRadialMenuBuilder.EnsureEnableWhileActiveNodesHydrated(rootMenu, curNode);
            var gm = new GenericMenu();
            PopulateNodeToggleMenu(gm, rootMenu, "", curNode, curNode.enableWhileActiveMenuNodes,
                () => VrcRadialMenuBuilder.SyncEnableWhileActiveKeys(rootMenu, curNode), 0);
            gm.ShowAsContext();
        }

        private void ShowDefaultIgnorePickerMenu(RadialMenuNode curNode)
        {
            VrcRadialMenuBuilder.EnsureDefaultIgnoreNodesHydrated(rootMenu, curNode);
            var gm = new GenericMenu();
            PopulateNodeToggleMenu(gm, rootMenu, "", curNode, curNode.defaultIgnoreMenuNodes,
                () => VrcRadialMenuBuilder.SyncDefaultIgnoreKeys(rootMenu, curNode), 0);
            gm.ShowAsContext();
        }

        private void ShowTurnOffPickerMenu(RadialMenuNode curNode)
        {
            VrcRadialMenuBuilder.EnsureTurnOffNodesHydrated(rootMenu, curNode);
            var gm = new GenericMenu();
            PopulateNodeToggleMenu(gm, rootMenu, "", curNode, curNode.turnOffWhenActiveMenuNodes,
                () => VrcRadialMenuBuilder.SyncTurnOffKeys(rootMenu, curNode), 0);
            gm.ShowAsContext();
        }

        private void PopulateNodeToggleMenu(
            GenericMenu gm,
            RadialMenuNode folder,
            string prefix,
            RadialMenuNode curNode,
            List<RadialMenuNode> targetList,
            Action afterToggle,
            int depth)
        {
            if (folder == null || folder.children == null || targetList == null || depth > 8) return;
            foreach (var c in folder.children)
            {
                if (c == null || c == curNode || c.slotKind == RadialSlotKind.Empty) continue;
                string cn = RadialRichTextUtility.StripRichText(c.title).Replace("/", "-");
                if (string.IsNullOrEmpty(cn)) continue;
                string path = string.IsNullOrEmpty(prefix) ? cn : $"{prefix}/{cn}";
                bool has = targetList.Contains(c);
                if (c.IsFolder)
                {
                    var cap = c;
                    string allLabel = L($"[All in folder: {cn}]", $"[Вся папка: {cn}]", $"[フォルダ全体: {cn}]");
                    gm.AddItem(new GUIContent($"{path}/📁 {allLabel}"), has, () =>
                    {
                        if (targetList.Contains(cap)) targetList.Remove(cap);
                        else targetList.Add(cap);
                        afterToggle?.Invoke();
                        curNode.isSaved = false;
                        RepaintAllStudioViews();
                    });
                    gm.AddSeparator($"{path}/");
                    PopulateNodeToggleMenu(gm, c, path, curNode, targetList, afterToggle, depth + 1);
                }
                else
                {
                    var cap = c;
                    gm.AddItem(new GUIContent(path), has, () =>
                    {
                        if (targetList.Contains(cap)) targetList.Remove(cap);
                        else targetList.Add(cap);
                        afterToggle?.Invoke();
                        curNode.isSaved = false;
                        RepaintAllStudioViews();
                    });
                }
            }
        }

        private void PopulateHideMenu(GenericMenu gm, RadialMenuNode folder, string prefix, RadialMenuNode curNode, int depth)
        {
            if (folder == null || folder.children == null || depth > 4) return;
            foreach (var c in folder.children)
            {
                if (c == null || c == curNode || c.slotKind == RadialSlotKind.Empty) continue;
                string cn = RadialRichTextUtility.StripRichText(c.title).Replace("/", "-");
                if (string.IsNullOrEmpty(cn)) continue;
                string path = string.IsNullOrEmpty(prefix) ? cn : $"{prefix}/{cn}";
                bool has = curNode.hideWhileActiveMenuNodes.Contains(c);
                if (c.IsFolder)
                {
                    var cap = c;
                    string allLabel = L($"[All in folder: {cn}]", $"[Вся папка: {cn}]", $"[フォルダ全体: {cn}]");
                    gm.AddItem(new GUIContent($"{path}/📁 {allLabel}"), has, () => { if (!curNode.hideWhileActiveMenuNodes.Contains(cap)) { curNode.hideWhileActiveMenuNodes.Add(cap); curNode.isSaved = false; } RepaintAllStudioViews(); });
                    gm.AddSeparator($"{path}/");
                    PopulateHideMenu(gm, c, path, curNode, depth + 1);
                }
                else
                {
                    var cap = c;
                    gm.AddItem(new GUIContent(path), has, () => { if (!curNode.hideWhileActiveMenuNodes.Contains(cap)) { curNode.hideWhileActiveMenuNodes.Add(cap); curNode.isSaved = false; } RepaintAllStudioViews(); });
                }
            }
        }

        private List<GameObject> ResolveHiddenObjects(RadialMenuNode node)
        {
            var res = new List<GameObject>();
            if (node == null || avatarRoot == null) return res;
            if (node.hideWhileActiveExtraObjects != null)
                foreach (var g in node.hideWhileActiveExtraObjects) if (g != null && !res.Contains(g)) res.Add(g);

            if (node.hideWhileActiveMenuNodes != null)
            {
                var leaves = new List<RadialMenuNode>();
                foreach (var n in node.hideWhileActiveMenuNodes) CollectLeaves(n, leaves);
                var allTr = avatarRoot.GetComponentsInChildren<Transform>(true);
                foreach (var lf in leaves)
                {
                    if (lf == null || lf == node) continue;
                    if (lf.targetObjects != null && lf.targetObjects.Count > 0)
                    {
                        foreach (var g in lf.targetObjects) if (g != null && !res.Contains(g)) res.Add(g);
                    }
                    else
                    {
                        string cn = RadialRichTextUtility.StripRichText(lf.title);
                        if (cn.Length >= 3)
                        {
                            foreach (var tr in allTr)
                                if (tr != null && tr != avatarRoot.transform && tr.GetComponentInChildren<Renderer>(true) != null && tr.name.IndexOf(cn, StringComparison.OrdinalIgnoreCase) >= 0 && !res.Contains(tr.gameObject))
                                    res.Add(tr.gameObject);
                        }
                    }
                }
            }
            if (node.targetObjects != null) res.RemoveAll(g => node.targetObjects.Contains(g));
            return res;
        }

        private static void CollectLeaves(RadialMenuNode n, List<RadialMenuNode> outList)
        {
            if (n == null || n.slotKind == RadialSlotKind.Empty) return;
            if (n.IsFolder && n.children != null) foreach (var c in n.children) CollectLeaves(c, outList);
            else if (!outList.Contains(n)) outList.Add(n);
        }

        private void PreviewBlendShape(SkinnedMeshRenderer smr, string bsName, float w)
        {
            if (smr == null || smr.sharedMesh == null || string.IsNullOrEmpty(bsName)) return;
            int idx = smr.sharedMesh.GetBlendShapeIndex(bsName);
            if (idx < 0) return;
            string key = $"{smr.GetInstanceID()}::{bsName}";
            if (!previewOrigBlendShapes.ContainsKey(key)) { previewOrigBlendShapes[key] = smr.GetBlendShapeWeight(idx); previewBlendShapeRenderers[key] = smr; }
            smr.SetBlendShapeWeight(idx, Mathf.Clamp(w, 0f, 100f));
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Repaint();
        }

        private void RestoreBlendShapePreviews()
        {
            foreach (var kv in previewOrigBlendShapes)
            {
                if (!previewBlendShapeRenderers.TryGetValue(kv.Key, out var smr) || smr == null || smr.sharedMesh == null) continue;
                int sep = kv.Key.IndexOf("::", StringComparison.Ordinal);
                if (sep < 0) continue;
                int idx = smr.sharedMesh.GetBlendShapeIndex(kv.Key.Substring(sep + 2));
                if (idx >= 0) smr.SetBlendShapeWeight(idx, kv.Value);
            }
            previewOrigBlendShapes.Clear();
            previewBlendShapeRenderers.Clear();
            radialSliderPreview01 = 0f;
            RestoreMaterialVariantPreviews();
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Repaint();
        }

        private static void CollectSubtreeVfxParams(RadialMenuNode node, HashSet<string> collected)
        {
            if (node == null || collected == null) return;
            if (!string.IsNullOrEmpty(node.ActiveParameterName))
                collected.Add(node.ActiveParameterName);
            if (!string.IsNullOrEmpty(node.outfitGroupParamName))
                collected.Add(node.outfitGroupParamName);
            if (node.IsFolder && !string.IsNullOrEmpty(node.title))
                collected.Add($"RadialOutfit_{RadialRichTextUtility.SanitizeFileName(node.title)}");
            if (node.children != null)
            {
                foreach (var ch in node.children)
                    CollectSubtreeVfxParams(ch, collected);
            }
        }

        private void ClearNewNode(RadialMenuNode n)
        {
            if (n == null) return;
            RestoreMaterialVariantPreviews();
            VrcRadialMenuBuilder.RestoreBaseMaterialsOnScene(avatarRoot, n);
            if (avatarRoot != null)
            {
                var removedVfxParams = new HashSet<string>(StringComparer.Ordinal);
                CollectSubtreeVfxParams(n, removedVfxParams);
                foreach (var vp in removedVfxParams)
                {
                    VrcRadialDissolveBridge.RemoveRadialVfxObject(avatarRoot, vp);
                    VrcRadialDissolveBridge.RemoveExternalFullRadialVfx(avatarRoot, vp);
                }
            }
            bool wasInVrcMenu = n.nativeSourceMenuAsset != null && n.nativeControlIndex >= 0;
            bool wasBuilt = wasInVrcMenu || n.isSaved || n.folderMenuAsset != null || !string.IsNullOrEmpty(n.resolvedParamName);
            ScriptableObject deletedSubMenu = n.folderMenuAsset;
            string deletedParam = n.ActiveParameterName;
            ScriptableObject parentMenuAsset = CurrentFolder?.folderMenuAsset;

            if (wasInVrcMenu)
            {
                Undo.RecordObject(n.nativeSourceMenuAsset, "Delete Studio Control from VRCExpressionsMenu");
                var so = new SerializedObject(n.nativeSourceMenuAsset);
                var ctrls = so.FindProperty("controls");
                if (ctrls != null && ctrls.isArray && n.nativeControlIndex < ctrls.arraySize)
                {
                    ctrls.DeleteArrayElementAtIndex(n.nativeControlIndex);
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(n.nativeSourceMenuAsset);
                }
            }
            else if (parentMenuAsset != null && (deletedSubMenu != null || !string.IsNullOrEmpty(deletedParam)))
            {
                var soParent = new SerializedObject(parentMenuAsset);
                var ctrls = soParent.FindProperty("controls");
                if (ctrls != null && ctrls.isArray)
                {
                    bool removedAny = false;
                    for (int i = ctrls.arraySize - 1; i >= 0; i--)
                    {
                        var el = ctrls.GetArrayElementAtIndex(i);
                        int cType = el.FindPropertyRelative("type")?.intValue ?? 0;
                        var sm = el.FindPropertyRelative("subMenu")?.objectReferenceValue as ScriptableObject;
                        string ep = el.FindPropertyRelative("parameter")?.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                        var sp = el.FindPropertyRelative("subParameters");
                        string esp = (sp != null && sp.isArray && sp.arraySize > 0)
                            ? (sp.GetArrayElementAtIndex(0).FindPropertyRelative("name")?.stringValue ?? string.Empty)
                            : string.Empty;

                        bool matchFolder = deletedSubMenu != null && cType == 103 && sm == deletedSubMenu;
                        bool matchParam = !string.IsNullOrEmpty(deletedParam) &&
                            (string.Equals(ep, deletedParam, StringComparison.Ordinal) ||
                             string.Equals(esp, deletedParam, StringComparison.Ordinal));
                        if (matchFolder || matchParam)
                        {
                            ctrls.DeleteArrayElementAtIndex(i);
                            removedAny = true;
                        }
                    }
                    if (removedAny)
                    {
                        soParent.ApplyModifiedProperties();
                        EditorUtility.SetDirty(parentMenuAsset);
                    }
                }
            }

            n.slotKind = RadialSlotKind.Empty;
            n.title = "Empty";
            n.resolvedParamName = string.Empty;
            n.customIcon = null;
            n.targetObjects = new List<GameObject>();
            n.targetObjectStates = new List<bool>();
            n.inverseCondition = false;
            n.dissolveTier = RadialDissolveTier.Auto;
            n.blendShapeRules = new List<RadialBlendShapeRule>();
            n.hideWhileActiveMenuNodes = new List<RadialMenuNode>();
            n.hideWhileActiveExtraObjects = new List<GameObject>();
            n.enableWhileActiveMenuNodes = new List<RadialMenuNode>();
            n.enableWhileActiveNodeKeys = new List<string>();
            n.enableWhileActiveExtraObjects = new List<GameObject>();
            n.defaultIgnoreMenuNodes = new List<RadialMenuNode>();
            n.defaultIgnoreNodeKeys = new List<string>();
            n.defaultIgnoreExtraObjects = new List<GameObject>();
            n.turnOffWhenActiveMenuNodes = new List<RadialMenuNode>();
            n.turnOffWhenActiveNodeKeys = new List<string>();
            n.radialControlMode = RadialBlendShapeControlMode.RadialSlider;
            n.materialSwapMenuName = string.Empty;
            n.baseMaterialSnapshot = new List<RadialMaterialSlotEntry>();
            n.materialVariants = new List<RadialMaterialVariant>();
            n.bodyGuardHiddenObjects = new List<GameObject>();
            n.customOnClip = null;
            n.customOffClip = null;
            n.radialBlendShapeName = string.Empty;
            n.outfitGroupParamName = string.Empty;
            n.outfitGroupValue = 0;
            n.isDefaultFallbackInFolder = false;
            n.nativeSourceMenuAsset = null;
            n.nativeSubMenuAsset = null;
            n.folderMenuAsset = null;
            if (n.children != null) n.children.Clear();
            n.nativeControlIndex = -1;
            n.isSaved = false;

            if (wasBuilt && avatarRoot != null)
            {
                ExecuteBuild(keepSelection: false);
            }
        }

        private static bool IsInsideStudioInstaller(Transform tf, Transform rootTf)
        {
            Transform cur = tf;
            while (cur != null)
            {
                if (string.Equals(cur.name, "VrcRadialStudio_Installer", StringComparison.Ordinal))
                    return true;
                if (cur == rootTf) break;
                cur = cur.parent;
            }
            return false;
        }

        private static bool IsStudioOwnedParamName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("RadialItem_", StringComparison.Ordinal)
                || name.StartsWith("RadialOutfit_", StringComparison.Ordinal)
                || name.StartsWith("RadialPool_", StringComparison.Ordinal)
                || name.StartsWith("RadialBS_", StringComparison.Ordinal)
                || name.StartsWith("RadialMatSwap_", StringComparison.Ordinal);
        }

        private static int EstimateNewBits(RadialMenuNode root)
        {
            return EstimateNewBitsRecursive(root, root, new HashSet<string>(StringComparer.Ordinal));
        }

        private static int EstimateNewBitsRecursive(RadialMenuNode folder, RadialMenuNode root, HashSet<string> countedSharedParams)
        {
            if (folder == null || folder.children == null) return 0;
            int bits = 0;

            if (folder.folderMode == RadialFolderMode.Outfits)
            {
                var fbInOutfit = folder.children.FirstOrDefault(c =>
                    c != null && c.slotKind == RadialSlotKind.ItemOrOutfit && c.isDefaultFallbackInFolder);
                var ignoredNodes = new HashSet<RadialMenuNode>();
                var ignoredParams = new HashSet<string>(StringComparer.Ordinal);
                var ignoredObjects = new HashSet<GameObject>();
                if (fbInOutfit != null)
                    VrcRadialMenuBuilder.CollectIgnoredFallbackTargets(root ?? folder, fbInOutfit, ignoredNodes, ignoredParams, ignoredObjects);

                var enabledBySiblingInOutfit = new HashSet<RadialMenuNode>();
                foreach (var src in folder.children)
                {
                    if (src == null || src.slotKind != RadialSlotKind.ItemOrOutfit) continue;
                    var enLeaves = new List<RadialMenuNode>();
                    VrcRadialMenuBuilder.CollectEnableWhileActiveTargets(root ?? folder, src, enLeaves, null);
                    foreach (var lf in enLeaves)
                    {
                        if (lf != null && lf != src && lf != fbInOutfit && folder.children.Contains(lf))
                            enabledBySiblingInOutfit.Add(lf);
                    }
                }

                bool hasSharedOutfitInt = false;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ItemOrOutfit && (c.targetObjects.Any(g => g != null) || c.customOnClip != null || c.blendShapeRules.Count > 0))
                    {
                        bool isIgnoredFromOutfits = fbInOutfit != null && c != fbInOutfit &&
                            (ignoredNodes.Contains(c) ||
                             (!string.IsNullOrEmpty(c.ActiveParameterName) && ignoredParams.Contains(c.ActiveParameterName)) ||
                             (c.targetObjects != null && c.targetObjects.Any(g => g != null && ignoredObjects.Contains(g))));
                        if (c.HasMaterialVariants)
                            bits += 8;
                        else if (isIgnoredFromOutfits || enabledBySiblingInOutfit.Contains(c))
                            bits += 1;
                        else
                            hasSharedOutfitInt = true;
                    }
                    else if (c.slotKind == RadialSlotKind.BlendShapeSlider && c.radialBlendShapeRenderer != null && !string.IsNullOrEmpty(c.radialBlendShapeName))
                    {
                        bits += c.radialControlMode == RadialBlendShapeControlMode.ToggleButton ? 1 : 8;
                    }
                    else if (c.IsFolder)
                    {
                        bits += EstimateNewBitsRecursive(c, root, countedSharedParams);
                    }
                }
                if (hasSharedOutfitInt)
                    bits += 8;
                return bits;
            }

            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (c.slotKind == RadialSlotKind.ItemOrOutfit && (c.targetObjects.Any(g => g != null) || c.customOnClip != null || c.blendShapeRules.Count > 0))
                {
                    if (c.HasMaterialVariants)
                        bits += 8;
                    else if (!string.IsNullOrEmpty(c.outfitGroupParamName) && c.outfitGroupParamName.StartsWith("RadialPool_", StringComparison.Ordinal))
                    {
                        if (countedSharedParams.Add(c.outfitGroupParamName))
                            bits += 8;
                    }
                    else
                        bits += 1;
                }
                else if (c.slotKind == RadialSlotKind.BlendShapeSlider && c.radialBlendShapeRenderer != null && !string.IsNullOrEmpty(c.radialBlendShapeName))
                {
                    bits += c.radialControlMode == RadialBlendShapeControlMode.ToggleButton ? 1 : 8;
                }
                else if (c.IsFolder)
                {
                    bits += EstimateNewBitsRecursive(c, root, countedSharedParams);
                }
            }
            return bits;
        }

        private static string GetSlotIcon(RadialMenuNode n)
        {
            if (n == null) return "";
            if (n.IsFolder) return "📁";
            if (n.slotKind == RadialSlotKind.ItemOrOutfit && n.HasMaterialVariants) return "🎨";
            if (n.slotKind == RadialSlotKind.BlendShapeSlider)
                return n.radialControlMode == RadialBlendShapeControlMode.ToggleButton ? "🎭" : "🎚";
            if (n.slotKind == RadialSlotKind.ExistingVrcControl && n.nativeControlType == 203) return "🎚";
            return "▶";
        }

        private static string GetSubBadge(RadialMenuNode n)
        {
            if (n == null) return "";
            if (n.IsFolder) return "☰";
            if (n.slotKind == RadialSlotKind.ItemOrOutfit && n.HasMaterialVariants) return "⟳";
            if (n.slotKind == RadialSlotKind.BlendShapeSlider)
                return n.radialControlMode == RadialBlendShapeControlMode.ToggleButton ? "▶" : "⟳";
            if (n.slotKind == RadialSlotKind.ExistingVrcControl && n.nativeControlType == 203) return "⟳";
            if (n.slotKind == RadialSlotKind.ExistingVrcControl && (n.nativeControlType == 201 || n.nativeControlType == 202)) return "✛";
            return "▶";
        }

        private static int HitTestDynamicSlice(Vector2 pt, Vector2 center, float innerR, float outerR, int sliceCount)
        {
            if (sliceCount <= 0) return -1;
            Vector2 d = pt - center;
            float dist = d.magnitude;
            if (dist < innerR || dist > outerR) return -1;
            float sa = 360f / sliceCount;
            float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            float sh = (ang + 90f + sa * 0.5f + 360f) % 360f;
            return Mathf.Clamp(Mathf.FloorToInt(sh / sa), 0, sliceCount - 1);
        }

        private static Vector3 AngleToDir(float deg)
        {
            float r = deg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(r), Mathf.Sin(r), 0f);
        }
    }

}
#endif

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VrcRadialMenuStudio
{
    public partial class VrcRadialMenuStudioWindow : EditorWindow
    {
        private bool showMaterialVariantsFoldout = false;
        private string matSwapFeedbackMsg = string.Empty;
        private MessageType matSwapFeedbackType = MessageType.None;

        private int texOptSelectedPresetIdx = 1; // 0:512, 1:1024, 2:2048, 3:4096
        private bool texOptUseCrunch = true;
        private bool showTexOptExceptionsFoldout = false;
        private bool texOptExceptionsDirty = false;
        private GameObject cachedTexOptAvatar = null;
        private List<RadialTextureQualityException> texOptExceptions = new List<RadialTextureQualityException>();
        private RadialMenuNode cachedTexOptNode = null;
        private int cachedTexOptSignature = -1;
        private int cachedTexOptCount = 0;
        private float cachedTexOptVramMb = 0f;

        private RadialMenuNode previewMatSwapNode = null;
        private int previewMatSwapIndex = -1; // 0 = Base, 1..N = variant index + 1
        private readonly Dictionary<Renderer, Material[]> previewOrigRendererMaterials = new Dictionary<Renderer, Material[]>();

        private void DrawMaterialVariantsCard(RadialMenuNode node)
        {
            if (node == null || node.slotKind != RadialSlotKind.ItemOrOutfit) return;
            if (node.baseMaterialSnapshot == null) node.baseMaterialSnapshot = new List<RadialMaterialSlotEntry>();
            if (node.materialVariants == null) node.materialVariants = new List<RadialMaterialVariant>();

            int extraCount = node.materialVariants.Count;
            int totalColors = extraCount > 0 ? extraCount + 1 : 0;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            string foldTitle = totalColors > 0
                ? L($"🎨 Material / Color Variants ({totalColors} • Single Dial 8b)",
                    $"🎨 Варианты материалов / расцветок ({totalColors} • 1 кругляшок 8b)",
                    $"🎨 マテリアル・色違い ({totalColors} • 単一ダイヤル 8b)")
                : L("🎨 Material / Color Variants (Single Radial Dial)",
                    "🎨 Варианты материалов / расцветок (Единый кругляшок)",
                    "🎨 マテリアル・色バリエーション (単一ラジアル)");

            bool prevFoldChanged = GUI.changed;
            bool effectiveOpen = showMaterialVariantsFoldout || extraCount > 0;
            bool nextFold = EditorGUILayout.Foldout(effectiveOpen, foldTitle, true, EditorStyles.foldoutHeader);
            if (nextFold != effectiveOpen)
                showMaterialVariantsFoldout = nextFold;

            if (previewOrigRendererMaterials.Count > 0 && previewMatSwapNode == node)
            {
                GUI.backgroundColor = new Color(1f, 0.82f, 0.52f);
                if (GUILayout.Button(L("⟲ Reset", "⟲ Сброс", "⟲ 戻す"), EditorStyles.miniButton, GUILayout.Width(64)))
                    RestoreMaterialVariantPreviews();
                GUI.backgroundColor = Color.white;
            }
            GUI.changed = prevFoldChanged;
            EditorGUILayout.EndHorizontal();

            if (!effectiveOpen)
            {
                EditorGUILayout.EndVertical();
                return;
            }

            EditorGUILayout.Space(4);
            if (extraCount > 0)
            {
                EditorGUILayout.HelpBox(
                    L("Unified Radial Dial (8 bits total): 0% = Item OFF (hidden/dissolved) • 1–100% = Item ON with selected color.",
                      "Единый кругляшок (всего 8 бит): 0% = вещь ВЫКЛ (снята/растворена) • 1–100% = вещь ВКЛ в выбранной расцветке.",
                      "単一ラジアル (合計8bit): 0% = アイテムOFF • 1–100% = 選択した色でアイテムON。"),
                    MessageType.Info);
            }

            // Зона Drag & Drop (поддерживает Prefab из Project И объекты из Scene Hierarchy, по 1 или пачкой!)
            EditorGUILayout.Space(3);
            Rect dropRect = GUILayoutUtility.GetRect(0f, 44f, GUILayout.ExpandWidth(true));
            bool isHoveringDrop = dropRect.Contains(Event.current.mousePosition) &&
                                  (Event.current.type == EventType.DragUpdated || Event.current.type == EventType.DragPerform);
            Color boxBg = isHoveringDrop ? new Color(0.16f, 0.42f, 0.36f, 0.55f) : new Color(0.14f, 0.17f, 0.21f, 0.65f);
            Color boxBorder = isHoveringDrop ? new Color(0.36f, 0.92f, 0.72f, 0.95f) : new Color(0.32f, 0.42f, 0.50f, 0.75f);
            EditorGUI.DrawRect(dropRect, boxBg);
            EditorGUI.DrawRect(new Rect(dropRect.x, dropRect.y, dropRect.width, 1f), boxBorder);
            EditorGUI.DrawRect(new Rect(dropRect.x, dropRect.yMax - 1f, dropRect.width, 1f), boxBorder);
            EditorGUI.DrawRect(new Rect(dropRect.x, dropRect.y, 1f, dropRect.height), boxBorder);
            EditorGUI.DrawRect(new Rect(dropRect.xMax - 1f, dropRect.y, 1f, dropRect.height), boxBorder);

            GUI.Label(
                new Rect(dropRect.x + 6f, dropRect.y + 3f, dropRect.width - 12f, dropRect.height - 6f),
                L("⬇ Drop color Prefabs (Project) or Objects (Scene) here (single or batch)\nOnly 1 base object stays in avatar hierarchy!",
                  "⬇ Перетащи сюда префабы расцветок (Project) или объекты (Hierarchy) — можно пачкой\nВ иерархии аватара останется только 1 базовый объект!",
                  "⬇ 色違いプレハブ (Project) またはオブジェクト (Hierarchy) をここへD&D（複数可）\nアバター階層には1つのベースのみ残ります！"),
                new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true, normal = { textColor = new Color(0.84f, 0.91f, 0.96f) } });

            Event de = Event.current;
            if (!EditorApplication.isPlaying && (de.type == EventType.DragUpdated || de.type == EventType.DragPerform) && dropRect.Contains(de.mousePosition))
            {
                var droppedGos = DragAndDrop.objectReferences.OfType<GameObject>().Where(g => g != null).Distinct().ToList();
                if (droppedGos.Count > 0)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (de.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        HandleDropMaterialVariants(node, droppedGos);
                    }
                    de.Use();
                }
            }

            if (!string.IsNullOrEmpty(matSwapFeedbackMsg))
            {
                EditorGUILayout.Space(2);
                EditorGUILayout.HelpBox(matSwapFeedbackMsg, matSwapFeedbackType);
            }

            if (extraCount > 0)
            {
                int sectorCount = extraCount + 1;
                float stepPct = 99.5f / sectorCount;
                string SectorHint(int idx)
                {
                    int pStart = idx == 0 ? 1 : Mathf.Max(1, Mathf.RoundToInt(0.5f + idx * stepPct));
                    int pEnd = idx == sectorCount - 1 ? 100 : Mathf.Min(100, Mathf.RoundToInt(0.5f + (idx + 1) * stepPct));
                    return $"({pStart}–{pEnd}%)";
                }

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField(
                    L($"Colors on Dial (0% = OFF • 1–100% = {sectorCount} sectors):",
                      $"Расцветки на кругляшке (0% = ВЫКЛ • 1–100% = {sectorCount} сект.):",
                      $"ダイヤル上の色 (0% = OFF • 1–100% = {sectorCount}種):"),
                    EditorStyles.miniBoldLabel);

                // Вариант 0: Базовый
                bool isBasePrev = previewMatSwapNode == node && previewMatSwapIndex == 0;
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUILayout.Label(L($"#0 • Base {SectorHint(0)}", $"#0 • Базовый {SectorHint(0)}", $"#0 • ベース {SectorHint(0)}"), EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
                bool prevBaseEyeChanged = GUI.changed;
                GUI.backgroundColor = isBasePrev ? new Color(0.40f, 0.88f, 0.62f) : Color.white;
                if (GUILayout.Button(new GUIContent("👁", L("Preview Base materials in Scene", "Показать базовые материалы в сцене", "ベースをプレビュー")), EditorStyles.miniButton, GUILayout.Width(26)))
                {
                    if (isBasePrev) RestoreMaterialVariantPreviews();
                    else PreviewMaterialVariantInScene(node, 0);
                }
                GUI.backgroundColor = Color.white;
                GUI.changed = prevBaseEyeChanged;
                EditorGUILayout.EndHorizontal();

                int remIdx = -1;
                int moveFrom = -1;
                int moveTo = -1;
                for (int i = 0; i < node.materialVariants.Count; i++)
                {
                    var v = node.materialVariants[i];
                    if (v == null) continue;
                    bool isPrev = previewMatSwapNode == node && previewMatSwapIndex == i + 1;

                    EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                    GUILayout.Label($"#{i + 1}", EditorStyles.miniBoldLabel, GUILayout.Width(24));
                    string nextName = EditorGUILayout.TextField(v.name ?? $"Variant {i + 1}");
                    if (nextName != v.name)
                    {
                        v.name = nextName;
                        node.isSaved = false;
                    }
                    GUILayout.Label(SectorHint(i + 1), EditorStyles.miniLabel, GUILayout.Width(58));

                    bool prevEyeChanged = GUI.changed;
                    GUI.backgroundColor = isPrev ? new Color(0.40f, 0.88f, 0.62f) : Color.white;
                    if (GUILayout.Button(new GUIContent("👁", L("Preview this color in Scene View", "Предпросмотр этой расцветки в сцене", "シーンでプレビュー")), EditorStyles.miniButton, GUILayout.Width(26)))
                    {
                        if (isPrev) RestoreMaterialVariantPreviews();
                        else PreviewMaterialVariantInScene(node, i + 1);
                    }
                    GUI.backgroundColor = Color.white;
                    GUI.changed = prevEyeChanged;

                    GUI.enabled = i > 0;
                    if (GUILayout.Button("▲", EditorStyles.miniButton, GUILayout.Width(20))) { moveFrom = i; moveTo = i - 1; }
                    GUI.enabled = i < node.materialVariants.Count - 1;
                    if (GUILayout.Button("▼", EditorStyles.miniButton, GUILayout.Width(20))) { moveFrom = i; moveTo = i + 1; }
                    GUI.enabled = true;

                    GUI.backgroundColor = new Color(0.92f, 0.48f, 0.48f);
                    if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(20))) remIdx = i;
                    GUI.backgroundColor = Color.white;
                    EditorGUILayout.EndHorizontal();
                }

                if (moveFrom >= 0 && moveTo >= 0 && moveFrom != moveTo)
                {
                    RestoreMaterialVariantPreviews();
                    var tmp = node.materialVariants[moveFrom];
                    node.materialVariants[moveFrom] = node.materialVariants[moveTo];
                    node.materialVariants[moveTo] = tmp;
                    node.isSaved = false;
                }
                if (remIdx >= 0)
                {
                    RestoreMaterialVariantPreviews();
                    node.materialVariants.RemoveAt(remIdx);
                    node.isSaved = false;
                }

                EditorGUILayout.BeginHorizontal();
                bool prevRestoreChanged = GUI.changed;
                if (previewOrigRendererMaterials.Count > 0 && previewMatSwapNode == node &&
                    GUILayout.Button(L("⟲ Restore Scene Materials", "⟲ Вернуть исходные в сцене", "⟲ プレビューを戻す"), EditorStyles.miniButton))
                {
                    RestoreMaterialVariantPreviews();
                }
                GUI.changed = prevRestoreChanged;
                GUILayout.FlexibleSpace();
                GUI.backgroundColor = new Color(0.92f, 0.48f, 0.48f);
                if (GUILayout.Button(L("Clear Variants", "Очистить варианты", "全削除"), EditorStyles.miniButton, GUILayout.Width(136)))
                {
                    RestoreMaterialVariantPreviews();
                    node.materialVariants.Clear();
                    node.materialSwapMenuName = string.Empty;
                    matSwapFeedbackMsg = string.Empty;
                    node.isSaved = false;
                }
                GUI.backgroundColor = Color.white;
                EditorGUILayout.EndHorizontal();
            }

            if (extraCount > 0 || (node.targetObjects != null && node.targetObjects.Any(g => g != null)))
                DrawTextureQualityOptimizerSubPanel(node);

            EditorGUILayout.EndVertical();
        }

        private void DrawTextureQualityOptimizerSubPanel(RadialMenuNode node)
        {
            if (node == null) return;
            bool prevGuiChanged = GUI.changed;
            try
            {
            int sig = ((node.targetObjects?.Count ?? 0) * 397) ^ ((node.materialVariants?.Count ?? 0) * 17) ^ (node.baseMaterialSnapshot?.Count ?? 0);
            if (cachedTexOptNode != node || cachedTexOptSignature != sig)
            {
                var slotTexPaths = CollectUniqueTextureAssetPathsForNode(node);
                cachedTexOptCount = slotTexPaths.Count;
                cachedTexOptVramMb = EstimateTexturesVramMb(slotTexPaths);
                cachedTexOptNode = node;
                cachedTexOptSignature = sig;
            }

            EditorGUILayout.Space(5);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                L("🎛 Texture Quality (VRChat Size)", "🎛 Качество текстур (размер VRChat)", "🎛 テクスチャ品質（VRChat容量）"),
                EditorStyles.miniBoldLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label(
                L($"{cachedTexOptCount} tex • ~{cachedTexOptVramMb:F1} MB",
                  $"{cachedTexOptCount} текс. • ~{cachedTexOptVramMb:F1} МБ",
                  $"{cachedTexOptCount}枚 • 約{cachedTexOptVramMb:F1} MB"),
                EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            int[] resPresets = { 512, 1024, 2048, 4096 };
            string[] resLabels = { "512", "1024", "2048", L("4096 (Max)", "4096 (Макс)", "4096 (最大)") };
            texOptSelectedPresetIdx = GUILayout.Toolbar(Mathf.Clamp(texOptSelectedPresetIdx, 0, resPresets.Length - 1), resLabels, GUILayout.Height(19));

            texOptUseCrunch = EditorGUILayout.ToggleLeft(
                L("Crunch compression (smaller download, reversible)",
                  "Crunch-сжатие (сильно уменьшает вес аватара, обратимо)",
                  "Crunch圧縮（容量削減・可逆）"),
                texOptUseCrunch);

            EditorGUILayout.LabelField(
                L("Original textures stay untouched — you can raise or lower quality anytime (auto enables Mip Streaming + Kaiser).",
                  "Исходные файлы текстур не портятся — качество можно как уменьшать, так и возвращать обратно (плюс Mip Streaming и Kaiser).",
                  "元画像は変更されず、いつでも画質を上げ下げできます（Mip Streaming + Kaiser自動有効）。"),
                EditorStyles.wordWrappedMiniLabel);

            int targetRes = resPresets[Mathf.Clamp(texOptSelectedPresetIdx, 0, resPresets.Length - 1)];

            EnsureTexOptExceptionsLoaded();
            DrawTextureQualityExceptionsBlock();

            var excMap = BuildExceptionTextureQualityMap();
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !EditorApplication.isPlaying && cachedTexOptCount > 0;
            GUI.backgroundColor = new Color(0.55f, 0.85f, 0.72f);
            if (GUILayout.Button(L($"Apply to Slot ({targetRes})", $"Применить к слоту ({targetRes})", $"この枠に適用 ({targetRes})"), EditorStyles.miniButton, GUILayout.Height(21)))
            {
                var paths = CollectUniqueTextureAssetPathsForNode(node);
                int excHit = paths.Count(p => excMap.ContainsKey(p));
                int changed = ApplyTextureQualitySettingsWithExceptions(paths, targetRes, texOptUseCrunch, excMap);
                cachedTexOptSignature = -1;
                ShowNotification(new GUIContent(excHit > 0
                    ? L($"Updated {changed}/{paths.Count} textures ({targetRes}px, {excHit} exc.)", $"Обновлено: {changed}/{paths.Count} ({targetRes}px, искл.: {excHit})", $"更新: {changed}/{paths.Count} ({targetRes}px, 例外: {excHit})")
                    : L($"Updated {changed}/{paths.Count} textures ({targetRes}px)", $"Обновлено текстур: {changed}/{paths.Count} ({targetRes}px)", $"テクスチャ更新: {changed}/{paths.Count}")));
            }
            GUI.backgroundColor = new Color(0.68f, 0.82f, 1.0f);
            GUI.enabled = !EditorApplication.isPlaying && avatarRoot != null;
            if (GUILayout.Button(L($"Apply to Whole Avatar ({targetRes})", $"Ко всему аватару ({targetRes})", $"アバター全体 ({targetRes})"), EditorStyles.miniButton, GUILayout.Height(21)))
            {
                var allPaths = CollectAllAvatarTextureAssetPaths();
                int excHit = allPaths.Count(p => excMap.ContainsKey(p));
                string excLineEn = excHit > 0 ? $"\nExceptions preserved: {excHit} texture(s) will use their custom quality." : string.Empty;
                string excLineRu = excHit > 0 ? $"\nИсключения учтены: {excHit} текс. получат своё заданное качество." : string.Empty;
                string excLineJp = excHit > 0 ? $"\n例外設定: {excHit} 枚には個別設定が適用されます。" : string.Empty;
                if (allPaths.Count > 0 && EditorUtility.DisplayDialog(
                    L("Apply Texture Quality to Avatar", "Изменить качество текстур аватара", "アバター全体のテクスチャ品質"),
                    L($"Found {allPaths.Count} texture(s) in Assets on this avatar.\nSet max size = {targetRes}px{(texOptUseCrunch ? " + Crunch" : "")}, Mip Streaming & Kaiser?{excLineEn}",
                      $"Найдено текстур аватара в Assets: {allPaths.Count} шт.\nУстановить макс. размер {targetRes}px{(texOptUseCrunch ? " + Crunch" : "")}, Mip Streaming и Kaiser?{excLineRu}\n\nЭто обратимо — позже можно выбрать другое качество.",
                      $"対象テクスチャ {allPaths.Count} 枚を {targetRes}px{(texOptUseCrunch ? " + Crunch" : "")} に設定しますか？{excLineJp}"),
                    L("Apply", "Применить", "適用"),
                    L("Cancel", "Отмена", "キャンセル")))
                {
                    int changed = ApplyTextureQualitySettingsWithExceptions(allPaths, targetRes, texOptUseCrunch, excMap);
                    texOptExceptionsDirty = false;
                    cachedTexOptSignature = -1;
                    ShowNotification(new GUIContent(excHit > 0
                        ? L($"Avatar updated: {changed}/{allPaths.Count} ({excHit} exc.)", $"Обновлено: {changed}/{allPaths.Count} (искл.: {excHit})", $"更新完了: {changed}/{allPaths.Count} (例外: {excHit})")
                        : L($"Avatar textures updated: {changed}/{allPaths.Count}", $"Обновлено текстур аватара: {changed}/{allPaths.Count}", $"更新完了: {changed}/{allPaths.Count}")));
                }
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            }
            finally
            {
                GUI.changed = prevGuiChanged;
            }
        }

        private static Material ResolveSlotEntryMaterial(RadialMaterialSlotEntry e)
        {
            if (e == null) return null;
            if (e.material != null) return e.material;
            if (!string.IsNullOrEmpty(e.materialGuid))
            {
                string ap = AssetDatabase.GUIDToAssetPath(e.materialGuid);
                if (!string.IsNullOrEmpty(ap))
                {
                    e.material = AssetDatabase.LoadAssetAtPath<Material>(ap);
                    return e.material;
                }
            }
            return null;
        }

        private static void CollectMaterialTexturePaths(Material mat, HashSet<string> outPaths)
        {
            if (mat == null || outPaths == null) return;
            foreach (string propName in mat.GetTexturePropertyNames())
            {
                var tex = mat.GetTexture(propName) as Texture2D;
                if (tex == null) continue;
                string ap = AssetDatabase.GetAssetPath(tex);
                if (string.IsNullOrEmpty(ap) || !ap.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) continue;
                outPaths.Add(ap);
            }
        }

        private static HashSet<string> CollectUniqueTextureAssetPathsForNode(RadialMenuNode node)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (node == null) return set;

            if (node.targetObjects != null)
            {
                foreach (var go in node.targetObjects)
                {
                    if (go == null) continue;
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r?.sharedMaterials == null) continue;
                        foreach (var m in r.sharedMaterials)
                            CollectMaterialTexturePaths(m, set);
                    }
                }
            }
            if (node.baseMaterialSnapshot != null)
            {
                foreach (var e in node.baseMaterialSnapshot)
                    CollectMaterialTexturePaths(ResolveSlotEntryMaterial(e), set);
            }
            if (node.materialVariants != null)
            {
                foreach (var v in node.materialVariants)
                {
                    if (v?.entries == null) continue;
                    foreach (var e in v.entries)
                        CollectMaterialTexturePaths(ResolveSlotEntryMaterial(e), set);
                }
            }
            return set;
        }

        private HashSet<string> CollectAllAvatarTextureAssetPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (avatarRoot != null)
            {
                foreach (var r in avatarRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (r?.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                        CollectMaterialTexturePaths(m, set);
                }
            }

            void WalkNodes(RadialMenuNode folder)
            {
                if (folder?.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ItemOrOutfit)
                    {
                        if (c.baseMaterialSnapshot != null)
                            foreach (var e in c.baseMaterialSnapshot)
                                CollectMaterialTexturePaths(ResolveSlotEntryMaterial(e), set);
                        if (c.materialVariants != null)
                            foreach (var v in c.materialVariants)
                                if (v?.entries != null)
                                    foreach (var e in v.entries)
                                        CollectMaterialTexturePaths(ResolveSlotEntryMaterial(e), set);
                    }
                    else if (c.IsFolder)
                    {
                        WalkNodes(c);
                    }
                }
            }
            WalkNodes(rootMenu);
            return set;
        }

        private static float EstimateTexturesVramMb(IEnumerable<string> assetPaths)
        {
            double totalBytes = 0;
            foreach (string ap in assetPaths)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(ap);
                if (tex == null) continue;
                int w = Mathf.Max(4, tex.width);
                int h = Mathf.Max(4, tex.height);
                var ti = AssetImporter.GetAtPath(ap) as TextureImporter;
                float bpp = 1.0f; // DXT5/BC3/BC7 default compressed
                float mipMult = (ti == null || ti.mipmapEnabled) ? 1.33f : 1.0f;
                if (ti != null)
                {
                    if (ti.textureCompression == TextureImporterCompression.Uncompressed)
                        bpp = 4.0f;
                    else if (!ti.alphaIsTransparency && ti.textureType != TextureImporterType.NormalMap)
                        bpp = 0.5f; // DXT1/BC1 approx
                }
                totalBytes += (double)w * h * bpp * mipMult;
            }
            return (float)(totalBytes / (1024.0 * 1024.0));
        }

        private void EnsureTexOptExceptionsLoaded()
        {
            if (cachedTexOptAvatar != avatarRoot)
            {
                cachedTexOptAvatar = avatarRoot;
                texOptExceptionsDirty = false;
                texOptExceptions = avatarRoot != null
                    ? VrcRadialMenuBuilder.LoadTextureQualityExceptions(avatarRoot, outputBaseFolder)
                    : new List<RadialTextureQualityException>();
            }
            if (texOptExceptions == null)
                texOptExceptions = new List<RadialTextureQualityException>();
        }

        private void DrawTextureQualityExceptionsBlock()
        {
            int[] excSizes = { 512, 1024, 2048, 4096 };
            string[] excLabels = { "512", "1024", "2048", "4096" };

            EditorGUILayout.Space(3);
            EditorGUILayout.BeginHorizontal();
            bool open = showTexOptExceptionsFoldout || texOptExceptions.Count > 0;
            bool nextOpen = EditorGUILayout.Foldout(
                open,
                L($"🛡 Quality Exceptions ({texOptExceptions.Count})",
                  $"🛡 Исключения качества ({texOptExceptions.Count})",
                  $"🛡 画質例外リスト ({texOptExceptions.Count})"),
                true);
            if (nextOpen != open)
                showTexOptExceptionsFoldout = nextOpen;
            if (texOptExceptions.Count > 0)
            {
                GUI.enabled = !EditorApplication.isPlaying;
                GUI.backgroundColor = texOptExceptionsDirty
                    ? new Color(0.36f, 0.88f, 0.56f)
                    : new Color(0.56f, 0.80f, 0.72f);
                string applyExcLbl = texOptExceptionsDirty
                    ? L("Apply *", "Применить *", "適用 *")
                    : L("Apply", "Применить", "適用");
                if (GUILayout.Button(applyExcLbl, EditorStyles.miniButton, GUILayout.Width(86)))
                    ApplyAllExceptionsImmediately();
                GUI.backgroundColor = Color.white;
                GUI.enabled = true;
            }
            EditorGUILayout.EndHorizontal();
            if (!nextOpen) return;

            Rect excDropRect = GUILayoutUtility.GetRect(0f, 34f, GUILayout.ExpandWidth(true));
            Event ee = Event.current;
            bool hoveringExc = excDropRect.Contains(ee.mousePosition) && (ee.type == EventType.DragUpdated || ee.type == EventType.DragPerform);
            EditorGUI.DrawRect(excDropRect, hoveringExc ? new Color(0.18f, 0.40f, 0.34f, 0.55f) : new Color(0.13f, 0.16f, 0.20f, 0.55f));
            Color borderCol = hoveringExc ? new Color(0.36f, 0.90f, 0.72f, 0.9f) : new Color(0.32f, 0.42f, 0.50f, 0.7f);
            EditorGUI.DrawRect(new Rect(excDropRect.x, excDropRect.y, excDropRect.width, 1f), borderCol);
            EditorGUI.DrawRect(new Rect(excDropRect.x, excDropRect.yMax - 1f, excDropRect.width, 1f), borderCol);
            EditorGUI.DrawRect(new Rect(excDropRect.x, excDropRect.y, 1f, excDropRect.height), borderCol);
            EditorGUI.DrawRect(new Rect(excDropRect.xMax - 1f, excDropRect.y, 1f, excDropRect.height), borderCol);
            GUI.Label(
                new Rect(excDropRect.x + 6f, excDropRect.y + 2f, excDropRect.width - 12f, excDropRect.height - 4f),
                L("⬇ Drag & Drop an avatar object (face/hair), Material, or Texture here — then click Apply",
                  "⬇ Перетащи объект аватара (лицо/волосы), материал или текстуру — затем нажми «Применить»",
                  "⬇ オブジェクト・マテリアル・テクスチャをD&Dして「適用」を押してください"),
                new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true, normal = { textColor = new Color(0.84f, 0.90f, 0.95f) } });

            if (!EditorApplication.isPlaying && (ee.type == EventType.DragUpdated || ee.type == EventType.DragPerform) && excDropRect.Contains(ee.mousePosition))
            {
                var dropped = DragAndDrop.objectReferences.Where(o => o is GameObject || o is Material || o is Texture2D).Distinct().ToList();
                if (dropped.Count > 0)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    if (ee.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        bool anyAdded = false;
                        foreach (var obj in dropped)
                        {
                            if (TryAddTextureQualityException(obj, out _))
                                anyAdded = true;
                        }
                        if (anyAdded)
                        {
                            VrcRadialMenuBuilder.SaveTextureQualityExceptions(avatarRoot, outputBaseFolder, texOptExceptions);
                            texOptExceptionsDirty = true;
                        }
                    }
                    ee.Use();
                }
            }

            int remIdx = -1;
            bool modified = false;
            for (int i = 0; i < texOptExceptions.Count; i++)
            {
                var ex = texOptExceptions[i];
                if (ex == null) continue;
                EditorGUILayout.BeginHorizontal();
                string label = string.IsNullOrWhiteSpace(ex.displayName)
                    ? (!string.IsNullOrEmpty(ex.targetObjectPath) ? ex.targetObjectPath : "Asset")
                    : ex.displayName;
                if (GUILayout.Button(new GUIContent("• " + label, ex.targetObjectPath), EditorStyles.miniLabel, GUILayout.ExpandWidth(true)))
                {
                    UnityEngine.Object pingObj = ResolveExceptionObject(ex);
                    if (pingObj != null) EditorGUIUtility.PingObject(pingObj);
                }

                int curResIdx = Array.IndexOf(excSizes, ex.maxSize);
                if (curResIdx < 0) curResIdx = 2; // 2048 default
                int nextResIdx = EditorGUILayout.Popup(curResIdx, excLabels, GUILayout.Width(58));
                if (nextResIdx != curResIdx && nextResIdx >= 0 && nextResIdx < excSizes.Length)
                {
                    ex.maxSize = excSizes[nextResIdx];
                    modified = true;
                }

                GUI.backgroundColor = ex.useCrunch ? new Color(0.45f, 0.78f, 0.96f) : new Color(0.68f, 0.70f, 0.72f);
                bool nextCrunch = GUILayout.Toggle(
                    ex.useCrunch,
                    new GUIContent(ex.useCrunch ? L("Crunch", "Сжатие", "圧縮") : L("Sharp", "Чётко", "原質"),
                        ex.useCrunch
                            ? L("Extra Crunch compression ON: smaller VRChat avatar file size, slightly softer fine details. Click to turn OFF for full sharpness.",
                                "Доп. сжатие Crunch ВКЛ: сильно уменьшает вес аватара в МБ для VRChat, но слегка снижает чёткость мелких деталей. Нажми, чтобы вернуть максимальную чёткость.",
                                "Crunch圧縮ON（容量削減）。クリックでオリジナル品質へ。")
                            : L("No extra compression: maximum original texture sharpness (larger file size). Click to enable Crunch.",
                                "Без доп. сжатия: максимальная исходная чёткость текстуры (вес аватара больше). Нажми, чтобы включить сжатие Crunch.",
                                "圧縮なし（オリジナル最大画質）。")),
                    EditorStyles.miniButton,
                    GUILayout.Width(58));
                GUI.backgroundColor = Color.white;
                if (nextCrunch != ex.useCrunch)
                {
                    ex.useCrunch = nextCrunch;
                    modified = true;
                }

                GUI.backgroundColor = new Color(0.92f, 0.48f, 0.48f);
                if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(20)))
                    remIdx = i;
                GUI.backgroundColor = Color.white;
                EditorGUILayout.EndHorizontal();
            }

            if (remIdx >= 0)
            {
                texOptExceptions.RemoveAt(remIdx);
                modified = true;
            }
            if (modified)
            {
                VrcRadialMenuBuilder.SaveTextureQualityExceptions(avatarRoot, outputBaseFolder, texOptExceptions);
                texOptExceptionsDirty = true;
            }
        }

        private UnityEngine.Object ResolveExceptionObject(RadialTextureQualityException ex)
        {
            if (ex == null) return null;
            if (!string.IsNullOrEmpty(ex.targetObjectPath) && avatarRoot != null)
            {
                var tr = avatarRoot.transform.Find(ex.targetObjectPath);
                if (tr != null) return tr.gameObject;
            }
            if (!string.IsNullOrEmpty(ex.targetAssetGuid))
            {
                string ap = AssetDatabase.GUIDToAssetPath(ex.targetAssetGuid);
                if (!string.IsNullOrEmpty(ap)) return AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ap);
            }
            return null;
        }

        private bool TryAddTextureQualityException(UnityEngine.Object obj, out RadialTextureQualityException created)
        {
            created = null;
            if (obj == null) return false;
            if (obj is GameObject go)
            {
                if (avatarRoot != null && go != avatarRoot && go.transform.IsChildOf(avatarRoot.transform))
                {
                    string rp = AnimationUtility.CalculateTransformPath(go.transform, avatarRoot.transform);
                    if (texOptExceptions.Any(e => e != null && string.Equals(e.targetObjectPath, rp, StringComparison.Ordinal)))
                        return false;
                    created = new RadialTextureQualityException
                    {
                        targetObjectPath = rp,
                        displayName = go.name,
                        maxSize = 2048,
                        useCrunch = false
                    };
                    texOptExceptions.Add(created);
                    return true;
                }
                string goPath = AssetDatabase.GetAssetPath(go);
                if (!string.IsNullOrEmpty(goPath))
                {
                    string guid = AssetDatabase.AssetPathToGUID(goPath);
                    if (!string.IsNullOrEmpty(guid) && !texOptExceptions.Any(e => e != null && string.Equals(e.targetAssetGuid, guid, StringComparison.Ordinal)))
                    {
                        created = new RadialTextureQualityException
                        {
                            targetAssetGuid = guid,
                            displayName = go.name,
                            maxSize = 2048,
                            useCrunch = false
                        };
                        texOptExceptions.Add(created);
                        return true;
                    }
                }
                ShowNotification(new GUIContent(L("Drop an object belonging to this avatar!", "Перетащи объект от этого аватара!", "このアバターのオブジェクトを指定してください！")));
                return false;
            }

            if (obj is Material || obj is Texture2D)
            {
                string ap = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(ap) || !ap.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return false;
                string guid = AssetDatabase.AssetPathToGUID(ap);
                if (string.IsNullOrEmpty(guid)) return false;
                if (texOptExceptions.Any(e => e != null && string.Equals(e.targetAssetGuid, guid, StringComparison.Ordinal)))
                    return false;
                created = new RadialTextureQualityException
                {
                    targetAssetGuid = guid,
                    displayName = obj.name,
                    maxSize = 2048,
                    useCrunch = false
                };
                texOptExceptions.Add(created);
                return true;
            }
            return false;
        }

        private HashSet<string> CollectTexturePathsForException(RadialTextureQualityException ex)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ex == null) return paths;

            if (!string.IsNullOrEmpty(ex.targetObjectPath) && avatarRoot != null)
            {
                var tr = avatarRoot.transform.Find(ex.targetObjectPath);
                if (tr != null)
                {
                    foreach (var r in tr.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r?.sharedMaterials == null) continue;
                        foreach (var m in r.sharedMaterials)
                            CollectMaterialTexturePaths(m, paths);
                    }
                }

                // Учитываем также текстуры всех вариантов расцветок для этого объекта (с загрузкой по GUID!)
                void CollectSnapshotForPath(RadialMenuNode folder)
                {
                    if (folder?.children == null) return;
                    foreach (var c in folder.children)
                    {
                        if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                        if (c.slotKind == RadialSlotKind.ItemOrOutfit)
                        {
                            bool matchesPath = (c.baseMaterialSnapshot != null && c.baseMaterialSnapshot.Any(e => e != null && !string.IsNullOrEmpty(e.rendererPath) && (e.rendererPath == ex.targetObjectPath || e.rendererPath.StartsWith(ex.targetObjectPath + "/", StringComparison.Ordinal))))
                                || (c.targetObjects != null && avatarRoot != null && c.targetObjects.Any(g => g != null && (AnimationUtility.CalculateTransformPath(g.transform, avatarRoot.transform) == ex.targetObjectPath || AnimationUtility.CalculateTransformPath(g.transform, avatarRoot.transform).StartsWith(ex.targetObjectPath + "/", StringComparison.Ordinal))));
                            if (matchesPath || (tr != null && c.targetObjects != null && c.targetObjects.Any(g => g != null && tr.IsChildOf(g.transform))))
                            {
                                if (c.baseMaterialSnapshot != null)
                                    foreach (var e in c.baseMaterialSnapshot)
                                        if (e != null && (string.IsNullOrEmpty(e.rendererPath) || e.rendererPath == ex.targetObjectPath || e.rendererPath.StartsWith(ex.targetObjectPath + "/", StringComparison.Ordinal)))
                                            CollectMaterialTexturePaths(ResolveSlotEntryMaterial(e), paths);
                                if (c.materialVariants != null)
                                    foreach (var v in c.materialVariants)
                                        if (v?.entries != null)
                                            foreach (var e in v.entries)
                                                if (e != null && (string.IsNullOrEmpty(e.rendererPath) || e.rendererPath == ex.targetObjectPath || e.rendererPath.StartsWith(ex.targetObjectPath + "/", StringComparison.Ordinal)))
                                                    CollectMaterialTexturePaths(ResolveSlotEntryMaterial(e), paths);
                            }
                        }
                        else if (c.IsFolder) CollectSnapshotForPath(c);
                    }
                }
                CollectSnapshotForPath(rootMenu);
            }
            else if (!string.IsNullOrEmpty(ex.targetAssetGuid))
            {
                string ap = AssetDatabase.GUIDToAssetPath(ex.targetAssetGuid);
                if (!string.IsNullOrEmpty(ap))
                {
                    var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ap);
                    if (asset is Texture2D)
                        paths.Add(ap);
                    else if (asset is Material mat)
                        CollectMaterialTexturePaths(mat, paths);
                    else if (asset is GameObject prefab)
                    {
                        foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r?.sharedMaterials == null) continue;
                            foreach (var m in r.sharedMaterials)
                                CollectMaterialTexturePaths(m, paths);
                        }
                    }
                }
            }
            return paths;
        }

        private void ApplySingleExceptionImmediately(RadialTextureQualityException ex)
        {
            if (ex == null || EditorApplication.isPlaying) return;
            var paths = CollectTexturePathsForException(ex);
            if (paths.Count == 0) return;

            int changed = ApplyTextureQualitySettingsWithExceptions(paths, ex.maxSize, ex.useCrunch, null);
            cachedTexOptSignature = -1;
            string name = string.IsNullOrWhiteSpace(ex.displayName) ? ex.targetObjectPath : ex.displayName;
            string crLbl = ex.useCrunch ? "+Crunch" : L("No Crunch", "без Crunch", "Crunch無");
            ShowNotification(new GUIContent(L(
                $"{name}: {changed}/{paths.Count} tex → {ex.maxSize}px ({crLbl})",
                $"{name}: {changed}/{paths.Count} текс. → {ex.maxSize}px ({crLbl})",
                $"{name}: {changed}/{paths.Count}枚 → {ex.maxSize}px ({crLbl})")));
        }

        private void ApplyAllExceptionsImmediately()
        {
            if (texOptExceptions == null || texOptExceptions.Count == 0 || EditorApplication.isPlaying) return;
            var excMap = BuildExceptionTextureQualityMap();
            if (excMap.Count == 0) return;
            int changed = ApplyTextureQualitySettingsWithExceptions(excMap.Keys, 2048, false, excMap);
            texOptExceptionsDirty = false;
            cachedTexOptSignature = -1;
            ShowNotification(new GUIContent(L(
                $"Exceptions applied: {changed}/{excMap.Count} textures updated",
                $"Исключения применены: обновлено {changed}/{excMap.Count} текс.",
                $"例外を適用しました: {changed}/{excMap.Count} 枚更新")));
        }

        private Dictionary<string, (int maxSize, bool useCrunch)> BuildExceptionTextureQualityMap()
        {
            var map = new Dictionary<string, (int maxSize, bool useCrunch)>(StringComparer.OrdinalIgnoreCase);
            if (texOptExceptions == null || texOptExceptions.Count == 0) return map;

            void RegisterPath(string ap, int maxSize, bool useCrunch)
            {
                if (string.IsNullOrEmpty(ap) || !ap.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return;
                if (map.TryGetValue(ap, out var cur))
                    map[ap] = (Mathf.Max(cur.maxSize, maxSize), cur.useCrunch && useCrunch);
                else
                    map[ap] = (maxSize, useCrunch);
            }

            foreach (var ex in texOptExceptions)
            {
                if (ex == null) continue;
                var paths = CollectTexturePathsForException(ex);
                foreach (var p in paths)
                    RegisterPath(p, ex.maxSize, ex.useCrunch);
            }
            return map;
        }

        private static int ApplyTextureQualitySettingsWithExceptions(
            IEnumerable<string> assetPaths,
            int globalMaxSize,
            bool globalUseCrunch,
            Dictionary<string, (int maxSize, bool useCrunch)> exceptionMap)
        {
            var list = assetPaths?.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list == null || list.Count == 0) return 0;

            int updated = 0;
            try
            {
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < list.Count; i++)
                {
                    string ap = list[i];
                    EditorUtility.DisplayProgressBar(
                        "Texture Quality Optimizer",
                        $"{i + 1}/{list.Count}: {System.IO.Path.GetFileName(ap)}",
                        (float)(i + 1) / list.Count);

                    if (!(AssetImporter.GetAtPath(ap) is TextureImporter ti)) continue;

                    int maxSize = globalMaxSize;
                    bool useCrunch = globalUseCrunch;
                    if (exceptionMap != null && exceptionMap.TryGetValue(ap, out var excSpec))
                    {
                        maxSize = excSpec.maxSize;
                        useCrunch = excSpec.useCrunch;
                    }

                    bool isNormal = ti.textureType == TextureImporterType.NormalMap;
                    bool targetCrunch = useCrunch && !isNormal;
                    int targetQual = targetCrunch ? 80 : 50;

                    var defPs = ti.GetDefaultPlatformTextureSettings();
                    var pcPs = ti.GetPlatformTextureSettings("Standalone");

                    bool defChanged =
                        defPs.maxTextureSize != maxSize ||
                        defPs.textureCompression != TextureImporterCompression.Compressed ||
                        defPs.crunchedCompression != targetCrunch ||
                        (targetCrunch && defPs.compressionQuality != targetQual);

                    bool pcChanged = pcPs.overridden && (
                        pcPs.maxTextureSize != maxSize ||
                        pcPs.textureCompression != TextureImporterCompression.Compressed ||
                        pcPs.crunchedCompression != targetCrunch ||
                        (targetCrunch && pcPs.compressionQuality != targetQual));

                    bool changed =
                        ti.maxTextureSize != maxSize ||
                        !ti.mipmapEnabled ||
                        !ti.streamingMipmaps ||
                        ti.mipmapFilter != TextureImporterMipFilter.KaiserFilter ||
                        ti.textureCompression != TextureImporterCompression.Compressed ||
                        ti.crunchedCompression != targetCrunch ||
                        (targetCrunch && ti.compressionQuality != targetQual) ||
                        defChanged ||
                        pcChanged;

                    if (!changed) continue;

                    ti.maxTextureSize = maxSize;
                    ti.mipmapEnabled = true;
                    ti.streamingMipmaps = true;
                    ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
                    ti.textureCompression = TextureImporterCompression.Compressed;
                    ti.crunchedCompression = targetCrunch;
                    ti.compressionQuality = targetQual;

                    defPs.maxTextureSize = maxSize;
                    defPs.textureCompression = TextureImporterCompression.Compressed;
                    defPs.crunchedCompression = targetCrunch;
                    defPs.compressionQuality = targetQual;
                    ti.SetPlatformTextureSettings(defPs);

                    if (pcPs.overridden)
                    {
                        pcPs.maxTextureSize = maxSize;
                        pcPs.textureCompression = TextureImporterCompression.Compressed;
                        pcPs.crunchedCompression = targetCrunch;
                        pcPs.compressionQuality = targetQual;
                        ti.SetPlatformTextureSettings(pcPs);
                    }

                    ti.SaveAndReimport();
                    updated++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
                if (updated > 0)
                {
                    AssetDatabase.Refresh();
                    SceneView.RepaintAll();
                }
            }
            return updated;
        }

        private static int ApplyTextureQualitySettings(IEnumerable<string> assetPaths, int maxSize, bool useCrunch) =>
            ApplyTextureQualitySettingsWithExceptions(assetPaths, maxSize, useCrunch, null);

        private void HandleDropMaterialVariants(RadialMenuNode node, List<GameObject> droppedGos)
        {
            if (node == null || droppedGos == null || droppedGos.Count == 0) return;
            showMaterialVariantsFoldout = true;

            int added = 0;
            var failures = new List<string>();
            foreach (var cand in droppedGos)
            {
                if (VrcRadialMenuBuilder.TryExtractMaterialVariantFromObject(avatarRoot, node, cand, out var variant, out string err))
                {
                    // Делаем имя варианта уникальным в списке
                    string baseTitle = variant.name;
                    int suffix = 2;
                    while (node.materialVariants.Any(x => x != null && string.Equals(x.name, variant.name, StringComparison.OrdinalIgnoreCase)))
                        variant.name = $"{baseTitle} ({suffix++})";

                    node.materialVariants.Add(variant);
                    added++;
                }
                else if (!string.IsNullOrEmpty(err))
                {
                    failures.Add(err);
                }
            }

            if (added > 0)
            {
                node.isSaved = false;
                if (failures.Count == 0)
                {
                    matSwapFeedbackMsg = L(
                        $"Added {added} color variant(s). Click Save to build the Radial Dial.",
                        $"Добавлено вариантов расцветки: {added}. Нажми «Сохранить», чтобы собрать кругляшок и FX.",
                        $"色バリエーションを {added} 件追加しました。「保存」でメニューとFXを生成します。");
                    matSwapFeedbackType = MessageType.Info;
                }
                else
                {
                    matSwapFeedbackMsg = L(
                        $"Added {added} variant(s), skipped {failures.Count}:\n{failures[0]}",
                        $"Добавлено: {added}, пропущено: {failures.Count}:\n{failures[0]}",
                        $"追加: {added} 件 / スキップ: {failures.Count} 件:\n{failures[0]}");
                    matSwapFeedbackType = MessageType.Warning;
                }
                RepaintAllStudioViews();
            }
            else if (failures.Count > 0)
            {
                matSwapFeedbackMsg = string.Join("\n", failures.Take(2));
                matSwapFeedbackType = MessageType.Warning;
                RepaintAllStudioViews();
            }
        }

        private void PreviewMaterialVariantInScene(RadialMenuNode node, int variantIndex)
        {
            if (avatarRoot == null || node == null) return;
            VrcRadialMenuBuilder.CaptureBaseMaterialSnapshot(avatarRoot, node, forceRefresh: false);

            List<RadialMaterialSlotEntry> targetEntries = null;
            if (variantIndex == 0)
            {
                targetEntries = node.baseMaterialSnapshot;
            }
            else if (variantIndex - 1 >= 0 && variantIndex - 1 < node.materialVariants.Count)
            {
                var v = node.materialVariants[variantIndex - 1];
                targetEntries = new List<RadialMaterialSlotEntry>(node.baseMaterialSnapshot);
                if (v?.entries != null)
                {
                    foreach (var ve in v.entries)
                    {
                        if (ve == null) continue;
                        int idx = targetEntries.FindIndex(x => x.rendererPath == ve.rendererPath && x.slotIndex == ve.slotIndex);
                        if (idx >= 0) targetEntries[idx] = ve;
                        else targetEntries.Add(ve);
                    }
                }
            }
            if (targetEntries == null || targetEntries.Count == 0) return;

            var byPath = targetEntries.GroupBy(e => e.rendererPath);
            foreach (var grp in byPath)
            {
                if (string.IsNullOrEmpty(grp.Key)) continue;
                var tr = avatarRoot.transform.Find(grp.Key);
                if (tr == null) continue;
                var r = tr.GetComponent<Renderer>();
                if (r == null) continue;

                if (!previewOrigRendererMaterials.ContainsKey(r))
                    previewOrigRendererMaterials[r] = (Material[])r.sharedMaterials.Clone();

                var mats = r.sharedMaterials;
                foreach (var entry in grp)
                {
                    if (entry.slotIndex >= 0 && entry.slotIndex < mats.Length && entry.material != null)
                        mats[entry.slotIndex] = entry.material;
                }
                r.sharedMaterials = mats;
            }

            previewMatSwapNode = node;
            previewMatSwapIndex = variantIndex;
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Repaint();
        }

        private void RestoreMaterialVariantPreviews()
        {
            foreach (var kv in previewOrigRendererMaterials)
            {
                if (kv.Key == null || kv.Value == null) continue;
                kv.Key.sharedMaterials = kv.Value;
            }
            previewOrigRendererMaterials.Clear();
            previewMatSwapNode = null;
            previewMatSwapIndex = -1;
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Repaint();
        }
    }
}
#endif

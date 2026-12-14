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
        // ==========================================================================================
        // ЛЕВАЯ ПАНЕЛЬ: ДЕРЕВО МЕНЮ + ПАРАМЕТРЫ DEBUG
        // ==========================================================================================
        private void DrawLeftPanel()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(leftPanelWidth), GUILayout.ExpandHeight(true));
            leftTabIndex = GUILayout.Toolbar(leftTabIndex, new[]
            {
                L("☰ Menu Tree", "☰ Дерево меню", "☰ メニュー"),
                L($"⚙ Params ({avatarParams.Count})", $"⚙ Параметры ({avatarParams.Count})", $"⚙ パラメータ ({avatarParams.Count})")
            }, GUILayout.Height(22));
            EditorGUILayout.Space(4);

            if (leftTabIndex == 0)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
                treeSearch = EditorGUILayout.TextField(treeSearch, EditorStyles.toolbarSearchField);
                if (GUILayout.Button("×", EditorStyles.toolbarButton, GUILayout.Width(18))) treeSearch = string.Empty;
                if (GUILayout.Button(new GUIContent("▾", L("Expand All", "Развернуть все", "全展開")), EditorStyles.toolbarButton, GUILayout.Width(20)))
                    SetAllFoldersExpanded(rootMenu, true);
                if (GUILayout.Button(new GUIContent("▸", L("Collapse All", "Свернуть все", "全折畳")), EditorStyles.toolbarButton, GUILayout.Width(20)))
                    expandedFolders.Clear();
                EditorGUILayout.EndHorizontal();

                treeScroll = EditorGUILayout.BeginScrollView(treeScroll);
                DrawTreeRecursive(rootMenu, new List<RadialMenuNode> { rootMenu }, 0);
                EditorGUILayout.EndScrollView();
            }
            else
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
                paramSearch = EditorGUILayout.TextField(paramSearch, EditorStyles.toolbarSearchField);
                if (GUILayout.Button("×", EditorStyles.toolbarButton, GUILayout.Width(20))) paramSearch = string.Empty;
                EditorGUILayout.EndHorizontal();

                string q = string.IsNullOrWhiteSpace(paramSearch) ? string.Empty : paramSearch.Trim();
                treeScroll = EditorGUILayout.BeginScrollView(treeScroll);
                foreach (var p in avatarParams)
                {
                    if (!string.IsNullOrEmpty(q) && p.name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                    string tag = p.valueType == "Bool" ? "B" : (p.valueType == "Int" ? "I" : "F");
                    GUILayout.Label($"[{tag}]", EditorStyles.miniBoldLabel, GUILayout.Width(24));
                    GUILayout.Label(new GUIContent(p.name, $"{p.valueType} | {p.BitCost}b | {p.source}"), EditorStyles.miniLabel, GUILayout.ExpandWidth(true));
                    GUILayout.Label($"{p.BitCost}b", EditorStyles.miniLabel, GUILayout.Width(24));
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndVertical();
        }

        private void SetAllFoldersExpanded(RadialMenuNode folder, bool expand)
        {
            if (folder == null || folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || !c.IsFolder) continue;
                if (expand) expandedFolders.Add(c);
                else expandedFolders.Remove(c);
                SetAllFoldersExpanded(c, expand);
            }
        }

        private void DrawTreeRecursive(RadialMenuNode folder, List<RadialMenuNode> path, int depth)
        {
            if (folder == null || folder.children == null) return;
            string q = string.IsNullOrWhiteSpace(treeSearch) ? string.Empty : treeSearch.Trim();
            bool searching = !string.IsNullOrEmpty(q);

            var btnStyle = new GUIStyle(EditorStyles.miniButton)
            {
                alignment = TextAnchor.MiddleLeft,
                richText = true,
                clipping = TextClipping.Clip,
                padding = new RectOffset(6, 4, 2, 2)
            };

            for (int i = 0; i < folder.children.Count; i++)
            {
                var c = folder.children[i];
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;

                bool match = !searching ||
                             RadialRichTextUtility.StripRichText(c.title).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                             c.ActiveParameterName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

                bool hasChildren = c.IsFolder && c.children != null && c.children.Any(x => x != null && x.slotKind != RadialSlotKind.Empty);
                bool isExpanded = searching || expandedFolders.Contains(c);

                if (match)
                {
                    bool isSel = CurrentFolder == folder && selectedChildIndex == i;
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Space(depth * 14);

                    if (c.IsFolder)
                    {
                        if (GUILayout.Button(hasChildren ? (isExpanded ? "▾" : "▸") : "•", EditorStyles.miniLabel, GUILayout.Width(14), GUILayout.Height(20)))
                        {
                            if (expandedFolders.Contains(c)) expandedFolders.Remove(c);
                            else expandedFolders.Add(c);
                        }
                    }
                    else
                    {
                        GUILayout.Space(16);
                    }

                    string badge = c.slotKind == RadialSlotKind.ExistingVrcControl ? $" [{c.NativeTypeBadge}]"
                        : (c.slotKind == RadialSlotKind.BlendShapeSlider
                            ? (c.radialControlMode == RadialBlendShapeControlMode.ToggleButton
                                ? (c.defaultActiveAtSpawn ? " [BS ON]" : " [BS OFF]")
                                : " [0-100%]")
                        : (c.slotKind == RadialSlotKind.SubMenu
                            ? (c.folderMode == RadialFolderMode.Outfits ? L(" [Outfits]", " [Наряды]", " [衣装セット]") : L(" [Clothing]", " [Одежда]", " [衣類]"))
                            : (c.slotKind == RadialSlotKind.ItemOrOutfit
                                ? (c.HasMaterialVariants
                                    ? $" [🎨 {1 + c.materialVariants.Count} • {(c.defaultActiveAtSpawn ? "ON" : "0%")}]"
                                    : (c.defaultActiveAtSpawn ? " [ON]" : " [OFF]"))
                                : "")));

                    GUI.backgroundColor = isSel ? new Color(0.20f, 0.72f, 0.78f) : (c.isExistingVrc ? new Color(0.86f, 0.90f, 0.96f) : new Color(0.82f, 0.98f, 0.88f));
                    string disp = RadialRichTextUtility.FormatRichDisplay(c.title, 20);
                    if (GUILayout.Button($"{GetSlotIcon(c)} {disp}{badge}", btnStyle, GUILayout.Height(21), GUILayout.ExpandWidth(true)))
                    {
                        RestoreBlendShapePreviews();
                        navStack.Clear();
                        navStack.AddRange(path);
                        selectedChildIndex = i;
                    }
                    GUI.backgroundColor = Color.white;
                    EditorGUILayout.EndHorizontal();
                }

                if (hasChildren && isExpanded && depth < 4)
                {
                    var sub = new List<RadialMenuNode>(path) { c };
                    DrawTreeRecursive(c, sub, depth + 1);
                }
            }
        }

        // ==========================================================================================
        // ЦЕНТР: АУТЕНТИЧНОЕ КРУГОВОЕ МЕНЮ VRCHAT (1 СТРАНИЦА, БЕЗ ТОЧКИ-КУРСОРА)
        // ==========================================================================================
        private struct WheelSlotView
        {
            public bool isBack;
            public bool isAdd;
            public int childIndex;
            public RadialMenuNode node;
        }

        private List<WheelSlotView> BuildWheelSlots(RadialMenuNode folder)
        {
            var list = new List<WheelSlotView>();
            if (navStack.Count > 1)
                list.Add(new WheelSlotView { isBack = true, childIndex = -1 });

            int firstEmpty = -1;
            for (int i = 0; i < folder.children.Count; i++)
            {
                var n = folder.children[i];
                if (n != null && n.slotKind != RadialSlotKind.Empty)
                    list.Add(new WheelSlotView { childIndex = i, node = n });
                else if (firstEmpty < 0)
                    firstEmpty = i;
            }

            if (!EditorApplication.isPlaying && list.Count(s => !s.isBack) < 8)
            {
                if (firstEmpty < 0)
                {
                    folder.children.Add(new RadialMenuNode { title = $"Slot {folder.children.Count + 1}", slotKind = RadialSlotKind.Empty });
                    firstEmpty = folder.children.Count - 1;
                }
                list.Add(new WheelSlotView { isAdd = true, childIndex = firstEmpty, node = folder.children[firstEmpty] });
            }

            if (list.Count == 0)
            {
                if (folder.children.Count == 0)
                    folder.children.Add(new RadialMenuNode { title = "Slot 1", slotKind = RadialSlotKind.Empty });
                list.Add(new WheelSlotView { isAdd = true, childIndex = 0, node = folder.children[0] });
            }
            return list;
        }

        private void DrawCenterRadialWheel()
        {
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            Rect area = GUILayoutUtility.GetRect(320f, 360f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawRadialWheelInsideRect(area, Repaint);
            EditorGUILayout.EndVertical();
        }

        private int lastHoveredCenterZone = 0; // 0=none, 1=save(top 75%), 2=cancel(bottom 25%)

        private void DrawRadialWheelInsideRect(Rect area, Action repaintAction)
        {
            EditorGUI.DrawRect(area, new Color(0.10f, 0.12f, 0.14f, 1f));

            var cur = CurrentFolder;
            var slots = BuildWheelSlots(cur);
            int total = slots.Count;
            float sliceAngle = 360f / Mathf.Max(1, total);

            Vector2 center = area.center;
            float outerR = Mathf.Min(area.width, area.height) * 0.44f;
            float innerR = outerR * 0.30f;

            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            int hovIdx = HitTestDynamicSlice(mouse, center, innerR, outerR, total);
            if (hovIdx != lastHoveredVisualIdx) { lastHoveredVisualIdx = hovIdx; if (repaintAction != null) repaintAction(); }
            bool inCenter = Vector2.Distance(mouse, center) <= innerR;

            // Drag & Drop вещей или самого аватара из Hierarchy
            if (!EditorApplication.isPlaying && (e.type == EventType.DragUpdated || e.type == EventType.DragPerform))
            {
                if (area.Contains(mouse))
                {
                    var draggedAll = DragAndDrop.objectReferences.OfType<GameObject>().Where(g => g != null).ToList();
                    GameObject draggedAvatar = draggedAll.FirstOrDefault(IsVrcAvatarObject);

                    // Если аватар ещё не выбран (пустое меню) ИЛИ пользователь перетащил аватар в центр колеса —
                    // назначаем его в поле «Аватар», а не добавляем как вещь в слот!
                    if (draggedAvatar != null && (avatarRoot == null || inCenter))
                    {
                        DragAndDrop.visualMode = DragAndDropVisualMode.Link;
                        dragHoverVisualIdx = -1;
                        if (e.type == EventType.DragPerform)
                        {
                            DragAndDrop.AcceptDrag();
                            avatarRoot = draggedAvatar;
                            RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                            RepaintAllStudioViews();
                        }
                        e.Use();
                    }
                    else if (avatarRoot == null && draggedAll.Count > 0)
                    {
                        // Если меню пустое и перетащили объект без VRCAvatarDescriptor — пробуем найти родительский аватар!
                        GameObject parentAv = draggedAll.Select(FindParentVrcAvatar).FirstOrDefault(a => a != null);
                        if (parentAv != null)
                        {
                            DragAndDrop.visualMode = DragAndDropVisualMode.Link;
                            dragHoverVisualIdx = -1;
                            if (e.type == EventType.DragPerform)
                            {
                                DragAndDrop.AcceptDrag();
                                avatarRoot = parentAv;
                                RebuildUnifiedMenu(preserveUnsavedNewNodes: false);
                                RepaintAllStudioViews();
                            }
                            e.Use();
                        }
                        else
                        {
                            dragHoverVisualIdx = -1;
                        }
                    }
                    else
                    {
                        var dragged = draggedAll.Where(g => g != avatarRoot).ToList();
                        if (dragged.Count > 0 && hovIdx >= 0 && hovIdx < slots.Count && !slots[hovIdx].isBack)
                        {
                            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                            dragHoverVisualIdx = hovIdx;
                            if (e.type == EventType.DragPerform)
                            {
                                DragAndDrop.AcceptDrag();
                                HandleDropGameObjects(slots[hovIdx].childIndex, dragged);
                                dragHoverVisualIdx = -1;
                            }
                            e.Use();
                        }
                        else dragHoverVisualIdx = -1;
                    }
                }
            }
            else if (e.type == EventType.DragExited) dragHoverVisualIdx = -1;

            // Подсчёт несохранённых пунктов в текущей папке (или во всём меню) для центральной кнопки «Сохранить / Отмена»
            int unsavedInFolder = (!EditorApplication.isPlaying && cur.children != null)
                ? cur.children.Count(c => c != null && c.slotKind != RadialSlotKind.Empty && !c.isSaved)
                : 0;
            bool curFolderUnsaved = !EditorApplication.isPlaying && cur != rootMenu && !cur.isSaved;
            int unsavedCenterCount = unsavedInFolder > 0
                ? unsavedInFolder
                : (curFolderUnsaved ? 1 : ((!EditorApplication.isPlaying && HasUnsavedChangesRecursive(rootMenu)) ? 1 : 0));

            // Горизонтальное разделение центрального круга: верхние 75% = «Сохранить», нижние 25% = «Отмена»
            float centerSplitY = center.y + innerR * 0.50f;
            float centerChordHalfW = innerR * 0.8660254f; // sqrt(1 - 0.5^2)
            bool inCenterSave = inCenter && unsavedCenterCount > 0 && mouse.y <= centerSplitY;
            bool inCenterCancel = inCenter && unsavedCenterCount > 0 && mouse.y > centerSplitY;
            int curCenterZone = inCenterCancel ? 2 : (inCenterSave ? 1 : 0);
            if (curCenterZone != lastHoveredCenterZone)
            {
                lastHoveredCenterZone = curCenterZone;
                if (repaintAction != null) repaintAction();
            }

            // Клики: Play Mode = 1 клик сразу срабатывает; Edit Mode = 1 клик выделяет, 2-й входит в папку!
            if (e.type == EventType.MouseDown && area.Contains(mouse))
            {
                if (inCenter && e.button == 0)
                {
                    if (unsavedCenterCount > 0 && !EditorApplication.isPlaying && avatarRoot != null)
                    {
                        if (inCenterCancel)
                            DiscardAllUnsavedChanges(unsavedCenterCount);
                        else
                            SaveAllUnsavedInCurrentFolder();
                        e.Use();
                    }
                    else if (navStack.Count > 1)
                    {
                        RestoreBlendShapePreviews();
                        navStack.RemoveAt(navStack.Count - 1);
                        selectedChildIndex = 0;
                        e.Use();
                    }
                }
                else if (hovIdx >= 0 && hovIdx < slots.Count)
                {
                    var vs = slots[hovIdx];
                    if (vs.isBack && e.button == 0)
                    {
                        RestoreBlendShapePreviews();
                        if (navStack.Count > 1) navStack.RemoveAt(navStack.Count - 1);
                        selectedChildIndex = 0;
                        e.Use();
                    }
                    else if (!vs.isBack && vs.childIndex >= 0 && vs.childIndex < cur.children.Count)
                    {
                        var clicked = cur.children[vs.childIndex];
                        if (e.button == 0)
                        {
                            RestoreBlendShapePreviews();
                            bool wasSelected = selectedChildIndex == vs.childIndex;
                            selectedChildIndex = vs.childIndex; RepaintAllStudioViews();

                            if (clicked.IsFolder)
                            {
                                if (EditorApplication.isPlaying || wasSelected || e.clickCount >= 2)
                                {
                                    clicked.EnsureChildren();
                                    navStack.Add(clicked);
                                    selectedChildIndex = 0;
                                }
                            }

                            e.Use();
                        }
                    }
                }
            }

            // Отрисовка колеса
            Handles.BeginGUI();

            Handles.color = new Color(0.04f, 0.07f, 0.09f, 0.96f);
            Handles.DrawSolidDisc(center, Vector3.forward, outerR + 6f);

            for (int i = 0; i < total; i++)
            {
                float startDeg = -90f - sliceAngle * 0.5f + i * sliceAngle;
                Vector3 fromVec = AngleToDir(startDeg);
                var vs = slots[i];
                var node = vs.node;

                bool isSel = !vs.isBack && vs.childIndex == selectedChildIndex;
                bool isHov = i == hovIdx;
                bool isDrag = i == dragHoverVisualIdx;
                bool isActive = false;

                Color fill = isDrag ? new Color(0.18f, 0.78f, 0.48f, 0.95f)
                    : (vs.isBack ? (isHov ? VrcSelectedColor : new Color(0.11f, 0.16f, 0.18f, 0.96f))
                    : (vs.isAdd ? (isHov ? new Color(0.16f, 0.34f, 0.36f, 0.95f) : new Color(0.12f, 0.15f, 0.18f, 0.94f))
                    : (isActive ? (isHov ? VrcSelectedColor : VrcActiveRunningColor)
                    : (isSel ? new Color(0.09f, 0.42f, 0.46f, 0.96f)
                    : (isHov ? VrcHoverColor : VrcMainColor)))));

                Handles.color = fill;
                Handles.DrawSolidArc(center, Vector3.forward, fromVec, sliceAngle, outerR);

                if (isActive || isSel)
                {
                    Handles.color = new Color(0.24f, 0.92f, 0.96f, 1f);
                    Handles.DrawWireArc(center, Vector3.forward, fromVec, sliceAngle, outerR - 2f);
                }

                Handles.color = VrcBorderColor;
                Handles.DrawLine(center + (Vector2)(fromVec * innerR), center + (Vector2)(fromVec * outerR));
            }

            Handles.color = VrcBorderColor;
            Handles.DrawWireDisc(center, Vector3.forward, outerR);
            Handles.DrawWireDisc(center, Vector3.forward, outerR - 1.2f);
            if (unsavedCenterCount > 0)
            {
                // Верхние 75%: кнопка «Сохранить»
                Handles.color = inCenterSave ? new Color(0.20f, 0.62f, 0.44f, 0.98f) : new Color(0.13f, 0.46f, 0.33f, 0.96f);
                Handles.DrawSolidDisc(center, Vector3.forward, innerR);

                // Нижние 25%: сегмент круга «Отмена» (чётко по хорде, без выхода за пределы окружности)
                const int capSteps = 20;
                var capPts = new Vector3[capSteps + 1];
                for (int ci = 0; ci <= capSteps; ci++)
                {
                    float angRad = Mathf.Lerp(30f, 150f, ci / (float)capSteps) * Mathf.Deg2Rad;
                    capPts[ci] = new Vector3(center.x + Mathf.Cos(angRad) * innerR, center.y + Mathf.Sin(angRad) * innerR, 0f);
                }
                Handles.color = inCenterCancel ? new Color(0.78f, 0.24f, 0.26f, 0.98f) : new Color(0.56f, 0.17f, 0.19f, 0.96f);
                Handles.DrawAAConvexPolygon(capPts);

                // Горизонтальная линия разделения между «Сохранить» и «Отмена»
                Handles.color = new Color(0.86f, 0.96f, 0.92f, 0.72f);
                Handles.DrawLine(
                    new Vector3(center.x - centerChordHalfW, centerSplitY, 0f),
                    new Vector3(center.x + centerChordHalfW, centerSplitY, 0f));

                Handles.color = inCenterCancel
                    ? new Color(0.98f, 0.50f, 0.50f, 0.96f)
                    : new Color(0.38f, 0.94f, 0.70f, 0.96f);
                Handles.DrawWireDisc(center, Vector3.forward, innerR);
            }
            else
            {
                Handles.color = (inCenter && navStack.Count > 1) ? new Color(0.12f, 0.34f, 0.38f, 0.96f) : VrcCenterIdleColor;
                Handles.DrawSolidDisc(center, Vector3.forward, innerR);
                Handles.color = VrcBorderColor;
                Handles.DrawWireDisc(center, Vector3.forward, innerR);
            }
            Handles.EndGUI();

            var titleStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true, fontSize = 11, normal = { textColor = Color.white } };
            var subStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 9, normal = { textColor = new Color(0.76f, 0.90f, 0.94f, 0.92f) } };
            var badgeStyle = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 10, normal = { textColor = Color.white } };

            // Полезный центр колеса: если аватар не выбран — подсказка перетащить аватар; если есть несохранённые — сохраняет в 1 клик; иначе папка / назад
            if (avatarRoot == null)
            {
                GUI.Label(new Rect(center.x - innerR + 6f, center.y - 20f, (innerR - 6f) * 2f, 22f), L("Avatar", "Аватар", "アバター"), titleStyle);
                GUI.Label(new Rect(center.x - innerR + 6f, center.y + 2f, (innerR - 6f) * 2f, 18f), L("Drop here", "Кинь сюда", "ここへドロップ"), subStyle);
            }
            else if (unsavedCenterCount > 0)
            {
                GUI.Label(new Rect(center.x - innerR + 6f, center.y - innerR * 0.48f, (innerR - 6f) * 2f, 20f), L("Save", "Сохранить", "保存"), titleStyle);
                string uSub = L($"{unsavedCenterCount} unsaved", $"{unsavedCenterCount} шт.", $"未保存 {unsavedCenterCount}");
                GUI.Label(new Rect(center.x - innerR + 6f, center.y - innerR * 0.04f, (innerR - 6f) * 2f, 16f), uSub, new GUIStyle(subStyle) { normal = { textColor = new Color(0.84f, 1f, 0.90f, 0.98f) } });

                float cancelH = Mathf.Max(14f, innerR * 0.48f);
                var cancelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 9,
                    normal = { textColor = new Color(1f, 0.92f, 0.92f, 0.98f) }
                };
                GUI.Label(new Rect(center.x - centerChordHalfW + 3f, centerSplitY + 1f, (centerChordHalfW - 3f) * 2f, cancelH), L("Cancel", "Отмена", "取消"), cancelStyle);
            }
            else
            {
                GUI.Label(new Rect(center.x - innerR + 6f, center.y - 20f, (innerR - 6f) * 2f, 22f), RadialRichTextUtility.Shorten(cur.title, 12), titleStyle);
                string cSub = L($"{slots.Count(s => !s.isBack && !s.isAdd)} items", $"{slots.Count(s => !s.isBack && !s.isAdd)} шт.", $"{slots.Count(s => !s.isBack && !s.isAdd)} 項目");
                GUI.Label(new Rect(center.x - innerR + 6f, center.y + 2f, (innerR - 6f) * 2f, 18f), cSub, subStyle);
            }

            float labelR = (innerR + outerR) * 0.54f;
            for (int i = 0; i < total; i++)
            {
                float midDeg = -90f + i * sliceAngle;
                Vector2 pos = center + (Vector2)(AngleToDir(midDeg) * labelR);
                var vs = slots[i];

                if (i == dragHoverVisualIdx) { GUI.Label(new Rect(pos.x - 54f, pos.y - 12f, 108f, 24f), "+ DROP HERE", titleStyle); continue; }
                if (vs.isBack)
                {
                    GUI.Label(new Rect(pos.x - 30f, pos.y - 24f, 60f, 24f), "↩", new GUIStyle(titleStyle) { fontSize = 18 });
                    GUI.Label(new Rect(pos.x - 48f, pos.y + 2f, 96f, 18f), L("Back", "Назад", "戻る"), titleStyle);
                    continue;
                }
                if (vs.isAdd)
                {
                    GUI.Label(new Rect(pos.x - 24f, pos.y - 22f, 48f, 22f), "+", new GUIStyle(titleStyle) { fontSize = 18, normal = { textColor = new Color(0.45f, 0.92f, 0.82f) } });
                    GUI.Label(new Rect(pos.x - 52f, pos.y + 2f, 104f, 16f), L("Add / Drop", "Добавить", "追加"), subStyle);
                    continue;
                }

                var node = vs.node;
                Rect iconRect = new Rect(pos.x - 17f, pos.y - 30f, 34f, 34f);
                if (node.customIcon != null) GUI.DrawTexture(iconRect, node.customIcon, ScaleMode.ScaleToFit);
                else GUI.Label(iconRect, GetSlotIcon(node), new GUIStyle(titleStyle) { fontSize = 18 });

                string miniSym = GetSubBadge(node);
                Vector2 bC = new Vector2(iconRect.xMax - 2f, iconRect.yMax - 4f);
                Handles.BeginGUI();
                Handles.color = new Color(0.10f, 0.14f, 0.17f, 0.95f); Handles.DrawSolidDisc(bC, Vector3.forward, 8.5f);
                Handles.color = VrcBorderColor; Handles.DrawWireDisc(bC, Vector3.forward, 8.5f);
                Handles.EndGUI();
                GUI.Label(new Rect(bC.x - 8f, bC.y - 8f, 16f, 16f), miniSym, badgeStyle);

                bool isItemDial = node.slotKind == RadialSlotKind.ItemOrOutfit && node.HasMaterialVariants;
                bool isRad = isItemDial
                    || (node.slotKind == RadialSlotKind.BlendShapeSlider && node.radialControlMode == RadialBlendShapeControlMode.RadialSlider)
                    || (node.slotKind == RadialSlotKind.ExistingVrcControl && node.nativeControlType == 203);
                if (isRad)
                {
                    float pv = isItemDial
                        ? (node.defaultActiveAtSpawn ? VrcRadialMenuBuilder.ComputeRadialColorDefaultOnFloat(1 + node.materialVariants.Count) : 0f)
                        : node.radialDefault01;
                    Rect pctR = new Rect(pos.x - 22f, pos.y - 20f, 44f, 16f);
                    EditorGUI.DrawRect(pctR, new Color(0.06f, 0.09f, 0.11f, 0.82f));
                    GUI.Label(pctR, $"{Mathf.RoundToInt(pv * 100f)}%", badgeStyle);
                }

                GUI.Label(new Rect(pos.x - 58f, pos.y + 6f, 116f, 20f), RadialRichTextUtility.FormatRichDisplay(node.title, 15), titleStyle);
            }
        }

    }
}
#endif

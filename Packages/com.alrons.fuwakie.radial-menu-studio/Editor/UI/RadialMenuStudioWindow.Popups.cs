#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VrcRadialMenuStudio
{
    internal class SearchableBlendShapePopup : PopupWindowContent
    {
        private readonly SkinnedMeshRenderer smr;
        private readonly string currentName;
        private readonly Action<string> onSelect;
        private string searchQuery = string.Empty;
        private Vector2 scrollPos;
        private bool focusSearch = true;

        public SearchableBlendShapePopup(SkinnedMeshRenderer renderer, string selected, Action<string> callback)
        {
            smr = renderer;
            currentName = selected ?? string.Empty;
            onSelect = callback;
        }

        public override Vector2 GetWindowSize() => new Vector2(320f, 350f);

        public override void OnGUI(Rect rect)
        {
            if (Event.current != null && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                editorWindow.Close();
                Event.current.Use();
                return;
            }

            EditorGUILayout.BeginVertical();
            GUI.SetNextControlName("VrcRadial_BS_Search");
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            searchQuery = EditorGUILayout.TextField(searchQuery, EditorStyles.toolbarSearchField);
            if (!string.IsNullOrEmpty(searchQuery) && GUILayout.Button("⌫", EditorStyles.toolbarButton, GUILayout.Width(22)))
                searchQuery = string.Empty;
            if (GUILayout.Button("×", EditorStyles.toolbarButton, GUILayout.Width(22)))
            {
                editorWindow.Close();
                GUIUtility.ExitGUI();
                return;
            }
            EditorGUILayout.EndHorizontal();

            if (focusSearch) { EditorGUI.FocusTextInControl("VrcRadial_BS_Search"); focusSearch = false; }

            if (smr == null || smr.sharedMesh == null || smr.sharedMesh.blendShapeCount == 0)
            {
                EditorGUILayout.HelpBox("No BlendShapes on selected SkinnedMeshRenderer.", MessageType.Info);
                EditorGUILayout.EndVertical();
                return;
            }

            var mesh = smr.sharedMesh;
            string q = string.IsNullOrWhiteSpace(searchQuery) ? string.Empty : searchQuery.Trim();
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            int shown = 0;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                string bsName = mesh.GetBlendShapeName(i);
                if (!string.IsNullOrEmpty(q) && bsName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                float curW = smr.GetBlendShapeWeight(i);
                bool isCur = string.Equals(bsName, currentName, StringComparison.Ordinal);

                GUI.backgroundColor = isCur ? new Color(0.42f, 0.78f, 1f) : (curW > 0.1f ? new Color(0.82f, 0.96f, 0.82f) : Color.white);
                string label = curW > 0.1f ? $"{bsName}  [{curW:0}]" : bsName;
                if (GUILayout.Button(label, EditorStyles.miniButton, GUILayout.Height(20)))
                {
                    onSelect?.Invoke(bsName);
                    editorWindow.Close();
                }
                GUI.backgroundColor = Color.white;
                shown++;
            }
            if (shown == 0) EditorGUILayout.LabelField("Nothing found...", EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }
    }

    internal class CaptureBlendShapesPopup : PopupWindowContent
    {
        public class Entry
        {
            public SkinnedMeshRenderer smr;
            public string relPath;
            public string bsName;
            public float weight;
            public bool selected;
        }

        private readonly List<Entry> entries;
        private readonly Action<List<Entry>> onConfirm;
        private string search = string.Empty;
        private Vector2 scroll;

        public CaptureBlendShapesPopup(List<Entry> foundEntries, Action<List<Entry>> confirmCallback)
        {
            entries = foundEntries ?? new List<Entry>();
            onConfirm = confirmCallback;
        }

        public override Vector2 GetWindowSize() => new Vector2(360f, 360f);

        public override void OnGUI(Rect rect)
        {
            if (Event.current != null && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                editorWindow.Close();
                Event.current.Use();
                return;
            }

            EditorGUILayout.BeginVertical();
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            if (!string.IsNullOrEmpty(search) && GUILayout.Button("⌫", EditorStyles.toolbarButton, GUILayout.Width(22)))
                search = string.Empty;
            if (GUILayout.Button("×", EditorStyles.toolbarButton, GUILayout.Width(22)))
            {
                editorWindow.Close();
                GUIUtility.ExitGUI();
                return;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(RadialLoc.Pick("Select All", "Выбрать все", "全選択"), EditorStyles.miniButton))
                foreach (var e in entries) e.selected = true;
            if (GUILayout.Button(RadialLoc.Pick("Select None", "Снять все", "全解除"), EditorStyles.miniButton))
                foreach (var e in entries) e.selected = false;
            EditorGUILayout.EndHorizontal();

            string q = string.IsNullOrWhiteSpace(search) ? string.Empty : search.Trim();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var e in entries)
            {
                if (!string.IsNullOrEmpty(q) &&
                    e.bsName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.smr.name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                e.selected = EditorGUILayout.ToggleLeft($"{e.bsName}  [{e.weight:0}]  ({e.smr.name})", e.selected);
            }
            EditorGUILayout.EndScrollView();

            int selCount = entries.Count(e => e.selected);
            GUI.backgroundColor = new Color(0.45f, 0.85f, 0.65f);
            GUI.enabled = selCount > 0;
            if (GUILayout.Button(RadialLoc.Pick($"Add Selected ({selCount})", $"Добавить выбранные ({selCount})", $"選択を追加 ({selCount})"), GUILayout.Height(24)))
            {
                onConfirm?.Invoke(entries.Where(e => e.selected).ToList());
                editorWindow.Close();
            }
            GUI.enabled = true;
            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndVertical();
        }
    }

}
#endif

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace VrcRadialMenuStudio
{
    public static partial class VrcRadialMenuBuilder
    {

        private static void EnsureFolderHasMenuAsset(RadialMenuNode folder, string menusFolder, string uniqueNameOverride = null, HashSet<string> usedMenuPaths = null, ScriptableObject avatarParamsAsset = null)
        {
            if (folder == null) return;
            if (folder.folderMenuAsset != null)
            {
                if (avatarParamsAsset != null)
                {
                    string ap = AssetDatabase.GetAssetPath(folder.folderMenuAsset);
                    if (!string.IsNullOrEmpty(ap) && ap.IndexOf("/Menus/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        Path.GetFileName(ap).StartsWith("Menu_", StringComparison.OrdinalIgnoreCase))
                    {
                        var soExisting = new SerializedObject(folder.folderMenuAsset);
                        var pRef = soExisting.FindProperty("Parameters");
                        if (pRef != null && pRef.objectReferenceValue == null)
                        {
                            pRef.objectReferenceValue = avatarParamsAsset;
                            soExisting.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(folder.folderMenuAsset);
                        }
                    }
                }
                return;
            }
            Type menuType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu") ?? FindType("VRCExpressionsMenu");
            if (menuType == null) return;

            string baseName = RadialRichTextUtility.SanitizeFileName(string.IsNullOrEmpty(uniqueNameOverride) ? folder.title : uniqueNameOverride);
            if (baseName.Length > 64) baseName = baseName.Substring(baseName.Length - 64);

            string path = $"{menusFolder}/Menu_{baseName}.asset";
            int suffix = 2;
            while (usedMenuPaths != null && usedMenuPaths.Contains(path))
            {
                path = $"{menusFolder}/Menu_{baseName}_{suffix++}.asset";
            }

            var existing = AssetDatabase.LoadAssetAtPath(path, menuType) as ScriptableObject;
            if (existing == null)
            {
                existing = ScriptableObject.CreateInstance(menuType);
                AssetDatabase.CreateAsset(existing, path);
            }
            if (avatarParamsAsset != null)
            {
                var soMenu = new SerializedObject(existing);
                var pRef = soMenu.FindProperty("Parameters");
                if (pRef != null && pRef.objectReferenceValue == null)
                {
                    pRef.objectReferenceValue = avatarParamsAsset;
                    soMenu.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(existing);
                }
            }
            folder.folderMenuAsset = existing;
            if (usedMenuPaths != null) usedMenuPaths.Add(path);
        }

        private static void AppendSubMenuControlToVrcMenuAsset(ScriptableObject parentMenuAsset, string title, Texture2D icon, ScriptableObject subMenuAsset)
        {
            if (parentMenuAsset == null || subMenuAsset == null) return;
            Undo.RecordObject(parentMenuAsset, "Link Radial SubMenu");
            var so = new SerializedObject(parentMenuAsset);
            var ctrls = so.FindProperty("controls");
            if (ctrls == null || !ctrls.isArray) return;

            int targetIdx = -1;
            for (int i = 0; i < ctrls.arraySize; i++)
            {
                var el = ctrls.GetArrayElementAtIndex(i);
                if (el.FindPropertyRelative("subMenu")?.objectReferenceValue == subMenuAsset)
                {
                    targetIdx = i;
                    break;
                }
            }

            if (targetIdx < 0)
            {
                if (ctrls.arraySize >= 8)
                {
                    RadialLoc.LogWarning(
                        $"Cannot add SubMenu folder '{title}' to '{parentMenuAsset.name}': menu already has {ctrls.arraySize}/8 controls.",
                        $"Не удалось добавить подменю «{title}» в «{parentMenuAsset.name}»: в меню уже {ctrls.arraySize}/8 пунктов.",
                        $"サブメニュー「{title}」を「{parentMenuAsset.name}」に追加できません（8項目上限）。");
                    return;
                }
                targetIdx = ctrls.arraySize;
                ctrls.InsertArrayElementAtIndex(targetIdx);
            }

            var elem = ctrls.GetArrayElementAtIndex(targetIdx);
            elem.FindPropertyRelative("name").stringValue = title;
            elem.FindPropertyRelative("type").intValue = 103; // SubMenu
            elem.FindPropertyRelative("value").floatValue = 1f;
            var pObj = elem.FindPropertyRelative("parameter");
            if (pObj != null && pObj.FindPropertyRelative("name") != null)
                pObj.FindPropertyRelative("name").stringValue = string.Empty;
            var subParams = elem.FindPropertyRelative("subParameters");
            if (subParams != null && subParams.isArray)
                subParams.ClearArray();
            var labelsP = elem.FindPropertyRelative("labels");
            if (labelsP != null && labelsP.isArray)
                labelsP.ClearArray();
            var iconP = elem.FindPropertyRelative("icon");
            if (iconP != null) iconP.objectReferenceValue = icon;
            var subMenuP = elem.FindPropertyRelative("subMenu");
            if (subMenuP != null) subMenuP.objectReferenceValue = subMenuAsset;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(parentMenuAsset);
        }

        private static void AppendControlToVrcMenuAsset(
            ScriptableObject menuAsset, string title, int ctrlType, string paramName, string subParamName, float val, Texture2D icon, ScriptableObject subMenu)
        {
            if (menuAsset == null) return;
            Undo.RecordObject(menuAsset, "Add Radial Menu Control");
            var so = new SerializedObject(menuAsset);
            var ctrls = so.FindProperty("controls");
            if (ctrls == null || !ctrls.isArray) return;

            // Если контрол с таким же параметром уже есть — обновляем, а не дублируем!
            int targetIdx = -1;
            for (int i = 0; i < ctrls.arraySize; i++)
            {
                var el = ctrls.GetArrayElementAtIndex(i);
                string ep = el.FindPropertyRelative("parameter")?.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                var sp = el.FindPropertyRelative("subParameters");
                string esp = (sp != null && sp.isArray && sp.arraySize > 0) ? (sp.GetArrayElementAtIndex(0).FindPropertyRelative("name")?.stringValue ?? string.Empty) : string.Empty;
                float ev = el.FindPropertyRelative("value")?.floatValue ?? 1f;
                string keyParam = !string.IsNullOrEmpty(paramName) ? paramName : subParamName;
                bool matchDirect = !string.IsNullOrEmpty(paramName) && ep == paramName && Mathf.Approximately(ev, val);
                bool matchSub = !string.IsNullOrEmpty(subParamName) && esp == subParamName;
                bool matchModeSwitch = !string.IsNullOrEmpty(keyParam) &&
                    ((!string.IsNullOrEmpty(esp) && esp == keyParam) ||
                     (!string.IsNullOrEmpty(ep) && ep == keyParam && Mathf.Approximately(ev, val)));
                if (matchDirect || matchSub || matchModeSwitch)
                {
                    targetIdx = i;
                    break;
                }
            }

            if (targetIdx < 0)
            {
                if (ctrls.arraySize >= 8)
                {
                    RadialLoc.LogWarning(
                        $"Cannot add control '{title}' to '{menuAsset.name}': menu already has {ctrls.arraySize}/8 controls.",
                        $"Не удалось добавить пункт «{title}» в «{menuAsset.name}»: в меню уже {ctrls.arraySize}/8 пунктов.",
                        $"項目「{title}」を「{menuAsset.name}」に追加できません（8項目上限）。");
                    return; // Лимит VRChat 8 пунктов на страницу
                }
                targetIdx = ctrls.arraySize;
                ctrls.InsertArrayElementAtIndex(targetIdx);
            }

            var elem = ctrls.GetArrayElementAtIndex(targetIdx);
            elem.FindPropertyRelative("name").stringValue = title;
            elem.FindPropertyRelative("type").intValue = ctrlType;
            elem.FindPropertyRelative("value").floatValue = val;
            var iconP = elem.FindPropertyRelative("icon");
            if (iconP != null) iconP.objectReferenceValue = icon;
            var pObj = elem.FindPropertyRelative("parameter");
            if (pObj != null && pObj.FindPropertyRelative("name") != null)
                pObj.FindPropertyRelative("name").stringValue = paramName ?? string.Empty;
            var subMenuP = elem.FindPropertyRelative("subMenu");
            if (subMenuP != null) subMenuP.objectReferenceValue = subMenu;
            var labelsP = elem.FindPropertyRelative("labels");
            if (labelsP != null && labelsP.isArray)
                labelsP.ClearArray();
            var subParams = elem.FindPropertyRelative("subParameters");
            if (subParams != null && subParams.isArray)
            {
                subParams.ClearArray();
                if (!string.IsNullOrEmpty(subParamName))
                {
                    subParams.InsertArrayElementAtIndex(0);
                    subParams.GetArrayElementAtIndex(0).FindPropertyRelative("name").stringValue = subParamName;
                }
            }

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(menuAsset);
        }

        private static void SetParamBitWidthAndFlags(
            SerializedProperty el,
            int valueTypeInt,
            int existingBitWidth = 0,
            bool useCustomLerp = false,
            float customLerp = 0f,
            bool flippedRep = false)
        {
            if (el == null) return;
            int targetBitWidth = valueTypeInt == 2
                ? 1
                : ((existingBitWidth >= 2 && existingBitWidth <= 8) ? existingBitWidth : 8);

            var bwProp = el.FindPropertyRelative("bitWidth");
            if (bwProp != null) bwProp.intValue = targetBitWidth;
            var uclProp = el.FindPropertyRelative("useCustomLerpDuration");
            if (uclProp != null) uclProp.boolValue = useCustomLerp;
            var cldProp = el.FindPropertyRelative("customLerpDuration");
            if (cldProp != null) cldProp.floatValue = customLerp;
            var flipProp = el.FindPropertyRelative("flippedRepresentation");
            if (flipProp != null) flipProp.boolValue = flippedRep;
        }

        public static bool SanitizeAvatarExpressionParametersBitWidth(GameObject avatarRoot, bool saveAssetIfChanged = true)
        {
            if (avatarRoot == null) return false;
            Component desc = null;
            foreach (var c in avatarRoot.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCAvatarDescriptor") { desc = c; break; }
            }
            if (desc == null) return false;

            var soDesc = new SerializedObject(desc);
            var expProp = soDesc.FindProperty("expressionParameters");
            var paramsAsset = expProp?.objectReferenceValue as ScriptableObject;
            if (paramsAsset == null) return false;

            var so = new SerializedObject(paramsAsset);
            var list = so.FindProperty("parameters");
            if (list == null || !list.isArray) return false;

            bool anyChanged = false;
            for (int i = 0; i < list.arraySize; i++)
            {
                var el = list.GetArrayElementAtIndex(i);
                string pName = el.FindPropertyRelative("name")?.stringValue;
                if (string.IsNullOrEmpty(pName)) continue;

                var vtProp = el.FindPropertyRelative("valueType");
                var bwProp = el.FindPropertyRelative("bitWidth");
                if (vtProp == null || bwProp == null) continue;

                int vtInt = vtProp.intValue;
                int expectedBw = vtInt == 2 ? 1 : ((bwProp.intValue >= 2 && bwProp.intValue <= 8) ? bwProp.intValue : 8);
                if (bwProp.intValue != expectedBw)
                {
                    bwProp.intValue = expectedBw;
                    anyChanged = true;
                }
            }

            if (anyChanged)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(paramsAsset);
                if (saveAssetIfChanged && EditorUtility.IsPersistent(paramsAsset))
                    AssetDatabase.SaveAssets();
            }
            return anyChanged;
        }

        private static ScriptableObject BuildVrcParamsAsset(string path, List<(string name, string type, float defVal)> paramDefs)
        {
            Type paramsType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters") ?? FindType("VRCExpressionParameters");
            if (paramsType == null) return null;

            var asset = AssetDatabase.LoadAssetAtPath(path, paramsType) as ScriptableObject;
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance(paramsType);
                AssetDatabase.CreateAsset(asset, path);
            }

            var so = new SerializedObject(asset);
            var list = so.FindProperty("parameters");
            if (list != null && list.isArray)
            {
                list.ClearArray();
                for (int i = 0; i < paramDefs.Count; i++)
                {
                    list.InsertArrayElementAtIndex(i);
                    var el = list.GetArrayElementAtIndex(i);
                    el.FindPropertyRelative("name").stringValue = paramDefs[i].name;
                    int idx = paramDefs[i].type == "Int" ? 0 : (paramDefs[i].type == "Float" ? 1 : 2);
                    var vt = el.FindPropertyRelative("valueType");
                    if (vt != null)
                    {
                        if (vt.propertyType == SerializedPropertyType.Enum && vt.enumNames != null)
                        {
                            int found = Array.IndexOf(vt.enumNames, paramDefs[i].type);
                            if (found >= 0) idx = found;
                        }
                        vt.intValue = idx;
                    }
                    el.FindPropertyRelative("saved").boolValue = true;
                    el.FindPropertyRelative("defaultValue").floatValue = paramDefs[i].defVal;
                    var synced = el.FindPropertyRelative("networkSynced");
                    if (synced != null) synced.boolValue = true;
                    SetParamBitWidthAndFlags(el, idx);
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static bool IsStudioOwnedExpressionParam(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.StartsWith("RadialItem_", StringComparison.Ordinal)
                || name.StartsWith("RadialOutfit_", StringComparison.Ordinal)
                || name.StartsWith("RadialPool_", StringComparison.Ordinal)
                || name.StartsWith("RadialBS_", StringComparison.Ordinal)
                || name.StartsWith("RadialMatSwap_", StringComparison.Ordinal);
        }

        private static bool SyncIsolatedAvatarExpressionParameters(
            GameObject avatarRoot,
            string avFolder,
            List<(string name, string type, float defVal)> paramDefs)
        {
            if (avatarRoot == null || string.IsNullOrEmpty(avFolder)) return false;
            Type paramsType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters") ?? FindType("VRCExpressionParameters");
            if (paramsType == null) return false;

            Component desc = null;
            foreach (var c in avatarRoot.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCAvatarDescriptor") { desc = c; break; }
            }
            if (desc == null) return false;

            var soDesc = new SerializedObject(desc);
            var expProp = soDesc.FindProperty("expressionParameters");
            if (expProp == null) return false;

            var curParamsAsset = expProp.objectReferenceValue as ScriptableObject;
            string isoPath = $"{avFolder}/VrcRadialStudio_AvatarParams.asset";
            var isoAsset = AssetDatabase.LoadAssetAtPath(isoPath, paramsType) as ScriptableObject;

            if (curParamsAsset != null && curParamsAsset != isoAsset)
            {
                if (isoAsset == null)
                {
                    isoAsset = UnityEngine.Object.Instantiate(curParamsAsset);
                    AssetDatabase.CreateAsset(isoAsset, isoPath);
                }
                else
                {
                    EditorUtility.CopySerialized(curParamsAsset, isoAsset);
                }
            }
            else if (isoAsset == null)
            {
                isoAsset = ScriptableObject.CreateInstance(paramsType);
                AssetDatabase.CreateAsset(isoAsset, isoPath);
            }

            var studioNames = new HashSet<string>(
                (paramDefs ?? new List<(string name, string type, float defVal)>()).Select(d => d.name),
                StringComparer.Ordinal);

            var nativeEntries = new List<(string name, int vtInt, float defVal, bool saved, bool synced, int bitWidth, bool useCustomLerp, float customLerp, bool flippedRep)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            var soIso = new SerializedObject(isoAsset);
            var list = soIso.FindProperty("parameters");
            if (list != null && list.isArray)
            {
                for (int i = 0; i < list.arraySize; i++)
                {
                    var el = list.GetArrayElementAtIndex(i);
                    string pName = el.FindPropertyRelative("name")?.stringValue;
                    if (string.IsNullOrEmpty(pName)) continue;
                    if (IsStudioOwnedExpressionParam(pName) || studioNames.Contains(pName)) continue;
                    if (!seen.Add(pName)) continue;

                    int vtInt = el.FindPropertyRelative("valueType")?.intValue ?? 2;
                    float dv = el.FindPropertyRelative("defaultValue")?.floatValue ?? 0f;
                    bool sv = el.FindPropertyRelative("saved")?.boolValue ?? true;
                    bool ns = el.FindPropertyRelative("networkSynced")?.boolValue ?? true;
                    int bw = el.FindPropertyRelative("bitWidth")?.intValue ?? 0;
                    bool ucl = el.FindPropertyRelative("useCustomLerpDuration")?.boolValue ?? false;
                    float cld = el.FindPropertyRelative("customLerpDuration")?.floatValue ?? 0f;
                    bool fr = el.FindPropertyRelative("flippedRepresentation")?.boolValue ?? false;
                    nativeEntries.Add((pName, vtInt, dv, sv, ns, bw, ucl, cld, fr));
                }

                list.ClearArray();
                int writeIdx = 0;
                foreach (var ne in nativeEntries)
                {
                    list.InsertArrayElementAtIndex(writeIdx);
                    var el = list.GetArrayElementAtIndex(writeIdx++);
                    el.FindPropertyRelative("name").stringValue = ne.name;
                    var vt = el.FindPropertyRelative("valueType");
                    if (vt != null) vt.intValue = ne.vtInt;
                    el.FindPropertyRelative("defaultValue").floatValue = ne.defVal;
                    el.FindPropertyRelative("saved").boolValue = ne.saved;
                    var synced = el.FindPropertyRelative("networkSynced");
                    if (synced != null) synced.boolValue = ne.synced;
                    SetParamBitWidthAndFlags(el, ne.vtInt, ne.bitWidth, ne.useCustomLerp, ne.customLerp, ne.flippedRep);
                }

                if (paramDefs != null)
                {
                    foreach (var pd in paramDefs)
                    {
                        if (string.IsNullOrEmpty(pd.name) || !seen.Add(pd.name)) continue;
                        list.InsertArrayElementAtIndex(writeIdx);
                        var el = list.GetArrayElementAtIndex(writeIdx++);
                        el.FindPropertyRelative("name").stringValue = pd.name;
                        int idx = pd.type == "Int" ? 0 : (pd.type == "Float" ? 1 : 2);
                        var vt = el.FindPropertyRelative("valueType");
                        if (vt != null)
                        {
                            if (vt.propertyType == SerializedPropertyType.Enum && vt.enumNames != null)
                            {
                                int found = Array.IndexOf(vt.enumNames, pd.type);
                                if (found >= 0) idx = found;
                            }
                            vt.intValue = idx;
                        }
                        el.FindPropertyRelative("saved").boolValue = true;
                        el.FindPropertyRelative("defaultValue").floatValue = pd.defVal;
                        var synced = el.FindPropertyRelative("networkSynced");
                        if (synced != null) synced.boolValue = true;
                        SetParamBitWidthAndFlags(el, idx);
                    }
                }
            }

            soIso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(isoAsset);

            if (expProp.objectReferenceValue != isoAsset)
            {
                Undo.RecordObject(desc, "Assign Isolated Avatar Expression Parameters");
                expProp.objectReferenceValue = isoAsset;
                soDesc.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(desc);
                EditorUtility.SetDirty(desc);
                if (avatarRoot.scene.IsValid())
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatarRoot.scene);
            }

            return true;
        }

        private static void InstallOnAvatar(GameObject avatarRoot, AnimatorController fxCtrl, ScriptableObject paramsAsset, List<(string name, string type, float defVal)> paramDefs, bool skipMaParamsIfSyncedToDescriptor = false)
        {
            // Удаляем старый VrcRadialStudio_Installer перед переустановкой
            var old = avatarRoot.transform.Find("VrcRadialStudio_Installer");
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

            Type maMerge = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator") ?? FindType("ModularAvatarMergeAnimator");
            Type maParams = FindType("nadena.dev.modular_avatar.core.ModularAvatarParameters") ?? FindType("ModularAvatarParameters");

            if (maMerge != null)
            {
                var go = new GameObject("VrcRadialStudio_Installer");
                Undo.RegisterCreatedObjectUndo(go, "Install VrcRadialMenuStudio");
                go.transform.SetParent(avatarRoot.transform, false);

                var merge = go.AddComponent(maMerge);
                var soM = new SerializedObject(merge);
                if (soM.FindProperty("animator") != null) soM.FindProperty("animator").objectReferenceValue = fxCtrl;
                if (soM.FindProperty("layerType") != null) soM.FindProperty("layerType").intValue = 5; // FX
                if (soM.FindProperty("pathMode") != null) soM.FindProperty("pathMode").intValue = 1; // Absolute
                if (soM.FindProperty("layerPriority") != null) soM.FindProperty("layerPriority").intValue = 100;
                if (soM.FindProperty("matchAvatarWriteDefaults") != null) soM.FindProperty("matchAvatarWriteDefaults").boolValue = true;
                soM.ApplyModifiedPropertiesWithoutUndo();

                if (!skipMaParamsIfSyncedToDescriptor && maParams != null && paramDefs.Count > 0)
                {
                    var prm = go.AddComponent(maParams);
                    var soP = new SerializedObject(prm);
                    var lp = soP.FindProperty("parameters");
                    if (lp != null && lp.isArray)
                    {
                        lp.ClearArray();
                        for (int i = 0; i < paramDefs.Count; i++)
                        {
                            lp.InsertArrayElementAtIndex(i);
                            var el = lp.GetArrayElementAtIndex(i);
                            if (el.FindPropertyRelative("nameOrPrefix") != null) el.FindPropertyRelative("nameOrPrefix").stringValue = paramDefs[i].name;
                            if (el.FindPropertyRelative("saved") != null) el.FindPropertyRelative("saved").boolValue = true;
                            if (el.FindPropertyRelative("defaultValue") != null) el.FindPropertyRelative("defaultValue").floatValue = paramDefs[i].defVal;
                            var sp = el.FindPropertyRelative("syncType");
                            if (sp != null && sp.propertyType == SerializedPropertyType.Enum && sp.enumNames != null)
                            {
                                int fi = Array.IndexOf(sp.enumNames, paramDefs[i].type);
                                if (fi >= 0) sp.intValue = fi;
                            }
                        }
                    }
                    soP.ApplyModifiedPropertiesWithoutUndo();
                }
                return;
            }

            // Fallback: VRCFury FullController (корректная запись GuidOrObject + content.prms + globalParams!)
            Type vfType = FindType("VF.Model.VRCFury") ?? FindType("VRCFury");
            Type fcType = FindType("VF.Model.Feature.FullController") ?? FindType("FullController");
            if (vfType != null && fcType != null)
            {
                var go = new GameObject("VrcRadialStudio_Installer");
                Undo.RegisterCreatedObjectUndo(go, "Install VrcRadialMenuStudio (VRCFury)");
                go.transform.SetParent(avatarRoot.transform, false);
                var comp = go.AddComponent(vfType);
                try
                {
                    var cf = vfType.GetField("content");
                    if (cf != null) cf.SetValue(comp, Activator.CreateInstance(fcType));
                }
                catch { }

                var so = new SerializedObject(comp);
                var rootFlag = so.FindProperty("content.rootBindingsApplyToAvatar");
                if (rootFlag != null && rootFlag.propertyType == SerializedPropertyType.Boolean)
                    rootFlag.boolValue = true;

                var allowMissingProp = so.FindProperty("content.allowMissingAssets");
                if (allowMissingProp != null && allowMissingProp.propertyType == SerializedPropertyType.Boolean)
                    allowMissingProp.boolValue = true;

                var allGlobalProp = so.FindProperty("content.allNonsyncedAreGlobal");
                if (allGlobalProp != null && allGlobalProp.propertyType == SerializedPropertyType.Boolean)
                    allGlobalProp.boolValue = true;

                var globalArr = so.FindProperty("content.globalParams");
                if (globalArr != null && globalArr.isArray && paramDefs != null)
                {
                    globalArr.ClearArray();
                    for (int i = 0; i < paramDefs.Count; i++)
                    {
                        globalArr.InsertArrayElementAtIndex(i);
                        var gElem = globalArr.GetArrayElementAtIndex(i);
                        if (gElem.propertyType == SerializedPropertyType.String)
                            gElem.stringValue = paramDefs[i].name;
                        else
                        {
                            var sub = gElem.FindPropertyRelative("param") ?? gElem.FindPropertyRelative("name") ?? gElem.FindPropertyRelative("parameter");
                            if (sub != null && sub.propertyType == SerializedPropertyType.String)
                                sub.stringValue = paramDefs[i].name;
                        }
                    }
                }

                var menusProp = so.FindProperty("content.menus");
                if (menusProp != null && menusProp.isArray)
                    menusProp.ClearArray();

                var ctrlsProp = so.FindProperty("content.controllers");
                if (ctrlsProp != null && ctrlsProp.isArray)
                {
                    ctrlsProp.ClearArray();
                    if (fxCtrl != null)
                    {
                        ctrlsProp.InsertArrayElementAtIndex(0);
                        var cEl = ctrlsProp.GetArrayElementAtIndex(0);
                        bool ok = TrySetSerializedObjectOrWrapperRef(cEl.FindPropertyRelative("controller") ?? cEl, fxCtrl);
                        if (!ok) ctrlsProp.ClearArray();
                        else
                        {
                            var typeP = cEl.FindPropertyRelative("type");
                            if (typeP != null && typeP.propertyType == SerializedPropertyType.Enum)
                                typeP.intValue = 5; // FX
                        }
                    }
                }
                else if (fxCtrl != null)
                {
                    TrySetSerializedObjectOrWrapperRef(so.FindProperty("content.controller"), fxCtrl);
                }

                var prmsProp = so.FindProperty("content.prms") ?? so.FindProperty("content.params");
                if (prmsProp != null && prmsProp.isArray)
                {
                    prmsProp.ClearArray();
                    if (paramsAsset != null)
                    {
                        prmsProp.InsertArrayElementAtIndex(0);
                        var pEl = prmsProp.GetArrayElementAtIndex(0);
                        bool ok = TrySetSerializedObjectOrWrapperRef(
                            pEl.FindPropertyRelative("parameters") ?? pEl.FindPropertyRelative("prms") ?? pEl.FindPropertyRelative("param") ?? pEl,
                            paramsAsset);
                        if (!ok) prmsProp.ClearArray();
                    }
                }
                else if (paramsAsset != null)
                {
                    TrySetSerializedObjectOrWrapperRef(so.FindProperty("content.prms"), paramsAsset);
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(comp);
                return;
            }

            // Fallback если ни Modular Avatar, ни VRCFury не установлены: клонируем и дополняем FX-контроллер на VRCAvatarDescriptor
            InstallDirectOnAvatarDescriptor(avatarRoot, fxCtrl);
        }

        private static void InstallDirectOnAvatarDescriptor(GameObject avatarRoot, AnimatorController fxCtrl)
        {
            if (avatarRoot == null || fxCtrl == null) return;
            Component desc = null;
            foreach (var c in avatarRoot.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCAvatarDescriptor") { desc = c; break; }
            }
            if (desc == null) return;

            var soDesc = new SerializedObject(desc);
            var layersProp = soDesc.FindProperty("baseAnimationLayers");
            if (layersProp == null || !layersProp.isArray) return;

            SerializedProperty fxLayerElem = null;
            for (int i = 0; i < layersProp.arraySize; i++)
            {
                var el = layersProp.GetArrayElementAtIndex(i);
                var typeP = el.FindPropertyRelative("type");
                if (typeP != null && typeP.intValue == 5) // FX
                {
                    fxLayerElem = el;
                    break;
                }
            }
            if (fxLayerElem == null) return;

            string fxAssetPath = AssetDatabase.GetAssetPath(fxCtrl);
            string avFolder = string.IsNullOrEmpty(fxAssetPath)
                ? "Assets/VrcRadialMenuStudio"
                : Path.GetDirectoryName(fxAssetPath)?.Replace('\\', '/');
            string combinedPath = $"{avFolder}/VrcRadialStudio_AvatarFX.controller";

            var curFx = fxLayerElem.FindPropertyRelative("animatorController")?.objectReferenceValue as AnimatorController;
            var isoFx = AssetDatabase.LoadAssetAtPath<AnimatorController>(combinedPath);

            if (curFx != null && curFx != isoFx)
            {
                string curPath = AssetDatabase.GetAssetPath(curFx);
                if (!string.IsNullOrEmpty(curPath))
                {
                    if (isoFx != null) AssetDatabase.DeleteAsset(combinedPath);
                    AssetDatabase.CopyAsset(curPath, combinedPath);
                    isoFx = AssetDatabase.LoadAssetAtPath<AnimatorController>(combinedPath);
                }
            }

            if (isoFx == null)
            {
                isoFx = AnimatorController.CreateAnimatorControllerAtPath(combinedPath);
                while (isoFx.layers.Length > 0)
                    isoFx.RemoveLayer(0);
            }

            for (int i = isoFx.layers.Length - 1; i >= 0; i--)
            {
                string ln = isoFx.layers[i]?.name ?? string.Empty;
                if (ln.StartsWith("Radial", StringComparison.Ordinal) ||
                    ln.StartsWith("BodyGuard_", StringComparison.Ordinal))
                {
                    isoFx.RemoveLayer(i);
                }
            }

            foreach (var sp in fxCtrl.parameters)
            {
                if (sp == null || string.IsNullOrEmpty(sp.name)) continue;
                int existingIdx = Array.FindIndex(isoFx.parameters, p => string.Equals(p.name, sp.name, StringComparison.Ordinal));
                if (existingIdx >= 0) isoFx.RemoveParameter(existingIdx);
                isoFx.AddParameter(new AnimatorControllerParameter
                {
                    name = sp.name,
                    type = sp.type,
                    defaultBool = sp.defaultBool,
                    defaultInt = sp.defaultInt,
                    defaultFloat = sp.defaultFloat
                });
            }

            foreach (var srcLayer in fxCtrl.layers)
            {
                if (srcLayer?.stateMachine == null) continue;
                var clonedSm = CloneStateMachineIntoController(srcLayer.stateMachine, isoFx);
                isoFx.AddLayer(new AnimatorControllerLayer
                {
                    name = srcLayer.name,
                    defaultWeight = srcLayer.defaultWeight,
                    avatarMask = srcLayer.avatarMask,
                    blendingMode = srcLayer.blendingMode,
                    syncedLayerIndex = srcLayer.syncedLayerIndex,
                    syncedLayerAffectsTiming = srcLayer.syncedLayerAffectsTiming,
                    iKPass = srcLayer.iKPass,
                    stateMachine = clonedSm
                });
            }

            EditorUtility.SetDirty(isoFx);

            var customProp = soDesc.FindProperty("customizeAnimationLayers");
            if (customProp != null) customProp.boolValue = true;
            fxLayerElem.FindPropertyRelative("isEnabled")?.SetBoolSafe(true);
            var isDefP = fxLayerElem.FindPropertyRelative("isDefault");
            if (isDefP != null) isDefP.boolValue = false;
            var animCtrlP = fxLayerElem.FindPropertyRelative("animatorController");
            if (animCtrlP != null && animCtrlP.objectReferenceValue != isoFx)
            {
                Undo.RecordObject(desc, "Assign Combined FX Controller");
                animCtrlP.objectReferenceValue = isoFx;
            }
            soDesc.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(desc);
            EditorUtility.SetDirty(desc);
        }

        private static AnimatorStateMachine CloneStateMachineIntoController(AnimatorStateMachine srcSm, AnimatorController targetCtrl)
        {
            var dstSm = new AnimatorStateMachine
            {
                name = srcSm.name,
                anyStatePosition = srcSm.anyStatePosition,
                entryPosition = srcSm.entryPosition,
                exitPosition = srcSm.exitPosition,
                parentStateMachinePosition = srcSm.parentStateMachinePosition
            };
            AssetDatabase.AddObjectToAsset(dstSm, targetCtrl);

            var stateMap = new Dictionary<AnimatorState, AnimatorState>();
            foreach (var cs in srcSm.states)
            {
                if (cs.state == null) continue;
                var ns = dstSm.AddState(cs.state.name, cs.position);
                ns.motion = cs.state.motion;
                ns.speed = cs.state.speed;
                ns.cycleOffset = cs.state.cycleOffset;
                ns.mirror = cs.state.mirror;
                ns.iKOnFeet = cs.state.iKOnFeet;
                ns.writeDefaultValues = cs.state.writeDefaultValues;
                ns.tag = cs.state.tag;
                ns.speedParameter = cs.state.speedParameter;
                ns.speedParameterActive = cs.state.speedParameterActive;
                ns.cycleOffsetParameter = cs.state.cycleOffsetParameter;
                ns.cycleOffsetParameterActive = cs.state.cycleOffsetParameterActive;
                ns.mirrorParameter = cs.state.mirrorParameter;
                ns.mirrorParameterActive = cs.state.mirrorParameterActive;
                ns.timeParameter = cs.state.timeParameter;
                ns.timeParameterActive = cs.state.timeParameterActive;
                foreach (var beh in cs.state.behaviours)
                {
                    if (beh == null) continue;
                    var copyBeh = UnityEngine.Object.Instantiate(beh);
                    copyBeh.name = beh.name;
                    AssetDatabase.AddObjectToAsset(copyBeh, targetCtrl);
                    ns.AddStateMachineBehaviour(copyBeh.GetType());
                    var added = ns.behaviours.LastOrDefault();
                    if (added != null) EditorUtility.CopySerialized(copyBeh, added);
                    UnityEngine.Object.DestroyImmediate(copyBeh, true);
                }
                stateMap[cs.state] = ns;
            }

            if (srcSm.defaultState != null && stateMap.TryGetValue(srcSm.defaultState, out var mappedDef))
                dstSm.defaultState = mappedDef;

            void CopyTransitionProps(AnimatorStateTransition srcTr, AnimatorStateTransition dstTr)
            {
                dstTr.hasExitTime = srcTr.hasExitTime;
                dstTr.exitTime = srcTr.exitTime;
                dstTr.hasFixedDuration = srcTr.hasFixedDuration;
                dstTr.duration = srcTr.duration;
                dstTr.offset = srcTr.offset;
                dstTr.interruptionSource = srcTr.interruptionSource;
                dstTr.orderedInterruption = srcTr.orderedInterruption;
                dstTr.canTransitionToSelf = srcTr.canTransitionToSelf;
                dstTr.mute = srcTr.mute;
                dstTr.solo = srcTr.solo;
                foreach (var c in srcTr.conditions)
                    dstTr.AddCondition(c.mode, c.threshold, c.parameter);
            }

            foreach (var cs in srcSm.states)
            {
                if (cs.state == null || !stateMap.TryGetValue(cs.state, out var srcDst)) continue;
                foreach (var tr in cs.state.transitions)
                {
                    if (tr == null) continue;
                    AnimatorStateTransition newTr = null;
                    if (tr.isExit)
                        newTr = srcDst.AddExitTransition();
                    else if (tr.destinationState != null && stateMap.TryGetValue(tr.destinationState, out var dstSt))
                        newTr = srcDst.AddTransition(dstSt);
                    if (newTr != null) CopyTransitionProps(tr, newTr);
                }
            }

            foreach (var tr in srcSm.anyStateTransitions)
            {
                if (tr == null || tr.destinationState == null) continue;
                if (stateMap.TryGetValue(tr.destinationState, out var dstSt))
                {
                    var newTr = dstSm.AddAnyStateTransition(dstSt);
                    CopyTransitionProps(tr, newTr);
                }
            }

            return dstSm;
        }

        private static void SetBoolSafe(this SerializedProperty prop, bool v)
        {
            if (prop != null && prop.propertyType == SerializedPropertyType.Boolean)
                prop.boolValue = v;
        }

        internal static void RepairOrCleanVrcFuryInstaller(GameObject installerGo)
        {
            if (installerGo == null || installerGo.transform.parent == null) return;
            Component vfComp = null;
            foreach (var c in installerGo.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "VRCFury") { vfComp = c; break; }
            }
            if (vfComp == null) return;

            var so = new SerializedObject(vfComp);
            bool hasUnset = HasAnyUnsetAssetEntry(so.FindProperty("content.controllers"))
                         || HasAnyUnsetAssetEntry(so.FindProperty("content.menus"))
                         || HasAnyUnsetAssetEntry(so.FindProperty("content.prms"))
                         || HasAnyUnsetAssetEntry(so.FindProperty("content.params"));
            if (!hasUnset) return;

            GameObject avatarRoot = installerGo.transform.parent.gameObject;
            string safeAv = RadialRichTextUtility.SanitizeFileName(avatarRoot.name);
            string baseDir = "Assets/VrcRadialMenuStudio";
            var fxCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>($"{baseDir}/{safeAv}/VrcRadialStudio_FX.controller");
            if (fxCtrl == null)
            {
                foreach (var g in AssetDatabase.FindAssets("VrcRadialStudio_FX t:AnimatorController"))
                {
                    string p = AssetDatabase.GUIDToAssetPath(g);
                    if (p.IndexOf(safeAv, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        fxCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(p);
                        break;
                    }
                }
            }
            string fxDir = fxCtrl != null ? Path.GetDirectoryName(AssetDatabase.GetAssetPath(fxCtrl))?.Replace('\\', '/') : $"{baseDir}/{safeAv}";
            Type paramsType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters") ?? FindType("VRCExpressionParameters");
            ScriptableObject paramsAsset = paramsType != null
                ? AssetDatabase.LoadAssetAtPath($"{fxDir}/VrcRadialStudio_Params.asset", paramsType) as ScriptableObject
                : null;

            if (fxCtrl == null)
            {
                UnityEngine.Object.DestroyImmediate(installerGo);
                return;
            }

            var paramDefs = new List<(string name, string type, float defVal)>();
            foreach (var p in fxCtrl.parameters)
                paramDefs.Add((p.name, p.type.ToString(), p.type == AnimatorControllerParameterType.Bool ? (p.defaultBool ? 1f : 0f) : (p.type == AnimatorControllerParameterType.Int ? p.defaultInt : p.defaultFloat)));

            InstallOnAvatar(avatarRoot, fxCtrl, paramsAsset, paramDefs);
        }

        private static bool HasAnyUnsetAssetEntry(SerializedProperty arrProp)
        {
            if (arrProp == null || !arrProp.isArray) return false;
            for (int i = 0; i < arrProp.arraySize; i++)
            {
                var el = arrProp.GetArrayElementAtIndex(i);
                if (!PropertySubtreeHasValidAssetRef(el)) return true;
            }
            return false;
        }

        private static bool PropertySubtreeHasValidAssetRef(SerializedProperty root)
        {
            if (root == null) return false;
            if (root.propertyType == SerializedPropertyType.ObjectReference)
                return root.objectReferenceValue != null;

            var it = root.Copy();
            var end = root.GetEndProperty();
            bool enter = true;
            while (it.Next(enter) && !SerializedProperty.EqualContents(it, end))
            {
                enter = true;
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null)
                    return true;
                if (it.propertyType == SerializedPropertyType.String && (it.name == "guid" || it.name == "id") && !string.IsNullOrEmpty(it.stringValue))
                {
                    string g = it.stringValue.Contains("|") ? it.stringValue.Split('|')[0] : it.stringValue;
                    if (!string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(g))) return true;
                }
            }
            return false;
        }

        private static bool TrySetSerializedObjectOrWrapperRef(SerializedProperty prop, UnityEngine.Object target, int depth = 0)
        {
            if (prop == null || target == null || depth > 4) return false;

            if (prop.propertyType == SerializedPropertyType.ObjectReference)
            {
                prop.objectReferenceValue = target;
                return prop.objectReferenceValue != null;
            }

            if (prop.propertyType == SerializedPropertyType.Generic)
            {
                string assetPath = AssetDatabase.GetAssetPath(target);
                string guid = !string.IsNullOrEmpty(assetPath) ? AssetDatabase.AssetPathToGUID(assetPath) : string.Empty;

                var verProp = prop.FindPropertyRelative("version");
                if (verProp != null && verProp.propertyType == SerializedPropertyType.Integer)
                    verProp.intValue = 1;

                var idProp = prop.FindPropertyRelative("id");
                if (idProp != null && idProp.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(guid))
                    idProp.stringValue = $"{guid}|{assetPath}";

                var guidProp = prop.FindPropertyRelative("guid");
                if (guidProp != null && guidProp.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(guid))
                    guidProp.stringValue = guid;

                string[] candidateChildNames = { "objRef", "objectRef", "asset", "controller", "menu", "parameters", "prms", "param" };
                foreach (var childName in candidateChildNames)
                {
                    var child = prop.FindPropertyRelative(childName);
                    if (child == null) continue;
                    if (child.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        child.objectReferenceValue = target;
                        if (child.objectReferenceValue != null) return true;
                    }
                    else if (child.propertyType == SerializedPropertyType.Generic)
                    {
                        if (TrySetSerializedObjectOrWrapperRef(child, target, depth + 1)) return true;
                    }
                }

                // Fallback: рекурсивно ищем любое дочернее ObjectReference или GuidOrObject поле внутри элемента
                var it = prop.Copy();
                var end = prop.GetEndProperty();
                int childDepth = prop.depth + 1;
                bool enter = true;
                while (it.Next(enter) && !SerializedProperty.EqualContents(it, end))
                {
                    enter = false;
                    if (it.depth != childDepth) continue;
                    if (it.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        it.objectReferenceValue = target;
                        if (it.objectReferenceValue != null) return true;
                    }
                    else if (it.propertyType == SerializedPropertyType.Generic && !it.isArray)
                    {
                        if (TrySetSerializedObjectOrWrapperRef(it, target, depth + 1)) return true;
                    }
                }

                if ((idProp != null && !string.IsNullOrEmpty(idProp.stringValue)) || (guidProp != null && !string.IsNullOrEmpty(guidProp.stringValue)))
                    return true;
            }
            return false;
        }

    }
}
#endif

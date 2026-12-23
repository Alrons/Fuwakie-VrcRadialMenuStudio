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
    /// <summary>
    /// Автоматически проверяет и чинит VrcRadialStudio_Installer на сцене при компиляции и перед входом в Play Mode,
    /// чтобы VRCFury никогда не падал с ошибкой «Unset» из-за старого или пустого установщика.
    /// </summary>
    [InitializeOnLoad]
    public static class VrcRadialStudioSceneSanitizer
    {
        static VrcRadialStudioSceneSanitizer()
        {
            EditorApplication.delayCall += () => SanitizeAllInstallersInScene();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode)
                    SanitizeAllInstallersInScene();
            };
        }

        public static void SanitizeAllInstallersInScene()
        {
            if (Application.isPlaying) return;
            bool allowSave = !EditorApplication.isPlayingOrWillChangePlaymode;
            foreach (var go in UnityEngine.Object.FindObjectsOfType<GameObject>(true))
            {
                if (go == null || go.name != "VrcRadialStudio_Installer" || go.transform.parent == null) continue;
                VrcRadialMenuBuilder.RepairOrCleanVrcFuryInstaller(go);
                VrcRadialMenuBuilder.SanitizeAvatarExpressionParametersBitWidth(go.transform.parent.gameObject, allowSave);
            }
        }
    }

    public class VrcRadialExpressionParamsPreprocessHook : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => -11500;

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (avatarGameObject == null) return true;
            try
            {
                bool isRealBuild = !EditorApplication.isPlayingOrWillChangePlaymode;
                VrcRadialMenuBuilder.SanitizeAvatarExpressionParametersBitWidth(avatarGameObject, isRealBuild);
            }
            catch { }
            return true;
        }
    }

    /// <summary>
    /// Полностью самостоятельный сборщик и сканер для VRC Radial Menu Studio:
    /// - Сканирует BlendShapes и связанные VRCPhysBone из ВСЕХ контроллеров аватара (VRCAvatarDescriptor + Modular Avatar + VRCFury + VrcRadialStudio).
    /// - Собирает чистый VrcRadialStudio_FX.controller (Write Defaults OFF), VrcRadialStudio_Params.asset и записывает новые кнопки
    ///   РОВНО В ТУ папку VRCExpressionsMenu, куда их положил пользователь.
    /// - Поддерживает неразрушающий Override-слой «Скрывать пока надето» (возвращает предыдущее состояние при снятии).
    /// </summary>
    public static partial class VrcRadialMenuBuilder
    {
        public const int CurrentBuilderRevision = 126;

        public static string EnsureAssetFolder(string assetPath)
        {
            assetPath = assetPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(assetPath)) return assetPath;

            string[] parts = assetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    string fullNext = Path.GetFullPath(next);
                    if (Directory.Exists(fullNext))
                    {
                        AssetDatabase.ImportAsset(next, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                        if (!AssetDatabase.IsValidFolder(next))
                            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    }
                    if (!AssetDatabase.IsValidFolder(next))
                        AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
            return assetPath;
        }

        public static string TryReadPhysBoneParameter(GameObject go)
        {
            if (go == null) return string.Empty;
            foreach (var comp in go.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp.GetType().Name != "VRCPhysBone") continue;
                var so = new SerializedObject(comp);
                string p = so.FindProperty("parameter")?.stringValue;
                if (!string.IsNullOrEmpty(p)) return p;
            }
            return string.Empty;
        }

        // ==========================================================================================
        // ПОЛНЫЙ СКАНЕР BLENDSHAPES И СВЯЗАННЫХ PHYSBONES (VRCAvatarDescriptor + MA + VRCFury!)
        // ==========================================================================================
        public static List<AnimatorController> CollectAllAvatarControllers(GameObject avatarRoot, string outputBaseFolder)
        {
            var result = new List<AnimatorController>();
            if (avatarRoot == null) return result;

            void AddRaw(RuntimeAnimatorController raw)
            {
                AnimatorController ac = raw is AnimatorController c ? c
                    : (raw is AnimatorOverrideController aoc ? aoc.runtimeAnimatorController as AnimatorController : null);
                if (ac != null && !result.Contains(ac))
                    result.Add(ac);
            }

            // 1. VRCAvatarDescriptor
            foreach (var comp in avatarRoot.GetComponents<Component>())
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                var so = new SerializedObject(comp);
                var layers = so.FindProperty("baseAnimationLayers");
                if (layers != null && layers.isArray)
                {
                    for (int i = 0; i < layers.arraySize; i++)
                        AddRaw(layers.GetArrayElementAtIndex(i).FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController);
                }
            }

            // 2. Modular Avatar & VRCFury (включая вложенные в SerializedObject FullController!)
            foreach (var comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                string tn = comp.GetType().Name;
                if (tn == "ModularAvatarMergeAnimator")
                {
                    var so = new SerializedObject(comp);
                    AddRaw(so.FindProperty("animator")?.objectReferenceValue as RuntimeAnimatorController);
                }
                else if (tn == "VRCFury")
                {
                    try
                    {
                        var so = new SerializedObject(comp);
                        var it = so.GetIterator();
                        bool enter = true;
                        while (it.NextVisible(enter))
                        {
                            enter = true;
                            if (it.propertyType == SerializedPropertyType.ObjectReference &&
                                it.objectReferenceValue is RuntimeAnimatorController rac)
                            {
                                AddRaw(rac);
                            }
                        }
                    }
                    catch { }
                }
            }

            // 3. Наш VrcRadialStudio_FX.controller
            string baseDir = string.IsNullOrWhiteSpace(outputBaseFolder) ? "Assets/VrcRadialMenuStudio" : outputBaseFolder.Replace('\\', '/').TrimEnd('/');
            string safeAv = RadialRichTextUtility.SanitizeFileName(avatarRoot.name);
            var studioFx = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>($"{baseDir}/{safeAv}/VrcRadialStudio_FX.controller");
            if (studioFx != null) AddRaw(studioFx);

            return result;
        }

        public static void ScanExistingNodeFxMetadata(GameObject avatarRoot, string outputBaseFolder, RadialMenuNode slice)
        {
            if (avatarRoot == null || slice == null) return;
            string pName = slice.ActiveParameterName;
            if (string.IsNullOrEmpty(pName)) return;

            var ctrls = CollectAllAvatarControllers(avatarRoot, outputBaseFolder);
            if (ctrls.Count == 0) return;

            var onBs = new Dictionary<string, (SkinnedMeshRenderer smr, string path, string bs, float val)>();
            var offBs = new Dictionary<string, float>();
            var animatedPaths = new HashSet<string>(StringComparer.Ordinal);
            var triggerPbParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var ctrl in ctrls)
            {
                if (ctrl.layers == null) continue;
                foreach (var layer in ctrl.layers)
                {
                    if (layer == null || layer.stateMachine == null) continue;
                    ScanStateMachine(avatarRoot, layer.stateMachine, pName, slice.nativeControlValue, onBs, offBs, animatedPaths, triggerPbParams);
                }
            }

            // Заполняем BlendShapes
            if (slice.blendShapeRules == null) slice.blendShapeRules = new List<RadialBlendShapeRule>();
            foreach (var kv in onBs)
            {
                var info = kv.Value;
                if (slice.blendShapeRules.Any(r => r != null && r.targetRenderer == info.smr && r.blendShapeName == info.bs))
                    continue;
                float offV = offBs.TryGetValue(kv.Key, out float ov) ? ov : 0f;
                slice.blendShapeRules.Add(new RadialBlendShapeRule
                {
                    targetRenderer = info.smr,
                    targetRendererPath = info.path,
                    blendShapeName = info.bs,
                    valueWhenOn = info.val,
                    valueWhenOff = offV
                });
            }

            // Заполняем родные объекты одежды/мешей этой кнопки (отфильтровываем частицы, VFX и внутренние контейнеры!)
            slice.nativeLinkedObjects = new List<GameObject>();
            foreach (var ap in animatedPaths)
            {
                if (string.IsNullOrEmpty(ap)) continue;
                var tr = avatarRoot.transform.Find(ap);
                if (tr == null || tr.gameObject == avatarRoot) continue;
                var go = tr.gameObject;
                if (IsInternalVfxOrParticleObject(go)) continue;
                bool hasVisibleMesh = go.GetComponent<SkinnedMeshRenderer>() != null || go.GetComponent<MeshRenderer>() != null;
                if (!hasVisibleMesh) continue;
                if (!slice.nativeLinkedObjects.Contains(go))
                    slice.nativeLinkedObjects.Add(go);
            }

            // Заполняем связанные VRCPhysBones (по анимированным путям И по триггерам _Stretch/_IsGrabbed)
            slice.linkedPhysBones = new List<RadialPhysBoneBindingInfo>();
            var seenPbGos = new HashSet<GameObject>();
            foreach (var comp in avatarRoot.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp.GetType().Name != "VRCPhysBone") continue;
                string pbPath = AnimationUtility.CalculateTransformPath(comp.transform, avatarRoot.transform);
                var soPb = new SerializedObject(comp);
                string pbParam = soPb.FindProperty("parameter")?.stringValue ?? string.Empty;

                bool isTrigger = !string.IsNullOrEmpty(pbParam) && triggerPbParams.Contains(pbParam);
                bool isToggled = animatedPaths.Any(ap =>
                    !string.IsNullOrEmpty(ap) && (string.Equals(pbPath, ap, StringComparison.Ordinal) || pbPath.StartsWith(ap + "/", StringComparison.Ordinal)));

                if ((isTrigger || isToggled) && seenPbGos.Add(comp.gameObject))
                {
                    slice.linkedPhysBones.Add(new RadialPhysBoneBindingInfo
                    {
                        physBoneObject = comp.gameObject,
                        parameterName = pbParam,
                        relation = isTrigger ? "Trigger" : "Toggle"
                    });
                }
            }
        }

        private static bool IsInternalVfxOrParticleObject(GameObject go)
        {
            if (go == null) return true;
            if (go.GetComponent<ParticleSystem>() != null || go.GetComponent<ParticleSystemRenderer>() != null) return true;
            if (go.GetComponent<TrailRenderer>() != null || go.GetComponent<LineRenderer>() != null) return true;
            Transform cur = go.transform;
            while (cur != null)
            {
                string n = cur.name;
                if (n.IndexOf("DissolveVFX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("LaserGrid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("VFX_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Particles", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        private static void ScanStateMachine(
            GameObject avatarRoot,
            AnimatorStateMachine sm,
            string paramName,
            float targetValue,
            Dictionary<string, (SkinnedMeshRenderer smr, string path, string bs, float val)> onBs,
            Dictionary<string, float> offBs,
            HashSet<string> animatedPaths,
            HashSet<string> triggerPbParams)
        {
            if (sm == null) return;

            if (sm.states != null)
            {
                foreach (var cs in sm.states)
                {
                    var st = cs.state;
                    if (st == null || st.motion == null) continue;

                    if (st.timeParameterActive && string.Equals(st.timeParameter, paramName, StringComparison.Ordinal))
                        ExtractMotionTimeCurves(avatarRoot, st.motion, onBs, offBs, animatedPaths);

                    if (st.motion is BlendTree bt)
                        ScanBlendTree(avatarRoot, bt, paramName, targetValue, onBs, offBs, animatedPaths);
                }
            }

            var allTrans = new List<AnimatorStateTransition>();
            if (sm.anyStateTransitions != null)
                foreach (var t in sm.anyStateTransitions) if (t != null) allTrans.Add(t);
            if (sm.states != null)
            {
                foreach (var cs in sm.states)
                    if (cs.state != null && cs.state.transitions != null)
                        foreach (var t in cs.state.transitions) if (t != null) allTrans.Add(t);
            }

            bool layerUsesTargetParam = false;
            foreach (var tr in allTrans)
            {
                if (tr.destinationState == null || tr.conditions == null) continue;
                foreach (var cond in tr.conditions)
                {
                    if (!string.Equals(cond.parameter, paramName, StringComparison.Ordinal)) continue;
                    layerUsesTargetParam = true;

                    bool isOn =
                        cond.mode == AnimatorConditionMode.If ||
                        (cond.mode == AnimatorConditionMode.Equals && Mathf.Approximately(cond.threshold, targetValue)) ||
                        (cond.mode == AnimatorConditionMode.Greater && cond.threshold < targetValue);

                    bool isOff =
                        cond.mode == AnimatorConditionMode.IfNot ||
                        (cond.mode == AnimatorConditionMode.NotEqual && Mathf.Approximately(cond.threshold, targetValue)) ||
                        (cond.mode == AnimatorConditionMode.Equals && Mathf.Approximately(cond.threshold, 0f) && !Mathf.Approximately(targetValue, 0f)) ||
                        (cond.mode == AnimatorConditionMode.Less && cond.threshold <= targetValue);

                    if (isOn) ExtractMotionCurves(avatarRoot, tr.destinationState.motion, true, onBs, offBs, animatedPaths);
                    else if (isOff) ExtractMotionCurves(avatarRoot, tr.destinationState.motion, false, onBs, offBs, animatedPaths);
                }
            }

            if (layerUsesTargetParam)
            {
                foreach (var tr in allTrans)
                {
                    if (tr.conditions == null) continue;
                    foreach (var cond in tr.conditions)
                    {
                        if (string.IsNullOrEmpty(cond.parameter)) continue;
                        if (cond.parameter.EndsWith("_Stretch", StringComparison.OrdinalIgnoreCase))
                            triggerPbParams.Add(cond.parameter.Substring(0, cond.parameter.Length - "_Stretch".Length));
                        else if (cond.parameter.EndsWith("_IsGrabbed", StringComparison.OrdinalIgnoreCase))
                            triggerPbParams.Add(cond.parameter.Substring(0, cond.parameter.Length - "_IsGrabbed".Length));
                    }
                }
            }

            if (sm.stateMachines != null)
            {
                foreach (var sub in sm.stateMachines)
                    ScanStateMachine(avatarRoot, sub.stateMachine, paramName, targetValue, onBs, offBs, animatedPaths, triggerPbParams);
            }
        }

        private static void ScanBlendTree(
            GameObject avatarRoot,
            BlendTree bt,
            string paramName,
            float targetValue,
            Dictionary<string, (SkinnedMeshRenderer smr, string path, string bs, float val)> onBs,
            Dictionary<string, float> offBs,
            HashSet<string> animatedPaths)
        {
            if (bt == null || bt.children == null) return;
            if (bt.blendType == BlendTreeType.Direct)
            {
                foreach (var ch in bt.children)
                {
                    if (string.Equals(ch.directBlendParameter, paramName, StringComparison.Ordinal))
                        ExtractMotionTimeCurves(avatarRoot, ch.motion, onBs, offBs, animatedPaths);
                    else if (ch.motion is BlendTree sub)
                        ScanBlendTree(avatarRoot, sub, paramName, targetValue, onBs, offBs, animatedPaths);
                }
                return;
            }

            if (string.Equals(bt.blendParameter, paramName, StringComparison.Ordinal))
            {
                foreach (var ch in bt.children)
                {
                    if (Mathf.Approximately(ch.threshold, 0f) && !Mathf.Approximately(targetValue, 0f))
                        ExtractMotionCurves(avatarRoot, ch.motion, false, onBs, offBs, animatedPaths);
                    else if (Mathf.Approximately(ch.threshold, targetValue) || ch.threshold > 0.5f)
                        ExtractMotionCurves(avatarRoot, ch.motion, true, onBs, offBs, animatedPaths);
                }
            }
            else
            {
                foreach (var ch in bt.children)
                    if (ch.motion is BlendTree sub)
                        ScanBlendTree(avatarRoot, sub, paramName, targetValue, onBs, offBs, animatedPaths);
            }
        }

        private static void ExtractMotionTimeCurves(
            GameObject avatarRoot,
            Motion motion,
            Dictionary<string, (SkinnedMeshRenderer smr, string path, string bs, float val)> onBs,
            Dictionary<string, float> offBs,
            HashSet<string> animatedPaths)
        {
            if (motion is AnimationClip clip)
            {
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (!string.IsNullOrEmpty(b.path)) animatedPaths.Add(b.path);
                    if (b.type != typeof(SkinnedMeshRenderer) || string.IsNullOrEmpty(b.propertyName) || !b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
                        continue;

                    string bsName = b.propertyName.Substring("blendShape.".Length);
                    Transform tr = string.IsNullOrEmpty(b.path) ? avatarRoot.transform : avatarRoot.transform.Find(b.path);
                    var smr = tr != null ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr == null) continue;

                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;

                    string key = $"{b.path}::{bsName}";
                    onBs[key] = (smr, b.path, bsName, curve.keys[curve.length - 1].value);
                    offBs[key] = curve.keys[0].value;
                }
            }
            else if (motion is BlendTree bt && bt.children != null)
            {
                foreach (var ch in bt.children)
                    ExtractMotionTimeCurves(avatarRoot, ch.motion, onBs, offBs, animatedPaths);
            }
        }

        private static void ExtractMotionCurves(
            GameObject avatarRoot,
            Motion motion,
            bool isOn,
            Dictionary<string, (SkinnedMeshRenderer smr, string path, string bs, float val)> onBs,
            Dictionary<string, float> offBs,
            HashSet<string> animatedPaths)
        {
            if (motion is AnimationClip clip)
            {
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (!string.IsNullOrEmpty(b.path)) animatedPaths.Add(b.path);
                    if (b.type != typeof(SkinnedMeshRenderer) || string.IsNullOrEmpty(b.propertyName) || !b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
                        continue;

                    string bsName = b.propertyName.Substring("blendShape.".Length);
                    Transform tr = string.IsNullOrEmpty(b.path) ? avatarRoot.transform : avatarRoot.transform.Find(b.path);
                    var smr = tr != null ? tr.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr == null) continue;

                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;

                    string key = $"{b.path}::{bsName}";
                    float val = curve.keys[curve.length - 1].value;
                    if (isOn) onBs[key] = (smr, b.path, bsName, val);
                    else offBs[key] = val;
                }
            }
            else if (motion is BlendTree bt && bt.children != null)
            {
                foreach (var ch in bt.children)
                    ExtractMotionCurves(avatarRoot, ch.motion, isOn, onBs, offBs, animatedPaths);
            }
        }

        // ==========================================================================================
        // САМОСТОЯТЕЛЬНАЯ СБОРКА (КЛИПЫ + FX КОНТРОЛЛЕР + ПАРАМЕТРЫ + ЗАПИСЬ КНОПОК В НУЖНУЮ ПАПКУ!)
        // ==========================================================================================
        public struct BuildSummary
        {
            public int itemsBuilt;
            public int slidersBuilt;
            public int existingOverridesBuilt;
        }

        public static BuildSummary BuildAll(
            GameObject avatarRoot,
            string outputBaseFolder,
            RadialMenuNode rootMenu,
            List<RadialParamDebugInfo> existingAvatarParams,
            Func<RadialMenuNode, List<GameObject>> resolveHiddenObjectsFunc)
        {
            var summary = new BuildSummary();
            if (avatarRoot == null || rootMenu == null) return summary;

            string avFolder = EnsureAssetFolder(GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder));
            string clipsFolder = EnsureAssetFolder($"{avFolder}/Clips");
            string menusFolder = EnsureAssetFolder($"{avFolder}/Menus");
            string liteMatsFolder = $"{avFolder}/LiteMaterials";

            var newItems = new List<(RadialMenuNode node, RadialMenuNode parentFolder)>();
            var outfitFolders = new List<(RadialMenuNode folder, List<RadialMenuNode> outfits)>();
            var newSliders = new List<(RadialMenuNode node, RadialMenuNode parentFolder)>();
            var existingBsOverrides = new List<RadialMenuNode>();
            var outfitFolderFloatNodes = new HashSet<RadialMenuNode>();
            var parentMap = new Dictionary<RadialMenuNode, RadialMenuNode>();

            ScriptableObject avatarParamsAsset = null;
            foreach (var comp in avatarRoot.GetComponents<Component>())
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                avatarParamsAsset = new SerializedObject(comp).FindProperty("expressionParameters")?.objectReferenceValue as ScriptableObject;
                if (avatarParamsAsset != null) break;
            }

            // Неразрушающая изоляция меню: клонируем родные VRCExpressionsMenu префаба в папку ЭТОГО ID аватара,
            // чтобы исходный префаб и другие копии аватара на диске НИКОГДА не загрязнялись!
            EnsureAvatarIsolatedMenus(avatarRoot, rootMenu, avFolder, menusFolder);

            // 1) Сначала назначаем КАЖДОЙ папке в дереве ГАРАНТИРОВАННО УНИКАЛЬНЫЙ VRCExpressionsMenu-ассет
            //    (даже если вложенные папки обе называются "Folder", они НИКОГДА не делят один Menu_Folder.asset!).
            var usedMenuAssets = new HashSet<ScriptableObject>();
            var usedMenuPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (rootMenu.folderMenuAsset != null)
            {
                usedMenuAssets.Add(rootMenu.folderMenuAsset);
                string rp = AssetDatabase.GetAssetPath(rootMenu.folderMenuAsset);
                if (!string.IsNullOrEmpty(rp)) usedMenuPaths.Add(rp);
            }
            AssignUniqueFolderMenuAssetsRecursive(rootMenu, menusFolder, string.Empty, usedMenuAssets, usedMenuPaths, parentMap, avatarParamsAsset);

            CollectBuildTargetsRecursive(rootMenu, newItems, outfitFolders, newSliders, existingBsOverrides, resolveHiddenObjectsFunc, rootMenu, outfitFolderFloatNodes);
            AssignUniqueStudioParameterNames(rootMenu);

            if (newItems.Count == 0 && outfitFolders.Count == 0 && newSliders.Count == 0 && existingBsOverrides.Count == 0)
            {
                ClearStudioOwnedFolderMenusRecursive(rootMenu);
                LinkSubMenuFoldersRecursive(rootMenu);
                CleanAutoMaterialSwapControlsRecursive(rootMenu);
                PruneStaleStudioControlsRecursive(rootMenu);

                var oldInstaller = avatarRoot.transform.Find("VrcRadialStudio_Installer");
                if (oldInstaller != null) UnityEngine.Object.DestroyImmediate(oldInstaller.gameObject);
                SyncIsolatedAvatarExpressionParameters(avatarRoot, avFolder, new List<(string name, string type, float defVal)>());
                CleanupOrphanedMatSwapClips(clipsFolder, null);
                CleanupOrphanedStudioMenuAssets(menusFolder, rootMenu);
                VrcRadialDissolveBridge.CleanupOrphanedRadialVfxOnAvatar(avatarRoot, null, null);
                SaveProjectManifest(avatarRoot, avFolder, rootMenu, resolveHiddenObjectsFunc);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return summary;
            }

            // Отключаем встроенные Modular Avatar тогглы/меню внутри самой одежды, если этими префабами управляет VrcRadialMenuStudio
            // (чтобы MA MergeAnimator не держал меши выключенными по m_IsActive=0 и не плодил дублирующие кнопки в меню).
            var managedStudioObjs = new List<GameObject>();
            foreach (var ni in newItems)
                if (ni.node?.targetObjects != null) managedStudioObjs.AddRange(ni.node.targetObjects);
            foreach (var og in outfitFolders)
                if (og.outfits != null)
                    foreach (var on in og.outfits)
                        if (on?.targetObjects != null) managedStudioObjs.AddRange(on.targetObjects);
            NeutralizeConflictingClothModularAvatarToggles(avatarRoot, managedStudioObjs, avFolder);

            var allPhysBoneManaged = new List<GameObject>(managedStudioObjs);
            foreach (var ni in newItems)
            {
                if (ni.node?.hideWhileActiveExtraObjects != null) allPhysBoneManaged.AddRange(ni.node.hideWhileActiveExtraObjects);
                if (ni.node?.enableWhileActiveExtraObjects != null) allPhysBoneManaged.AddRange(ni.node.enableWhileActiveExtraObjects);
            }
            foreach (var og in outfitFolders)
                if (og.outfits != null)
                    foreach (var on in og.outfits)
                    {
                        if (on?.hideWhileActiveExtraObjects != null) allPhysBoneManaged.AddRange(on.hideWhileActiveExtraObjects);
                        if (on?.enableWhileActiveExtraObjects != null) allPhysBoneManaged.AddRange(on.enableWhileActiveExtraObjects);
                    }
            SanitizeManagedPhysBonesAndAnimators(avatarRoot, allPhysBoneManaged);

            // Создаём временный FX-контроллер и подменяем рабочий VrcRadialStudio_FX.controller только после успешной сборки,
            // чтобы любая неожиданная ошибка сборки НИКОГДА не уничтожала уже работающий FX и меню!
            string ctrlPath = $"{avFolder}/VrcRadialStudio_FX.controller";
            string tempCtrlPath = $"{avFolder}/VrcRadialStudio_FX_Building.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(tempCtrlPath) != null)
                AssetDatabase.DeleteAsset(tempCtrlPath);
            var fxCtrl = AnimatorController.CreateAnimatorControllerAtPath(tempCtrlPath);
            int addedLayers = 0;

            try
            {

            var emptyClip = CreateOrReplaceClip($"{clipsFolder}/VrcRadialStudio_Empty.anim", new AnimationClip { name = "VrcRadialStudio_Empty" });

            var paramDefs = new List<(string name, string type, float defVal)>();
            var addedParamNames = new HashSet<string>(StringComparer.Ordinal);
            var activeLiteVfxParams = new HashSet<string>(StringComparer.Ordinal);
            var activeFullVfxParams = new HashSet<string>(StringComparer.Ordinal);

            void RegisterParam(string pName, string pType, float defVal)
            {
                if (string.IsNullOrEmpty(pName) || !addedParamNames.Add(pName)) return;
                paramDefs.Add((pName, pType, defVal));
            }

            // Сначала очищаем outfitGroupParamName / собираем HideMap, чтобы последующий анализ был чистым
            var resolvedHideMap = new Dictionary<RadialMenuNode, List<GameObject>>();
            foreach (var entry in newItems)
            {
                entry.node.outfitGroupParamName = string.Empty;
                entry.node.outfitGroupValue = 0;
                resolvedHideMap[entry.node] = resolveHiddenObjectsFunc != null
                    ? resolveHiddenObjectsFunc(entry.node)
                    : new List<GameObject>();
            }

            // Предварительно определяем «Предмет по умолчанию (если всё снято)» в папках «Меню одежды»
            // (или для Float-наряда с расцветками в «Меню нарядов»):
            // если в папке задан fallback и ни один предмет не включён при спавне — включаем fallback при спавне!
            var clothingFallbackByFolder = new Dictionary<RadialMenuNode, RadialMenuNode>();
            foreach (var grp in newItems.GroupBy(x => x.parentFolder))
            {
                if (grp.Key == null) continue;
                bool isClothing = grp.Key.folderMode == RadialFolderMode.Clothing;
                bool isOutfitsWithFloatFb = grp.Key.folderMode == RadialFolderMode.Outfits &&
                    grp.Any(it => it.node != null && outfitFolderFloatNodes.Contains(it.node) && it.node.isDefaultFallbackInFolder);
                if (!isClothing && !isOutfitsWithFloatFb) continue;

                RadialMenuNode fb = null;
                bool anySpawnOn = false;
                foreach (var it in grp)
                {
                    if (it.node.defaultActiveAtSpawn) anySpawnOn = true;
                    if (it.node.isDefaultFallbackInFolder)
                    {
                        if (fb == null) fb = it.node;
                        else it.node.isDefaultFallbackInFolder = false;
                    }
                }
                if (grp.Key.folderMode == RadialFolderMode.Outfits)
                {
                    var matchOutfitGrp = outfitFolders.FirstOrDefault(og => og.folder == grp.Key);
                    if (matchOutfitGrp.outfits != null && matchOutfitGrp.outfits.Any(o => o != null && o.defaultActiveAtSpawn))
                        anySpawnOn = true;
                }
                if (fb != null)
                {
                    if (!anySpawnOn) fb.defaultActiveAtSpawn = true;
                    clothingFallbackByFolder[grp.Key] = fb;
                }
            }

            // Если в Outfits-папке уже есть активный при спавне обычный (Int) наряд — не даём fallback-вещам перехватывать спавн
            // и заранее настраиваем outfitParam для каждого Outfits-наряда (чтобы typedTurnOffByNode видел RadialOutfit_*!)
            var outfitFolderConfigs = new List<(RadialMenuNode folder, List<RadialMenuNode> outfits, string safeFolder, string outfitParam, int defaultOutfitIdx, int fallbackOutfitVal)>();
            var outfitParamByFolder = new Dictionary<RadialMenuNode, string>();

            var mutualResetParams = new Dictionary<RadialMenuNode, List<string>>();
            var mutualExcludedObjs = new Dictionary<RadialMenuNode, HashSet<GameObject>>();
            var mutualPairs = new HashSet<(RadialMenuNode, RadialMenuNode)>();

            bool NodeHidesOther(RadialMenuNode a, RadialMenuNode b)
            {
                if (a == null || b == null || a == b) return false;
                if (a.hideWhileActiveMenuNodes != null)
                {
                    foreach (var hn in a.hideWhileActiveMenuNodes)
                    {
                        if (hn == b) return true;
                        if (hn != null && hn.IsFolder && FolderContainsNodeRecursive(hn, b)) return true;
                    }
                }
                if (resolvedHideMap.TryGetValue(a, out var aHides) && aHides != null && b.targetObjects != null)
                {
                    foreach (var go in b.targetObjects)
                        if (go != null && aHides.Contains(go)) return true;
                }
                return false;
            }

            bool NodeEnablesOther(RadialMenuNode a, RadialMenuNode b)
            {
                if (a == null || b == null || a == b) return false;
                var leaves = new List<RadialMenuNode>();
                var extra = new List<GameObject>();
                CollectEnableWhileActiveTargets(rootMenu, a, leaves, extra);
                return leaves.Contains(b);
            }

            for (int i = 0; i < newItems.Count; i++)
            {
                var a = newItems[i].node;
                for (int j = i + 1; j < newItems.Count; j++)
                {
                    var b = newItems[j].node;
                    if (NodeEnablesOther(a, b) || NodeEnablesOther(b, a)) continue;
                    // Если A скрывает B И B скрывает A — это цикличная взаимоисключающая смена (например, Джинсы <-> Юбка)!
                    // Вместо конфликтующих Override-слоёв используем VRCAvatarParameterDriver, который выключает параметр партнёра!
                    if (NodeHidesOther(a, b) && NodeHidesOther(b, a))
                    {
                        mutualPairs.Add((a, b));
                        mutualPairs.Add((b, a));
                        if (!mutualExcludedObjs.ContainsKey(a)) mutualExcludedObjs[a] = new HashSet<GameObject>();
                        if (!mutualExcludedObjs.ContainsKey(b)) mutualExcludedObjs[b] = new HashSet<GameObject>();
                        if (b.targetObjects != null) foreach (var g in b.targetObjects) if (g != null) mutualExcludedObjs[a].Add(g);
                        if (a.targetObjects != null) foreach (var g in a.targetObjects) if (g != null) mutualExcludedObjs[b].Add(g);

                        if (!a.HasMaterialVariants && !b.HasMaterialVariants)
                        {
                            if (!mutualResetParams.ContainsKey(a)) mutualResetParams[a] = new List<string>();
                            if (!mutualResetParams.ContainsKey(b)) mutualResetParams[b] = new List<string>();
                            string pA = a.ActiveParameterName;
                            string pB = b.ActiveParameterName;
                            if (!string.IsNullOrEmpty(pB) && !mutualResetParams[a].Contains(pB)) mutualResetParams[a].Add(pB);
                            if (!string.IsNullOrEmpty(pA) && !mutualResetParams[b].Contains(pA)) mutualResetParams[b].Add(pA);
                        }
                    }
                }
            }

            // Объединяем взаимоисключающие группы (2, 3+ вещей с A<->B) с включённым Dissolve в ЕДИНЫЙ Int-пул!
            // Слоты с HasMaterialVariants исключены из пула, чтобы сохранить единую Float-кнопку!
            var pooledNodes = new HashSet<RadialMenuNode>();
            var mutualDissolvePools = new List<List<(RadialMenuNode node, RadialMenuNode parentFolder)>>();
            {
                var adj = new Dictionary<RadialMenuNode, List<RadialMenuNode>>();
                for (int i = 0; i < newItems.Count; i++)
                {
                    var a = newItems[i].node;
                    if (a.transitionMode != RadialTransitionMode.Dissolve || a.HasMaterialVariants || a.HasAnyInvertedTargetObjects()) continue;
                    for (int j = i + 1; j < newItems.Count; j++)
                    {
                        var b = newItems[j].node;
                        if (b.transitionMode != RadialTransitionMode.Dissolve || b.HasMaterialVariants || b.HasAnyInvertedTargetObjects()) continue;
                        if (NodeEnablesOther(a, b) || NodeEnablesOther(b, a)) continue;
                        if (NodeHidesOther(a, b) && NodeHidesOther(b, a))
                        {
                            if (!adj.ContainsKey(a)) adj[a] = new List<RadialMenuNode>();
                            if (!adj.ContainsKey(b)) adj[b] = new List<RadialMenuNode>();
                            adj[a].Add(b);
                            adj[b].Add(a);
                        }
                    }
                }

                var visitedPool = new HashSet<RadialMenuNode>();
                var entryByNode = newItems.ToDictionary(e => e.node, e => e);
                foreach (var kv in adj)
                {
                    if (!visitedPool.Add(kv.Key)) continue;
                    var comp = new List<(RadialMenuNode node, RadialMenuNode parentFolder)>();
                    var q = new Queue<RadialMenuNode>();
                    q.Enqueue(kv.Key);
                    while (q.Count > 0)
                    {
                        var curN = q.Dequeue();
                        if (entryByNode.TryGetValue(curN, out var ent)) comp.Add(ent);
                        if (adj.TryGetValue(curN, out var neigh))
                            foreach (var nb in neigh)
                                if (visitedPool.Add(nb)) q.Enqueue(nb);
                    }
                    if (comp.Count >= 2)
                    {
                        mutualDissolvePools.Add(comp);
                        foreach (var e in comp) pooledNodes.Add(e.node);
                    }
                }
            }

            // 1A-Pool setup: назначаем outfitGroupParamName / outfitGroupValue заранее,
            // чтобы typedTurnOffByNode и CollectNonIgnoredFallbackSiblings видели итоговые Int/Float/Bool параметры!
            var poolConfigs = new List<(List<(RadialMenuNode node, RadialMenuNode parentFolder)> pool, int counter, string poolParam, int defaultPoolIdx, int fallbackPoolVal)>();
            int poolCounter = 0;
            foreach (var pool in mutualDissolvePools)
            {
                poolCounter++;
                string poolSafe = RadialRichTextUtility.SanitizeFileName(pool[0].node.title);
                string poolParam = $"RadialPool_{poolCounter}_{poolSafe}";

                int defaultPoolIdx = 0;
                int fallbackPoolVal = 0;
                for (int i = 0; i < pool.Count; i++)
                {
                    var n = pool[i].node;
                    n.outfitGroupParamName = poolParam;
                    n.outfitGroupValue = i + 1;
                    if (n.defaultActiveAtSpawn)
                    {
                        if (defaultPoolIdx == 0) defaultPoolIdx = i + 1;
                        else n.defaultActiveAtSpawn = false;
                    }
                    if (n.isDefaultFallbackInFolder)
                    {
                        if (fallbackPoolVal == 0) fallbackPoolVal = i + 1;
                        else n.isDefaultFallbackInFolder = false;
                    }
                }
                if (fallbackPoolVal > 0 && defaultPoolIdx == 0)
                {
                    defaultPoolIdx = fallbackPoolVal;
                    pool[fallbackPoolVal - 1].node.defaultActiveAtSpawn = true;
                }
                poolConfigs.Add((pool, poolCounter, poolParam, defaultPoolIdx, fallbackPoolVal));
            }

            // 1B setup: назначаем outfitParam / outfitGroupValue нарядам в Outfits-папках заранее
            var usedOutfitParams = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in outfitFolders)
            {
                var folder = group.folder;
                var outfits = group.outfits;
                if (outfits == null || outfits.Count == 0) continue;

                string safeFolder = BuildUniqueFolderKey(folder, parentMap, usedOutfitParams);
                string outfitParam = $"RadialOutfit_{safeFolder}";
                usedOutfitParams.Add(outfitParam);
                outfitParamByFolder[folder] = outfitParam;

                bool hasExplicitActiveFloat = newItems.Any(e =>
                    e.parentFolder == folder && e.node != null && outfitFolderFloatNodes.Contains(e.node) &&
                    e.node.defaultActiveAtSpawn && !e.node.isDefaultFallbackInFolder);

                int defaultOutfitIdx = 0;
                int fallbackOutfitVal = 0;
                for (int i = 0; i < outfits.Count; i++)
                {
                    outfits[i].outfitGroupParamName = outfitParam;
                    outfits[i].outfitGroupValue = i + 1;
                    if (outfits[i].defaultActiveAtSpawn)
                    {
                        if (hasExplicitActiveFloat && outfits[i].isDefaultFallbackInFolder)
                            outfits[i].defaultActiveAtSpawn = false;
                        else if (defaultOutfitIdx == 0)
                            defaultOutfitIdx = i + 1;
                        else
                            outfits[i].defaultActiveAtSpawn = false;
                    }
                    if (outfits[i].isDefaultFallbackInFolder)
                    {
                        if (fallbackOutfitVal == 0) fallbackOutfitVal = i + 1;
                        else outfits[i].isDefaultFallbackInFolder = false;
                    }
                }
                if (fallbackOutfitVal > 0 && defaultOutfitIdx == 0 && !hasExplicitActiveFloat)
                {
                    defaultOutfitIdx = fallbackOutfitVal;
                    outfits[fallbackOutfitVal - 1].defaultActiveAtSpawn = true;
                }
                outfitFolderConfigs.Add((folder, outfits, safeFolder, outfitParam, defaultOutfitIdx, fallbackOutfitVal));
            }

            // Если в Outfits-папке уже есть явно активный при спавне обычный (Int) наряд, а Float-наряд включился только как Default — уступаем спавн!
            foreach (var ocfg in outfitFolderConfigs)
            {
                bool hasExplicitIntSpawn = ocfg.defaultOutfitIdx > 0 && !ocfg.outfits[ocfg.defaultOutfitIdx - 1].isDefaultFallbackInFolder;
                if (!hasExplicitIntSpawn) continue;
                foreach (var entry in newItems)
                {
                    if (entry.parentFolder == ocfg.folder && entry.node != null && outfitFolderFloatNodes.Contains(entry.node) && entry.node.isDefaultFallbackInFolder)
                        entry.node.defaultActiveAtSpawn = false;
                }
            }

            // Если в папке один из Float-нарядов (или любой другой наряд) включён при спавне И скрывает другой наряд / пул,
            // а другой наряд был включён по умолчанию только из-за галочки Default — уступаем спавн выбранному явно наряду!
            foreach (var entryA in newItems)
            {
                var a = entryA.node;
                if (a == null || !a.defaultActiveAtSpawn) continue;
                bool aIsExplicit = !a.isDefaultFallbackInFolder;
                if (!aIsExplicit) continue;

                foreach (var entryB in newItems)
                {
                    var b = entryB.node;
                    if (b == null || b == a || !b.defaultActiveAtSpawn) continue;
                    bool conflictAB = NodeHidesOther(a, b) && (NodeHidesOther(b, a) || pooledNodes.Contains(b) || b.isDefaultFallbackInFolder || b.HasMaterialVariants);
                    bool sameOutfits = entryA.parentFolder != null && entryA.parentFolder == entryB.parentFolder && entryA.parentFolder.folderMode == RadialFolderMode.Outfits;
                    if ((conflictAB || sameOutfits) && (b.isDefaultFallbackInFolder || sameOutfits))
                    {
                        b.defaultActiveAtSpawn = false;
                        if (pooledNodes.Contains(b))
                        {
                            for (int pi = 0; pi < poolConfigs.Count; pi++)
                            {
                                var pc = poolConfigs[pi];
                                int idxInPool = pc.pool.FindIndex(x => x.node == b);
                                if (idxInPool >= 0 && pc.defaultPoolIdx == idxInPool + 1)
                                    poolConfigs[pi] = (pc.pool, pc.counter, pc.poolParam, 0, pc.fallbackPoolVal);
                            }
                        }
                    }
                }
            }

            // Подготавливаем направленные и взаимные сбросы для Float-нарядов с расцветками (0% = выкл)
            AnimatorControllerParameterType GetNodeRuntimeParamType(RadialMenuNode n)
            {
                if (n == null) return AnimatorControllerParameterType.Bool;
                if (!string.IsNullOrEmpty(n.outfitGroupParamName)) return AnimatorControllerParameterType.Int;
                if (n.HasMaterialVariants) return AnimatorControllerParameterType.Float;
                return AnimatorControllerParameterType.Bool;
            }

            var typedTurnOffByNode = new Dictionary<RadialMenuNode, List<(string paramName, AnimatorControllerParameterType paramType)>>();
            var poolTurnOffByParam = new Dictionary<string, List<(string paramName, AnimatorControllerParameterType paramType)>>(StringComparer.Ordinal);
            void AddTypedTurnOff(RadialMenuNode src, RadialMenuNode dst)
            {
                if (src == null || dst == null || src == dst) return;
                string dp = dst.ActiveParameterName;
                if (string.IsNullOrEmpty(dp) || string.Equals(dp, src.ActiveParameterName, StringComparison.Ordinal)) return;
                var dt = GetNodeRuntimeParamType(dst);
                if (!typedTurnOffByNode.TryGetValue(src, out var list))
                {
                    list = new List<(string, AnimatorControllerParameterType)>();
                    typedTurnOffByNode[src] = list;
                }
                if (!list.Any(x => string.Equals(x.paramName, dp, StringComparison.Ordinal)))
                    list.Add((dp, dt));

                if (!string.IsNullOrEmpty(src.outfitGroupParamName))
                {
                    if (!poolTurnOffByParam.TryGetValue(src.outfitGroupParamName, out var plist))
                    {
                        plist = new List<(string, AnimatorControllerParameterType)>();
                        poolTurnOffByParam[src.outfitGroupParamName] = plist;
                    }
                    if (!plist.Any(x => string.Equals(x.paramName, dp, StringComparison.Ordinal)))
                        plist.Add((dp, dt));
                }
            }

            for (int i = 0; i < newItems.Count; i++)
            {
                var a = newItems[i].node;
                var pa = newItems[i].parentFolder;
                for (int j = i + 1; j < newItems.Count; j++)
                {
                    var b = newItems[j].node;
                    var pb = newItems[j].parentFolder;
                    bool samePool = pooledNodes.Contains(a) && pooledNodes.Contains(b) &&
                                    !string.IsNullOrEmpty(a.outfitGroupParamName) &&
                                    string.Equals(a.outfitGroupParamName, b.outfitGroupParamName, StringComparison.Ordinal);
                    if (samePool) continue;
                    if (NodeEnablesOther(a, b) || NodeEnablesOther(b, a)) continue;

                    bool sameOutfits = pa != null && pa == pb && pa.folderMode == RadialFolderMode.Outfits;
                    bool aHidesB = NodeHidesOther(a, b);
                    bool bHidesA = NodeHidesOther(b, a);
                    bool mutualFlag = mutualPairs.Contains((a, b));

                    bool aAutoSwitchB = aHidesB && (bHidesA || pooledNodes.Contains(b) || b.isDefaultFallbackInFolder || b.HasMaterialVariants);
                    bool bAutoSwitchA = bHidesA && (aHidesB || pooledNodes.Contains(a) || a.isDefaultFallbackInFolder || a.HasMaterialVariants);

                    if (sameOutfits || mutualFlag || aAutoSwitchB || bAutoSwitchA)
                    {
                        AddTypedTurnOff(a, b);
                        AddTypedTurnOff(b, a);
                        if (!mutualExcludedObjs.ContainsKey(a)) mutualExcludedObjs[a] = new HashSet<GameObject>();
                        if (!mutualExcludedObjs.ContainsKey(b)) mutualExcludedObjs[b] = new HashSet<GameObject>();
                        if (b.targetObjects != null) foreach (var g in b.targetObjects) if (g != null) mutualExcludedObjs[a].Add(g);
                        if (a.targetObjects != null) foreach (var g in a.targetObjects) if (g != null) mutualExcludedObjs[b].Add(g);
                    }
                }
            }

            // Связываем Float-наряды в Outfits-папках (или с HideWhileActive на Outfits-наряд) с обычными Int-нарядами
            foreach (var entry in newItems)
            {
                var fn = entry.node;
                var pFolder = entry.parentFolder;
                if (fn == null) continue;
                foreach (var ocfg in outfitFolderConfigs)
                {
                    bool sameOutfits = pFolder == ocfg.folder && outfitFolderFloatNodes.Contains(fn);
                    foreach (var o in ocfg.outfits)
                    {
                        if (o == null || o == fn) continue;
                        if (NodeEnablesOther(fn, o) || NodeEnablesOther(o, fn)) continue;
                        if (sameOutfits || (NodeHidesOther(fn, o) && (NodeHidesOther(o, fn) || fn.HasMaterialVariants || o.isDefaultFallbackInFolder)))
                        {
                            AddTypedTurnOff(fn, o);
                            AddTypedTurnOff(o, fn);
                            if (!mutualExcludedObjs.ContainsKey(fn)) mutualExcludedObjs[fn] = new HashSet<GameObject>();
                            if (o.targetObjects != null) foreach (var g in o.targetObjects) if (g != null) mutualExcludedObjs[fn].Add(g);
                        }
                    }
                }
            }

            // Вычисляем общие мировые Y-границы (верх/низ) для каждой папки «Меню нарядов» с учётом И обычных Int-нарядов, И Float-нарядов с расцветками,
            // чтобы граница среза совпадала идеально по высоте и работал ползунок «Стык линий»!
            var outfitFolderBoundsByFolder = new Dictionary<RadialMenuNode, (float topY, float botY)>();
            {
                var allTrackedOutfitFolders = new HashSet<RadialMenuNode>();
                foreach (var ocfg in outfitFolderConfigs)
                    if (ocfg.folder != null) allTrackedOutfitFolders.Add(ocfg.folder);
                foreach (var ni in newItems)
                    if (ni.parentFolder != null && outfitFolderFloatNodes.Contains(ni.node))
                        allTrackedOutfitFolders.Add(ni.parentFolder);

                foreach (var oFolder in allTrackedOutfitFolders)
                {
                    var folderUnifiedObjs = new List<GameObject>();
                    var matchedCfg = outfitFolderConfigs.FirstOrDefault(c => c.folder == oFolder);
                    if (matchedCfg.outfits != null)
                    {
                        foreach (var on in matchedCfg.outfits)
                            if (on?.targetObjects != null) folderUnifiedObjs.AddRange(on.targetObjects.Where(g => g != null));
                    }
                    foreach (var ni in newItems)
                    {
                        if (ni.parentFolder == oFolder && ni.node != null && ni.node.targetObjects != null &&
                            (outfitFolderFloatNodes.Contains(ni.node) || matchedCfg.outfits == null || matchedCfg.outfits.Count == 0))
                        {
                            folderUnifiedObjs.AddRange(ni.node.targetObjects.Where(g => g != null));
                        }
                    }
                    folderUnifiedObjs = folderUnifiedObjs.Distinct().ToList();
                    if (folderUnifiedObjs.Count > 0)
                    {
                        VrcRadialDissolveBridge.ComputeUnifiedWorldYBounds(folderUnifiedObjs, out float fTopY, out float fBotY);
                        outfitFolderBoundsByFolder[oFolder] = (fTopY, fBotY);
                    }
                }
            }

            // Вычисляем единые мировые Y-границы (верх/низ) по компонентам связности взаимоисключающих нарядов/вещей
            // (включая Pool-ы, Float-наряды с расцветками, отдельные Bool-вещи и Outfits-папки),
            // чтобы при смене любых двух нарядов линии среза стартовали в одной точке и шли с одинаковой скоростью без зазора и обгона!
            var unifiedDissolveBoundsByNode = new Dictionary<RadialMenuNode, (float topY, float botY)>();
            {
                var dissolveNodes = new List<RadialMenuNode>();
                var dissolveNodeSet = new HashSet<RadialMenuNode>();
                void RegisterDissolveNode(RadialMenuNode dn)
                {
                    if (dn == null || dn.targetObjects == null || !dn.targetObjects.Any(g => g != null)) return;
                    if (dissolveNodeSet.Add(dn)) dissolveNodes.Add(dn);
                }

                foreach (var pc in poolConfigs)
                {
                    if (pc.pool == null) continue;
                    foreach (var pe in pc.pool) RegisterDissolveNode(pe.node);
                }
                foreach (var ni in newItems)
                {
                    if (ni.node == null || pooledNodes.Contains(ni.node)) continue;
                    bool inheritF = ni.parentFolder != null && outfitFolderFloatNodes.Contains(ni.node);
                    var effTm = inheritF ? ni.parentFolder.transitionMode : ni.node.transitionMode;
                    if (effTm == RadialTransitionMode.Dissolve)
                        RegisterDissolveNode(ni.node);
                }
                foreach (var ocfg in outfitFolderConfigs)
                {
                    if (ocfg.folder == null || ocfg.folder.transitionMode != RadialTransitionMode.Dissolve || ocfg.outfits == null) continue;
                    foreach (var on in ocfg.outfits) RegisterDissolveNode(on);
                }

                var swapAdj = new Dictionary<RadialMenuNode, HashSet<RadialMenuNode>>();
                void AddSwapEdge(RadialMenuNode a, RadialMenuNode b)
                {
                    if (a == null || b == null || a == b) return;
                    if (!dissolveNodeSet.Contains(a) || !dissolveNodeSet.Contains(b)) return;
                    if (!swapAdj.TryGetValue(a, out var sa)) { sa = new HashSet<RadialMenuNode>(); swapAdj[a] = sa; }
                    if (!swapAdj.TryGetValue(b, out var sb)) { sb = new HashSet<RadialMenuNode>(); swapAdj[b] = sb; }
                    sa.Add(b);
                    sb.Add(a);
                }

                foreach (var pc in poolConfigs)
                {
                    if (pc.pool == null || pc.pool.Count < 2) continue;
                    for (int i = 0; i < pc.pool.Count; i++)
                        for (int j = i + 1; j < pc.pool.Count; j++)
                            AddSwapEdge(pc.pool[i].node, pc.pool[j].node);
                }

                foreach (var ocfg in outfitFolderConfigs)
                {
                    if (ocfg.folder == null || ocfg.outfits == null) continue;
                    var folderDissolveMembers = new List<RadialMenuNode>();
                    foreach (var on in ocfg.outfits)
                        if (on != null && dissolveNodeSet.Contains(on)) folderDissolveMembers.Add(on);
                    foreach (var ni in newItems)
                        if (ni.parentFolder == ocfg.folder && ni.node != null && outfitFolderFloatNodes.Contains(ni.node) && dissolveNodeSet.Contains(ni.node))
                            folderDissolveMembers.Add(ni.node);
                    for (int i = 0; i < folderDissolveMembers.Count; i++)
                        for (int j = i + 1; j < folderDissolveMembers.Count; j++)
                            AddSwapEdge(folderDissolveMembers[i], folderDissolveMembers[j]);
                }

                for (int i = 0; i < dissolveNodes.Count; i++)
                {
                    var a = dissolveNodes[i];
                    var aObjs = a.targetObjects != null ? new HashSet<GameObject>(a.targetObjects.Where(g => g != null)) : null;
                    mutualExcludedObjs.TryGetValue(a, out var aExcl);
                    typedTurnOffByNode.TryGetValue(a, out var aTurnOffs);
                    string aParam = a.ActiveParameterName;
                    for (int j = i + 1; j < dissolveNodes.Count; j++)
                    {
                        var b = dissolveNodes[j];
                        string bParam = b.ActiveParameterName;
                        bool linked = mutualPairs.Contains((a, b)) || mutualPairs.Contains((b, a));
                        if (!linked && aTurnOffs != null && !string.IsNullOrEmpty(bParam) &&
                            aTurnOffs.Any(t => string.Equals(t.paramName, bParam, StringComparison.Ordinal)))
                            linked = true;
                        if (!linked && typedTurnOffByNode.TryGetValue(b, out var bTurnOffs) && !string.IsNullOrEmpty(aParam) &&
                            bTurnOffs.Any(t => string.Equals(t.paramName, aParam, StringComparison.Ordinal)))
                            linked = true;
                        if (!linked && aExcl != null && b.targetObjects != null && b.targetObjects.Any(g => g != null && aExcl.Contains(g)))
                            linked = true;
                        if (!linked && aObjs != null && mutualExcludedObjs.TryGetValue(b, out var bExcl) && bExcl != null && aObjs.Any(g => bExcl.Contains(g)))
                            linked = true;
                        if (linked) AddSwapEdge(a, b);
                    }
                }

                var visitedSwap = new HashSet<RadialMenuNode>();
                foreach (var start in dissolveNodes)
                {
                    if (!visitedSwap.Add(start)) continue;
                    var comp = new List<RadialMenuNode>();
                    var queue = new Queue<RadialMenuNode>();
                    queue.Enqueue(start);
                    while (queue.Count > 0)
                    {
                        var cur = queue.Dequeue();
                        comp.Add(cur);
                        if (swapAdj.TryGetValue(cur, out var nbrs))
                        {
                            foreach (var nb in nbrs)
                                if (visitedSwap.Add(nb)) queue.Enqueue(nb);
                        }
                    }

                    var compObjs = new List<GameObject>();
                    foreach (var cn in comp)
                    {
                        if (cn.targetObjects != null) compObjs.AddRange(cn.targetObjects.Where(g => g != null));
                        if (mutualExcludedObjs.TryGetValue(cn, out var cnExcl) && cnExcl != null)
                            compObjs.AddRange(cnExcl.Where(g => g != null));
                    }
                    compObjs = compObjs.Distinct().ToList();
                    if (compObjs.Count > 0)
                    {
                        VrcRadialDissolveBridge.ComputeUnifiedWorldYBounds(compObjs, out float cTopY, out float cBotY);
                        foreach (var cn in comp)
                            unifiedDissolveBoundsByNode[cn] = (cTopY, cBotY);
                    }
                }
            }

            // Словарь контролов для записи в VRCExpressionsMenu строго в порядке слотов папки (folder.children)
            var builtMenuControls = new Dictionary<RadialMenuNode, (string title, int type, string paramName, string subParamName, float val, Texture2D icon, ScriptableObject subMenu)>();

            // 0-MatSwap. Единая круговая кнопка (Float 0..1: 0% = ВЫКЛ, 1–100% = N расцветок) — СТРОГО ДО слоёв Dissolve / Toggle / Outfit!
            var usedMatSwapClipPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var floatActiveDefaultValByNode = new Dictionary<RadialMenuNode, float>();
            var matSwapRenamedClones = new List<Material>();
            foreach (var entry in newItems)
            {
                var msNode = entry.node;
                var msParent = entry.parentFolder ?? rootMenu;
                if (msNode == null || !msNode.HasMaterialVariants) continue;

                CaptureBaseMaterialSnapshot(avatarRoot, msNode, forceRefresh: false);
                if (msNode.baseMaterialSnapshot == null || msNode.baseMaterialSnapshot.Count == 0) continue;

                string floatParam = msNode.ActiveParameterName;
                int totalColors = 1 + msNode.materialVariants.Count;
                float defOnFloat = ComputeRadialColorDefaultOnFloat(totalColors);
                floatActiveDefaultValByNode[msNode] = defOnFloat;
                float spawnFloat = msNode.defaultActiveAtSpawn ? defOnFloat : 0f;
                RegisterParam(floatParam, "Float", spawnFloat);

                bool isFbFloat = clothingFallbackByFolder.TryGetValue(msParent, out var fbOfFolder) && fbOfFolder == msNode;
                string lastValParam = isFbFloat ? $"{floatParam}_LastVal" : null;

                bool msInheritFolder = msParent != null && outfitFolderFloatNodes.Contains(msNode);
                var msTransMode = msInheritFolder ? msParent.transitionMode : msNode.transitionMode;
                bool msUsesDissolve = msTransMode == RadialTransitionMode.Dissolve && msNode.targetObjects.Any(g => g != null);
                float msTopY = 0f, msBotY = 0f;
                RadialDissolvePresetSpec msPreset = null;
                if (msUsesDissolve)
                {
                    if (unifiedDissolveBoundsByNode.TryGetValue(msNode, out var uBounds))
                    {
                        msTopY = uBounds.topY;
                        msBotY = uBounds.botY;
                    }
                    else if (msInheritFolder && outfitFolderBoundsByFolder.TryGetValue(msParent, out var oBounds))
                    {
                        msTopY = oBounds.topY;
                        msBotY = oBounds.botY;
                    }
                    else
                    {
                        var msGroupObjs = new List<GameObject>();
                        if (msNode.targetObjects != null) msGroupObjs.AddRange(msNode.targetObjects.Where(g => g != null));
                        if (mutualExcludedObjs.TryGetValue(msNode, out var msPartnerObjs) && msPartnerObjs != null)
                            msGroupObjs.AddRange(msPartnerObjs.Where(g => g != null));
                        VrcRadialDissolveBridge.ComputeUnifiedWorldYBounds(msGroupObjs, out msTopY, out msBotY);
                    }

                    var msFamily = VrcRadialDissolveBridge.DetectShaderFamily(msNode.targetObjects);
                    var msTier = msInheritFolder ? msParent.dissolveTier : msNode.dissolveTier;
                    bool msFull = VrcRadialDissolveBridge.IsFullInstalledFor(msFamily) && msTier != RadialDissolveTier.Lite;
                    string msPresetId = msInheritFolder ? msParent.dissolvePresetId : msNode.dissolvePresetId;
                    bool msParticles = msInheritFolder ? msParent.dissolveEnableParticles : msNode.dissolveEnableParticles;
                    bool msLaser = msInheritFolder ? msParent.dissolveEnableLaser : msNode.dissolveEnableLaser;
                    msPreset = VrcRadialDissolveBridge.ResolvePreset(msPresetId, msFamily, msFull, msParticles, msLaser);
                }

                List<RadialMaterialSlotEntry> PrepareEntriesForDissolve(List<RadialMaterialSlotEntry> rawEntries)
                {
                    if (!msUsesDissolve || rawEntries == null) return rawEntries;
                    var preparedList = new List<RadialMaterialSlotEntry>(rawEntries.Count);
                    foreach (var re in rawEntries)
                    {
                        if (re == null) continue;
                        Material rawMat = ResolveValidMaterial(re.material, re.materialGuid);
                        Material finalMat = rawMat;
                        if (rawMat != null && !string.IsNullOrEmpty(re.rendererPath))
                        {
                            var tr = avatarRoot.transform.Find(re.rendererPath);
                            var r = tr != null ? tr.GetComponent<Renderer>() : null;
                            if (r != null)
                            {
                                finalMat = VrcRadialDissolveBridge.PrepareSingleLiteDissolveMaterial(
                                    avatarRoot, r, re.slotIndex, rawMat, liteMatsFolder, msTopY, msBotY, msPreset, matSwapRenamedClones);
                            }
                        }
                        preparedList.Add(new RadialMaterialSlotEntry
                        {
                            rendererPath = re.rendererPath,
                            rendererTypeName = re.rendererTypeName,
                            slotIndex = re.slotIndex,
                            material = finalMat,
                            materialGuid = GetAssetGuid(finalMat)
                        });
                    }
                    return preparedList;
                }

                var variantClips = new List<(string stateName, AnimationClip clip)>();
                string baseClipPath = $"{clipsFolder}/{floatParam}_MatSwap_0_Base.anim";
                var baseEntries = PrepareEntriesForDissolve(msNode.baseMaterialSnapshot);
                var baseMatClip = CreateOrReplaceClip(baseClipPath,
                    BuildMaterialSwapClip(avatarRoot, $"{floatParam}_MatSwap_0_Base", baseEntries));
                usedMatSwapClipPaths.Add(baseClipPath);
                variantClips.Add(("Mat_0_Base", baseMatClip));

                for (int vi = 0; vi < msNode.materialVariants.Count; vi++)
                {
                    var v = msNode.materialVariants[vi];
                    if (v == null) continue;
                    string safeVar = RadialRichTextUtility.SanitizeFileName(string.IsNullOrWhiteSpace(v.name) ? $"Var{vi + 1}" : v.name);
                    var mergedEntries = PrepareEntriesForDissolve(BuildMergedVariantEntries(avatarRoot, msNode, v));
                    string vClipPath = $"{clipsFolder}/{floatParam}_MatSwap_{vi + 1}_{safeVar}.anim";
                    var vClip = CreateOrReplaceClip(vClipPath,
                        BuildMaterialSwapClip(avatarRoot, $"{floatParam}_MatSwap_{vi + 1}_{safeVar}", mergedEntries));
                    usedMatSwapClipPaths.Add(vClipPath);
                    variantClips.Add(($"Mat_{vi + 1}_{safeVar}", vClip));
                }

                if (variantClips.Count >= 2)
                    AddMaterialSwapRadialLayer(fxCtrl, addedLayers++, floatParam, spawnFloat, variantClips, saveLastValParam: lastValParam);
            }
            if (matSwapRenamedClones.Count > 0)
                VrcRadialDissolveBridge.ScheduleSafeDeferredLiteLockPublic(matSwapRenamedClones);

            var pendingEnableWithParamLinks = new List<(string srcParam, AnimatorControllerParameterType srcType, int srcMatchIntVal, string dstParam, AnimatorControllerParameterType dstType, float dstOnVal)>();
            var pendingEnableOthersLayers = new List<(string paramName, AnimatorControllerParameterType paramType, int matchIntVal, bool defaultOn, AnimationClip enableClip)>();

            void QueueEnableWhileActiveForNode(
                RadialMenuNode srcNode,
                string srcParam,
                AnimatorControllerParameterType srcType,
                int srcMatchIntVal,
                bool srcDefaultOn,
                string safeName)
            {
                if (srcNode == null || string.IsNullOrEmpty(srcParam)) return;
                var leafNodes = new List<RadialMenuNode>();
                var rawExtraObjs = new List<GameObject>();
                CollectEnableWhileActiveTargets(rootMenu, srcNode, leafNodes, rawExtraObjs);

                foreach (var dst in leafNodes)
                {
                    if (dst == null || dst == srcNode) continue;
                    string dstParam = dst.ActiveParameterName;
                    if (!string.IsNullOrEmpty(dstParam) && !string.Equals(dstParam, srcParam, StringComparison.Ordinal))
                    {
                        AnimatorControllerParameterType dstType = AnimatorControllerParameterType.Bool;
                        float dstOnVal = 1f;
                        if (dst.slotKind == RadialSlotKind.ExistingVrcControl)
                        {
                            var pInfo = existingAvatarParams?.FirstOrDefault(p => string.Equals(p.name, dstParam, StringComparison.Ordinal));
                            string vt = pInfo != null ? pInfo.valueType : "Bool";
                            if (string.Equals(vt, "Int", StringComparison.OrdinalIgnoreCase))
                            {
                                dstType = AnimatorControllerParameterType.Int;
                                dstOnVal = Mathf.Max(1, Mathf.RoundToInt(dst.nativeControlValue));
                            }
                            else if (string.Equals(vt, "Float", StringComparison.OrdinalIgnoreCase))
                            {
                                dstType = AnimatorControllerParameterType.Float;
                                dstOnVal = dst.nativeControlValue > 0.005f ? dst.nativeControlValue : 1f;
                            }
                        }
                        else if (dst.slotKind == RadialSlotKind.BlendShapeSlider)
                        {
                            dstType = dst.radialControlMode == RadialBlendShapeControlMode.ToggleButton
                                ? AnimatorControllerParameterType.Bool
                                : AnimatorControllerParameterType.Float;
                            dstOnVal = 1f;
                        }
                        else if (!string.IsNullOrEmpty(dst.outfitGroupParamName))
                        {
                            dstType = AnimatorControllerParameterType.Int;
                            dstOnVal = Mathf.Max(1, dst.outfitGroupValue);
                        }
                        else if (dst.HasMaterialVariants)
                        {
                            dstType = AnimatorControllerParameterType.Float;
                            dstOnVal = floatActiveDefaultValByNode.TryGetValue(dst, out float fv)
                                ? fv
                                : ComputeRadialColorDefaultOnFloat(1 + dst.materialVariants.Count);
                        }

                        if (!pendingEnableWithParamLinks.Any(x =>
                            string.Equals(x.srcParam, srcParam, StringComparison.Ordinal) &&
                            x.srcMatchIntVal == srcMatchIntVal &&
                            string.Equals(x.dstParam, dstParam, StringComparison.Ordinal)))
                        {
                            pendingEnableWithParamLinks.Add((srcParam, srcType, srcMatchIntVal, dstParam, dstType, dstOnVal));
                        }
                    }
                    else if (dst.targetObjects != null)
                    {
                        foreach (var go in dst.targetObjects)
                            if (go != null && !rawExtraObjs.Contains(go)) rawExtraObjs.Add(go);
                    }
                }

                var filteredObjs = rawExtraObjs
                    .Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform) &&
                                (srcNode.targetObjects == null || !srcNode.targetObjects.Contains(g)))
                    .Distinct()
                    .ToList();
                if (filteredObjs.Count > 0)
                {
                    string clipSuffix = (srcType == AnimatorControllerParameterType.Int && srcMatchIntVal > 0)
                        ? $"{safeName}_{srcMatchIntVal}_EnableOthers"
                        : $"{safeName}_EnableOthers";
                    var enableClip = BuildEnableOthersClip(avatarRoot, clipSuffix, filteredObjs);
                    enableClip = CreateOrReplaceClip($"{clipsFolder}/{clipSuffix}.anim", enableClip);
                    pendingEnableOthersLayers.Add((srcParam, srcType, srcMatchIntVal, srcDefaultOn, enableClip));
                }
            }

            var allManagedStudioTargetObjs = new HashSet<GameObject>();
            foreach (var it in newItems)
            {
                if (it.node?.targetObjects == null) continue;
                foreach (var tg in it.node.targetObjects)
                    if (tg != null) allManagedStudioTargetObjs.Add(tg);
            }
            foreach (var cfg in outfitFolderConfigs)
            {
                if (cfg.outfits == null) continue;
                foreach (var o in cfg.outfits)
                {
                    if (o?.targetObjects == null) continue;
                    foreach (var tg in o.targetObjects)
                        if (tg != null) allManagedStudioTargetObjs.Add(tg);
                }
            }
            var bodyGuardSteadyParamsByObj = new Dictionary<GameObject, List<(string paramName, bool defaultOn)>>();

            // 0-SharedBS. Выявляем общие BlendShapes, используемые >= 2 независимыми слоями (Пулы, Вещи/Наряды, Outfits-папки, Toggle-BS).
            //    КРИТИЧНО: базовый нижний слой RadialSharedBS_Base создаём СТРОГО ДО ВСЕХ слоёв Пулов, Вещей и Нарядов,
            //    чтобы он никогда не затирал активные BlendShapes слоёв выше!
            var sharedBsCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var sharedBsDefaultOff = new Dictionary<string, (SkinnedMeshRenderer smr, string path, string bsName, float offVal)>(StringComparer.Ordinal);
            void CountSharedBsRulesForOwner(IEnumerable<RadialBlendShapeRule> rules)
            {
                if (rules == null) return;
                var seenInOwner = new HashSet<string>(StringComparer.Ordinal);
                foreach (var rule in rules)
                {
                    if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                    var smr = rule.ResolveRenderer(avatarRoot);
                    if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;
                    string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                    string key = $"{rp}::{rule.blendShapeName}";
                    if (seenInOwner.Add(key))
                    {
                        sharedBsCounts[key] = sharedBsCounts.TryGetValue(key, out int c) ? c + 1 : 1;
                        if (!sharedBsDefaultOff.ContainsKey(key))
                            sharedBsDefaultOff[key] = (smr, rp, rule.blendShapeName, rule.valueWhenOff);
                    }
                }
            }

            foreach (var pc in poolConfigs)
            {
                if (pc.pool == null) continue;
                CountSharedBsRulesForOwner(pc.pool.Where(e => e.node?.blendShapeRules != null).SelectMany(e => e.node.blendShapeRules));
            }
            foreach (var entry in newItems)
            {
                if (entry.node == null || pooledNodes.Contains(entry.node) || entry.node.blendShapeRules == null) continue;
                CountSharedBsRulesForOwner(entry.node.blendShapeRules);
            }
            foreach (var ocfg in outfitFolderConfigs)
            {
                if (ocfg.outfits == null) continue;
                CountSharedBsRulesForOwner(ocfg.outfits.Where(o => o?.blendShapeRules != null).SelectMany(o => o.blendShapeRules));
            }
            foreach (var entry in newSliders)
            {
                var node = entry.node;
                if (node == null || node.radialControlMode != RadialBlendShapeControlMode.ToggleButton) continue;
                var smr = node.radialBlendShapeRenderer;
                if (smr == null || smr.sharedMesh == null || string.IsNullOrEmpty(node.radialBlendShapeName)) continue;
                if (smr.sharedMesh.GetBlendShapeIndex(node.radialBlendShapeName) < 0) continue;
                string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                string key = $"{rp}::{node.radialBlendShapeName}";
                sharedBsCounts[key] = sharedBsCounts.TryGetValue(key, out int c) ? c + 1 : 1;
                if (!sharedBsDefaultOff.ContainsKey(key))
                    sharedBsDefaultOff[key] = (smr, rp, node.radialBlendShapeName, node.radialMinValue);
            }

            var sharedBsKeys = new HashSet<string>(sharedBsCounts.Where(kv => kv.Value >= 2).Select(kv => kv.Key), StringComparer.Ordinal);
            if (sharedBsKeys.Count > 0)
            {
                var baseBsClip = new AnimationClip { name = "VrcRadialStudio_SharedBS_BaseOFF", frameRate = 60f };
                foreach (var k in sharedBsKeys)
                {
                    var info = sharedBsDefaultOff[k];
                    AnimationUtility.SetEditorCurve(
                        baseBsClip,
                        EditorCurveBinding.FloatCurve(info.path, typeof(SkinnedMeshRenderer), $"blendShape.{info.bsName}"),
                        ConstantCurve(info.offVal));
                }
                baseBsClip = CreateOrReplaceClip($"{clipsFolder}/VrcRadialStudio_SharedBS_BaseOFF.anim", baseBsClip);
                var baseSm = new AnimatorStateMachine { name = "RadialSharedBS_Base" };
                AddLayerToController(fxCtrl, addedLayers++, baseSm.name, baseSm);
                var stBase = baseSm.AddState("Base_OFF", new Vector3(240, 80, 0));
                stBase.motion = baseBsClip;
                stBase.writeDefaultValues = false;
                baseSm.defaultState = stBase;
            }

            foreach (var pc in poolConfigs)
            {
                var pool = pc.pool;
                string poolParam = pc.poolParam;
                int defaultPoolIdx = pc.defaultPoolIdx;
                int fallbackPoolVal = pc.fallbackPoolVal;

                var poolFallbackSiblings = fallbackPoolVal > 0
                    ? CollectNonIgnoredFallbackSiblings(pool[fallbackPoolVal - 1].parentFolder, pool[fallbackPoolVal - 1].node, poolParam, newItems, rootMenu)
                    : null;

                RegisterParam(poolParam, "Int", defaultPoolIdx);

                var allPoolObjs = pool
                    .Where(e => e.node.targetObjects != null)
                    .SelectMany(e => e.node.targetObjects)
                    .Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform))
                    .Distinct()
                    .ToList();

                var allPoolBs = pool
                    .Where(e => e.node.blendShapeRules != null)
                    .SelectMany(e => e.node.blendShapeRules)
                    .Where(r => r != null && !string.IsNullOrEmpty(r.blendShapeName))
                    .ToList();

                var poolLeadNode = pool[0].node;
                var poolFamily = VrcRadialDissolveBridge.DetectShaderFamily(allPoolObjs);
                bool poolFull = VrcRadialDissolveBridge.IsFullInstalledFor(poolFamily) && poolLeadNode.dissolveTier != RadialDissolveTier.Lite;
                var poolPreset = VrcRadialDissolveBridge.ResolvePreset(poolLeadNode.dissolvePresetId, poolFamily, poolFull, poolLeadNode.dissolveEnableParticles, poolLeadNode.dissolveEnableLaser);

                var poolSteadyByVal = new Dictionary<int, string>();
                var poolSeamOffsetByVal = new Dictionary<int, float>();
                var poolGroupEntries = new List<(int val, string name, List<GameObject> targetObjects, List<RadialBlendShapeRule> bsRules)>();
                for (int i = 0; i < pool.Count; i++)
                {
                    var n = pool[i].node;
                    int val = i + 1;
                    string sName = RadialRichTextUtility.SanitizeFileName(n.title);
                    poolGroupEntries.Add((val, sName, n.targetObjects, n.blendShapeRules));
                    poolSeamOffsetByVal[val] = n.dissolveSeamOffset;
                    var poolMaHidden = CollectAndMergeBodyGuardObjects(avatarRoot, n, allManagedStudioTargetObjs);
                    if (poolMaHidden.Count > 0)
                    {
                        string spName = $"_FuwakieSteady_{RadialRichTextUtility.SanitizeFileName(poolParam)}_{val}";
                        poolSteadyByVal[val] = spName;
                        RegisterBodyGuardTargets(bodyGuardSteadyParamsByObj, poolMaHidden, spName, defaultPoolIdx == val);
                    }
                    QueueEnableWhileActiveForNode(n, poolParam, AnimatorControllerParameterType.Int, val, defaultPoolIdx == val, $"Pool_{pc.counter}_{sName}");
                    builtMenuControls[n] = (n.title, 102, poolParam, null, val, n.customIcon, null);
                    summary.itemsBuilt++;
                }

                float poolTopY = float.NaN, poolBotY = float.NaN;
                if (unifiedDissolveBoundsByNode.TryGetValue(poolLeadNode, out var poolUnifiedBounds))
                {
                    poolTopY = poolUnifiedBounds.topY;
                    poolBotY = poolUnifiedBounds.botY;
                }

                poolTurnOffByParam.TryGetValue(poolParam, out var poolTurnOffs);
                BuildDissolveRadioIntGroupLayers(
                    fxCtrl, ref addedLayers, avatarRoot, avFolder, clipsFolder, liteMatsFolder, $"Pool_{pc.counter}",
                    poolParam, defaultPoolIdx, poolGroupEntries, allPoolObjs, allPoolBs,
                    poolFamily, poolPreset,
                    fallbackVal: fallbackPoolVal,
                    seamOffset: poolLeadNode.dissolveSeamOffset,
                    fallbackSiblings: poolFallbackSiblings,
                    poolTurnOffParams: poolTurnOffs,
                    overrideTopY: poolTopY,
                    overrideBotY: poolBotY,
                    allowFullTier: poolFull,
                    steadyParamsByVal: poolSteadyByVal,
                    sharedBsKeys: sharedBsKeys,
                    seamOffsetByVal: poolSeamOffsetByVal,
                    activeLiteVfxParams: activeLiteVfxParams,
                    activeFullVfxParams: activeFullVfxParams);

                for (int i = 0; i < pool.Count; i++)
                {
                    var n = pool[i].node;
                    if (n != null && n.enablePhysBoneTrigger && !string.IsNullOrEmpty(n.physBoneParameter))
                    {
                        string stretchParam = n.physBoneParameter.EndsWith("_Stretch", StringComparison.OrdinalIgnoreCase)
                            ? n.physBoneParameter
                            : n.physBoneParameter + "_Stretch";
                        AddPhysBoneIntTriggerLayer(fxCtrl, poolParam, i + 1, stretchParam, emptyClip);
                        addedLayers++;
                    }
                }

                var activeSpawnObjs = defaultPoolIdx > 0 && pool[defaultPoolIdx - 1].node.targetObjects != null
                    ? new HashSet<GameObject>(pool[defaultPoolIdx - 1].node.targetObjects.Where(g => g != null))
                    : new HashSet<GameObject>();
                foreach (var go in allPoolObjs)
                {
                    ApplySafeSpawnVisibilityInScene(go, activeSpawnObjs.Contains(go));
                }
            }

            List<RadialBlendShapeRule> FilterNonSharedBsRules(List<RadialBlendShapeRule> rules)
            {
                if (rules == null || rules.Count == 0 || sharedBsKeys.Count == 0) return rules;
                var filtered = new List<RadialBlendShapeRule>(rules.Count);
                foreach (var r in rules)
                {
                    if (r == null || string.IsNullOrEmpty(r.blendShapeName)) continue;
                    var smr = r.ResolveRenderer(avatarRoot);
                    if (smr != null)
                    {
                        string rp = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                        if (sharedBsKeys.Contains($"{rp}::{r.blendShapeName}")) continue;
                    }
                    filtered.Add(r);
                }
                return filtered;
            }

            List<(string paramName, AnimatorControllerParameterType paramType)> CollectFullFallbackSiblings(
                RadialMenuNode folder,
                RadialMenuNode fbNode,
                string fbParam)
            {
                var list = CollectNonIgnoredFallbackSiblings(folder, fbNode, fbParam, newItems, rootMenu);
                if (folder != null && folder.folderMode == RadialFolderMode.Outfits &&
                    outfitParamByFolder.TryGetValue(folder, out string op) &&
                    !string.IsNullOrEmpty(op) && op != fbParam)
                {
                    var cfg = outfitFolderConfigs.FirstOrDefault(x => x.folder == folder);
                    var ignoredNodes = new HashSet<RadialMenuNode>();
                    var ignoredParams = new HashSet<string>(StringComparer.Ordinal);
                    var ignoredObjects = new HashSet<GameObject>();
                    CollectIgnoredFallbackTargets(rootMenu, fbNode, ignoredNodes, ignoredParams, ignoredObjects);
                    bool anyNonIgnoredOutfit = cfg.outfits != null && cfg.outfits.Any(o =>
                        o != null && o != fbNode &&
                        !ignoredNodes.Contains(o) &&
                        (o.targetObjects == null || !o.targetObjects.Any(g => g != null && ignoredObjects.Contains(g))));
                    if (anyNonIgnoredOutfit && !list.Any(s => string.Equals(s.paramName, op, StringComparison.Ordinal)))
                        list.Add((op, AnimatorControllerParameterType.Int));
                }
                return list;
            }

            var pendingHideOthersLayers = new List<(string paramName, bool defaultOn, AnimationClip hideClip, bool isFloatParam)>();

            // 1A. Новые вещи и единые Float-кругляшки (Bool Toggle или Float Radial 0..1 + VRCAvatarParameterDriver + HideOthers)
            foreach (var entry in newItems)
            {
                var node = entry.node;
                if (pooledNodes.Contains(node)) continue;
                var parentFolder = entry.parentFolder;
                string pName = node.ActiveParameterName;
                string safeName = RadialRichTextUtility.SanitizeFileName(pName);
                bool isFloatNode = node.HasMaterialVariants && floatActiveDefaultValByNode.ContainsKey(node);
                float activeFloatVal = isFloatNode ? floatActiveDefaultValByNode[node] : 0f;
                if (!isFloatNode)
                    RegisterParam(pName, "Bool", node.defaultActiveAtSpawn ? 1f : 0f);

                mutualResetParams.TryGetValue(node, out var resetPartners);
                typedTurnOffByNode.TryGetValue(node, out var itemTurnOffs);
                var offBsRules = FilterNonSharedBsRules(node.blendShapeRules);
                bool isFallbackItem = parentFolder != null
                    && clothingFallbackByFolder.TryGetValue(parentFolder, out var folderFallbackNode)
                    && folderFallbackNode == node;
                var itemFallbackSiblings = isFallbackItem
                    ? CollectFullFallbackSiblings(parentFolder, node, pName)
                    : null;

                bool inheritFolderTransition = parentFolder != null && outfitFolderFloatNodes.Contains(node);
                var effTransitionMode = inheritFolderTransition ? parentFolder.transitionMode : node.transitionMode;
                var effTier = inheritFolderTransition ? parentFolder.dissolveTier : node.dissolveTier;
                string effPresetId = inheritFolderTransition ? parentFolder.dissolvePresetId : node.dissolvePresetId;
                bool effParticles = inheritFolderTransition ? parentFolder.dissolveEnableParticles : node.dissolveEnableParticles;
                bool effLaser = inheritFolderTransition ? parentFolder.dissolveEnableLaser : node.dissolveEnableLaser;

                node.SyncTargetObjectStatesLength();
                var invertedObjs = new HashSet<GameObject>();
                if (node.targetObjects != null)
                {
                    for (int oi = 0; oi < node.targetObjects.Count; oi++)
                    {
                        var ogo = node.targetObjects[oi];
                        if (ogo != null && !node.GetEffectiveTargetStateWhenOn(oi))
                            invertedObjs.Add(ogo);
                    }
                }

                // Переносим скрытие базового тела из встроенных ModularAvatarObjectToggle в управляемый BodyGuard-слой,
                // чтобы тело НЕ исчезало во время 2-секундной анимации растворения (DissolveON/OFF), а скрывалось только когда костюм полностью надет!
                var extractedMaHiddenObjs = CollectAndMergeBodyGuardObjects(avatarRoot, node, allManagedStudioTargetObjs);
                string steadyStateParam = null;
                if (extractedMaHiddenObjs.Count > 0)
                {
                    steadyStateParam = $"_FuwakieSteady_{RadialRichTextUtility.SanitizeFileName(pName)}";
                    RegisterBodyGuardTargets(bodyGuardSteadyParamsByObj, extractedMaHiddenObjs, steadyStateParam, node.defaultActiveAtSpawn);
                }

                if (effTransitionMode == RadialTransitionMode.Dissolve && node.targetObjects.Any(g => g != null))
                {
                    var itemFamily = VrcRadialDissolveBridge.DetectShaderFamily(node.targetObjects);
                    bool itemFull = VrcRadialDissolveBridge.IsFullInstalledFor(itemFamily) && effTier != RadialDissolveTier.Lite;
                    if (!inheritFolderTransition && node.dissolveTier == RadialDissolveTier.Auto)
                        node.dissolveTier = itemFull ? RadialDissolveTier.Full : RadialDissolveTier.Lite;
                    var itemPreset = VrcRadialDissolveBridge.ResolvePreset(effPresetId, itemFamily, itemFull, effParticles, effLaser);
                    string fullMatsBase = itemFamily == RadialShaderFamily.LilToon
                        ? $"{avFolder}/FuwakieLiltoon"
                        : $"{avFolder}/FuwakiePoiyomi";

                    if (!isFloatNode && itemFull && invertedObjs.Count == 0 && VrcRadialDissolveBridge.TryBuildFullFuwakieItemDissolve(
                            avatarRoot, fxCtrl, clipsFolder, fullMatsBase, pName, node.defaultActiveAtSpawn,
                            itemFamily, itemPreset, node.targetObjects, resetPartners))
                    {
                        VrcRadialDissolveBridge.RemoveRadialVfxObject(avatarRoot, pName);
                        if (itemPreset != null && (itemPreset.enableParticles || itemPreset.enableLaser))
                            activeFullVfxParams.Add(pName);
                        addedLayers = fxCtrl.layers.Length;
                        if (!string.IsNullOrEmpty(steadyStateParam) && fxCtrl.layers.Length > 0)
                            AttachSteadyDriverToLayerStates(fxCtrl, fxCtrl.layers.Length - 1, steadyStateParam, node.defaultActiveAtSpawn);

                        if (node.blendShapeRules != null && node.blendShapeRules.Count > 0)
                        {
                            var bsOn = CreateOrReplaceClip($"{clipsFolder}/{safeName}_BS_ON.anim",
                                BuildToggleClip(avatarRoot, $"{safeName}_BS_ON", null, node.blendShapeRules, turnOn: true));
                            var bsOff = CreateOrReplaceClip($"{clipsFolder}/{safeName}_BS_OFF.anim",
                                BuildToggleClip(avatarRoot, $"{safeName}_BS_OFF", null, offBsRules, turnOn: false));
                            AddToggleLayer(fxCtrl, addedLayers++, pName, node.defaultActiveAtSpawn, bsOn, bsOff, typedTurnOffParams: itemTurnOffs);
                        }
                        else if (itemTurnOffs != null && itemTurnOffs.Count > 0)
                        {
                            AddToggleLayer(fxCtrl, addedLayers++, pName, node.defaultActiveAtSpawn, emptyClip, emptyClip, typedTurnOffParams: itemTurnOffs);
                        }
                    }
                    else
                    {
                        VrcRadialDissolveBridge.RemoveExternalFullRadialVfx(avatarRoot, pName);
                        float sharedTopY, sharedBotY;
                        if (unifiedDissolveBoundsByNode.TryGetValue(node, out var itemUnifiedBounds))
                        {
                            sharedTopY = itemUnifiedBounds.topY;
                            sharedBotY = itemUnifiedBounds.botY;
                        }
                        else if (inheritFolderTransition && outfitFolderBoundsByFolder.TryGetValue(parentFolder, out var folderBounds))
                        {
                            sharedTopY = folderBounds.topY;
                            sharedBotY = folderBounds.botY;
                        }
                        else
                        {
                            var unifiedGroupObjs = new List<GameObject>();
                            if (node.targetObjects != null) unifiedGroupObjs.AddRange(node.targetObjects.Where(g => g != null));
                            if (mutualExcludedObjs.TryGetValue(node, out var partnerObjs) && partnerObjs != null)
                                unifiedGroupObjs.AddRange(partnerObjs.Where(g => g != null));
                            VrcRadialDissolveBridge.ComputeUnifiedWorldYBounds(unifiedGroupObjs, out sharedTopY, out sharedBotY);
                        }
                        float effSeamOffset = inheritFolderTransition && parentFolder != null ? parentFolder.dissolveSeamOffset : node.dissolveSeamOffset;
                        bool useSeamOverlap = inheritFolderTransition || (mutualExcludedObjs.TryGetValue(node, out var seamPartners) && seamPartners != null && seamPartners.Count > 0) || !Mathf.Approximately(effSeamOffset, 0.021f);

                        VrcRadialDissolveBridge.PrepareLiteDissolveMaterials(avatarRoot, node.targetObjects, liteMatsFolder, sharedTopY, sharedBotY, itemPreset);
                        var initOnClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_InitON.anim",
                            VrcRadialDissolveBridge.BuildLiteStaticStateClip(avatarRoot, $"{safeName}_InitON", node.targetObjects, node.blendShapeRules, visible: true, preserveMaterialSwapSlots: isFloatNode, invertedObjects: invertedObjs));
                        var initOffClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_InitOFF.anim",
                            VrcRadialDissolveBridge.BuildLiteStaticStateClip(avatarRoot, $"{safeName}_InitOFF", node.targetObjects, offBsRules, visible: false, preserveMaterialSwapSlots: isFloatNode, invertedObjects: invertedObjs));
                        var dissOnClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_DissolveON.anim",
                            VrcRadialDissolveBridge.BuildLiteDissolveClip(avatarRoot, $"{safeName}_DissolveON", node.targetObjects, node.blendShapeRules, turnOn: true, sharedTopY, sharedBotY, itemPreset.duration, itemPreset.borderWidth, enableSeamOverlap: useSeamOverlap, seamOffset: effSeamOffset, preserveMaterialSwapSlots: isFloatNode, invertedObjects: invertedObjs));
                        var dissOffClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_DissolveOFF.anim",
                            VrcRadialDissolveBridge.BuildLiteDissolveClip(avatarRoot, $"{safeName}_DissolveOFF", node.targetObjects, offBsRules, turnOn: false, sharedTopY, sharedBotY, itemPreset.duration, itemPreset.borderWidth, enableSeamOverlap: false, preserveMaterialSwapSlots: isFloatNode, invertedObjects: invertedObjs));

                        if (itemFull)
                        {
                            VrcRadialDissolveBridge.AttachFullFuwakieVfxIfInstalled(avatarRoot, pName, itemFamily, node.targetObjects, sharedTopY, sharedBotY, itemPreset, new[] { dissOnClip, dissOffClip }, new[] { initOnClip, initOffClip });
                            if (itemPreset != null && (itemPreset.enableParticles || itemPreset.enableLaser))
                                activeLiteVfxParams.Add(pName);
                        }
                        else
                            VrcRadialDissolveBridge.RemoveRadialVfxObject(avatarRoot, pName);

                        AddDissolveToggleLayer(
                            fxCtrl, addedLayers++, pName, node.defaultActiveAtSpawn,
                            initOnClip, initOffClip, dissOnClip, dissOffClip,
                            resetPartners, isFallbackItem, itemFallbackSiblings,
                            isFloatParam: isFloatNode,
                            defaultFloatVal: activeFloatVal,
                            typedTurnOffParams: itemTurnOffs,
                            steadyStateBoolParam: steadyStateParam);
                    }
                }
                else
                {
                    VrcRadialDissolveBridge.RemoveRadialVfxObject(avatarRoot, pName);
                    VrcRadialDissolveBridge.RemoveExternalFullRadialVfx(avatarRoot, pName);
                    AnimationClip onClip = effTransitionMode == RadialTransitionMode.CustomClips ? node.customOnClip : null;
                    AnimationClip offClip = effTransitionMode == RadialTransitionMode.CustomClips ? node.customOffClip : null;
                    if (onClip == null || offClip == null)
                    {
                        onClip = BuildToggleClip(avatarRoot, $"{safeName}_ON", node.targetObjects, node.blendShapeRules, turnOn: true, invertedObjects: invertedObjs);
                        offClip = BuildToggleClip(avatarRoot, $"{safeName}_OFF", node.targetObjects, offBsRules, turnOn: false, invertedObjects: invertedObjs);
                        onClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_ON.anim", onClip);
                        offClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_OFF.anim", offClip);
                    }
                    AddToggleLayer(
                        fxCtrl, addedLayers++, pName, node.defaultActiveAtSpawn,
                        onClip, offClip, resetPartners, isFallbackItem, itemFallbackSiblings,
                        typedTurnOffParams: itemTurnOffs,
                        isFloatParam: isFloatNode,
                        defaultFloatVal: activeFloatVal,
                        steadyStateBoolParam: steadyStateParam);
                }

                // Односторонний неразрушающий Override-слой «Скрывать пока надето» (исключая взаимоисключающих партнёров!)
                // Откладываем его в конец контроллера (высший приоритет), чтобы он гарантированно перекрывал ВСЕ слои вещей/нарядов!
                var hideObjs = resolvedHideMap.TryGetValue(node, out var rawHide) ? new List<GameObject>(rawHide) : new List<GameObject>();
                if (mutualExcludedObjs.TryGetValue(node, out var excl))
                    hideObjs.RemoveAll(g => g == null || excl.Contains(g));

                if (hideObjs.Count > 0)
                {
                    var hideClip = BuildHideOthersClip(avatarRoot, $"{safeName}_HideOthers", hideObjs);
                    hideClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_HideOthers.anim", hideClip);
                    pendingHideOthersLayers.Add((pName, node.defaultActiveAtSpawn, hideClip, isFloatNode));
                }

                QueueEnableWhileActiveForNode(
                    node,
                    pName,
                    isFloatNode ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool,
                    0,
                    node.defaultActiveAtSpawn,
                    safeName);

                // Опциональный PhysBone-триггер (Bool Toggle или пошаговый цикл по секторам расцветок -> 0)
                if (node.enablePhysBoneTrigger && !string.IsNullOrEmpty(node.physBoneParameter))
                {
                    string stretchParam = node.physBoneParameter.EndsWith("_Stretch", StringComparison.OrdinalIgnoreCase)
                        ? node.physBoneParameter
                        : node.physBoneParameter + "_Stretch";
                    if (isFloatNode)
                    {
                        AddPhysBoneRadialCycleLayer(
                            fxCtrl,
                            pName,
                            stretchParam,
                            1 + node.materialVariants.Count,
                            isFallbackItem,
                            isFallbackItem ? $"{pName}_LastVal" : null,
                            emptyClip);
                    }
                    else
                    {
                        AddPhysBoneTriggerLayer(fxCtrl, pName, stretchParam, emptyClip);
                    }
                    addedLayers++;
                }

                if (isFloatNode)
                    builtMenuControls[node] = (node.title, 203, string.Empty, pName, 1f, node.customIcon, null);
                else
                    builtMenuControls[node] = (node.title, 102, pName, null, 1f, node.customIcon, null);

                foreach (var go in node.targetObjects.Where(g => g != null))
                {
                    bool activeAtSpawn = invertedObjs.Contains(go) ? !node.defaultActiveAtSpawn : node.defaultActiveAtSpawn;
                    ApplySafeSpawnVisibilityInScene(go, activeAtSpawn);
                }

                summary.itemsBuilt++;
            }

            // 1A-Fallback. Драйвер «По умолчанию (если всё снято)» для папок «Меню одежды» (Bool/Int/Float)
            var usedClothingFallbackNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in clothingFallbackByFolder)
            {
                var folder = kv.Key;
                var fbNode = kv.Value;
                if (folder == null || fbNode == null) continue;

                string fbParam = fbNode.ActiveParameterName;
                bool fbIsInt = !string.IsNullOrEmpty(fbNode.outfitGroupParamName);
                bool fbIsFloat = !fbIsInt && fbNode.HasMaterialVariants && floatActiveDefaultValByNode.ContainsKey(fbNode);
                var fbParamType = fbIsInt
                    ? AnimatorControllerParameterType.Int
                    : (fbIsFloat ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool);
                int fbTargetIntVal = fbIsInt ? Mathf.Max(1, fbNode.outfitGroupValue) : 1;
                float fbTargetFloatVal = fbIsFloat ? floatActiveDefaultValByNode[fbNode] : 0f;
                string fbCopyParam = fbIsFloat ? $"{fbParam}_LastVal" : null;

                var siblingConds = CollectFullFallbackSiblings(folder, fbNode, fbParam);

                string fbKey = BuildUniqueFolderKey(folder, parentMap, usedClothingFallbackNames);
                usedClothingFallbackNames.Add($"RadialOutfit_{fbKey}");
                AddClothingFallbackDriverLayer(
                    fxCtrl, addedLayers++, fbKey, fbParam, fbParamType,
                    fbTargetIntVal, fbTargetFloatVal, fbCopyParam, siblingConds, emptyClip);
                PatchClothingFallbackOffTransitions(fxCtrl, fbParam, fbParamType, fbTargetIntVal, siblingConds);
            }

            // 1B. Папки «Меню нарядов» (1 общий Int-параметр — выбор нового наряда автоматически снимает предыдущий!)
            foreach (var cfg in outfitFolderConfigs)
            {
                var folder = cfg.folder;
                var outfits = cfg.outfits;
                string safeFolder = cfg.safeFolder;
                string outfitParam = cfg.outfitParam;
                int defaultOutfitIdx = cfg.defaultOutfitIdx;
                int fallbackOutfitVal = cfg.fallbackOutfitVal;

                var outfitTurnOffParams = new List<(string paramName, AnimatorControllerParameterType paramType)>();
                foreach (var o in outfits)
                {
                    if (o == null || !typedTurnOffByNode.TryGetValue(o, out var oList)) continue;
                    foreach (var tp in oList)
                    {
                        if (!outfitTurnOffParams.Any(x => string.Equals(x.paramName, tp.paramName, StringComparison.Ordinal)))
                            outfitTurnOffParams.Add(tp);
                    }
                }
                var outfitFloatSiblings = fallbackOutfitVal > 0
                    ? CollectNonIgnoredFallbackSiblings(folder, outfits[fallbackOutfitVal - 1], outfitParam, newItems, rootMenu)
                    : null;

                RegisterParam(outfitParam, "Int", defaultOutfitIdx);

                var allFolderObjects = outfits
                    .Where(o => o.targetObjects != null)
                    .SelectMany(o => o.targetObjects)
                    .Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform))
                    .Distinct()
                    .ToList();

                var allFolderBs = outfits
                    .Where(o => o.blendShapeRules != null)
                    .SelectMany(o => o.blendShapeRules)
                    .Where(r => r != null && !string.IsNullOrEmpty(r.blendShapeName))
                    .ToList();

                bool folderUseDissolve = folder.transitionMode == RadialTransitionMode.Dissolve && allFolderObjects.Count > 0;

                var folderFamily = VrcRadialDissolveBridge.DetectShaderFamily(allFolderObjects);
                bool folderFull = VrcRadialDissolveBridge.IsFullInstalledFor(folderFamily) && folder.dissolveTier != RadialDissolveTier.Lite;
                if (folderUseDissolve && folder.dissolveTier == RadialDissolveTier.Auto)
                    folder.dissolveTier = folderFull ? RadialDissolveTier.Full : RadialDissolveTier.Lite;
                var folderPreset = folderUseDissolve
                    ? VrcRadialDissolveBridge.ResolvePreset(folder.dissolvePresetId, folderFamily, folderFull, folder.dissolveEnableParticles, folder.dissolveEnableLaser)
                    : null;

                EnsureFolderHasMenuAsset(folder, menusFolder, avatarParamsAsset: avatarParamsAsset);
                var outfitSteadyByVal = new Dictionary<int, string>();
                for (int oi = 0; oi < outfits.Count; oi++)
                {
                    var o = outfits[oi];
                    int val = oi + 1;
                    var oHidden = CollectAndMergeBodyGuardObjects(avatarRoot, o, allManagedStudioTargetObjs);
                    if (oHidden.Count > 0)
                    {
                        string spName = $"_FuwakieSteady_{RadialRichTextUtility.SanitizeFileName(outfitParam)}_{val}";
                        outfitSteadyByVal[val] = spName;
                        RegisterBodyGuardTargets(bodyGuardSteadyParamsByObj, oHidden, spName, defaultOutfitIdx == val);
                    }
                }

                if (folderUseDissolve)
                {
                    var folderGroupEntries = new List<(int val, string name, List<GameObject> targetObjects, List<RadialBlendShapeRule> bsRules)>();
                    for (int i = 0; i < outfits.Count; i++)
                    {
                        var o = outfits[i];
                        int val = i + 1;
                        string safeOutfit = RadialRichTextUtility.SanitizeFileName(o.title);
                        folderGroupEntries.Add((val, safeOutfit, o.targetObjects, o.blendShapeRules));
                        builtMenuControls[o] = (o.title, 102, outfitParam, null, val, o.customIcon, null);
                        summary.itemsBuilt++;
                    }
                    bool hasUnifiedBounds = (outfits.Count > 0 && unifiedDissolveBoundsByNode.TryGetValue(outfits[0], out var folderUnifiedBounds))
                        || outfitFolderBoundsByFolder.TryGetValue(folder, out folderUnifiedBounds);
                    BuildDissolveRadioIntGroupLayers(
                        fxCtrl, ref addedLayers, avatarRoot, avFolder, clipsFolder, liteMatsFolder, $"Outfit_{safeFolder}",
                        outfitParam, defaultOutfitIdx, folderGroupEntries, allFolderObjects, allFolderBs,
                        folderFamily, folderPreset,
                        fallbackVal: fallbackOutfitVal,
                        fallbackSiblings: outfitFloatSiblings,
                        seamOffset: folder.dissolveSeamOffset,
                        poolTurnOffParams: outfitTurnOffParams,
                        overrideTopY: hasUnifiedBounds ? folderUnifiedBounds.topY : float.NaN,
                        overrideBotY: hasUnifiedBounds ? folderUnifiedBounds.botY : float.NaN,
                        allowFullTier: folderFull,
                        steadyParamsByVal: outfitSteadyByVal,
                        sharedBsKeys: sharedBsKeys,
                        activeLiteVfxParams: activeLiteVfxParams,
                        activeFullVfxParams: activeFullVfxParams);
                }
                else
                {
                    VrcRadialDissolveBridge.RemoveRadialVfxObject(avatarRoot, outfitParam);
                    VrcRadialDissolveBridge.RemoveExternalFullRadialVfx(avatarRoot, outfitParam);
                    var fbNode = fallbackOutfitVal > 0 ? outfits[fallbackOutfitVal - 1] : null;
                    bool outfitUnconditionalZeroFb = fallbackOutfitVal > 0 && (outfitFloatSiblings == null || outfitFloatSiblings.Count == 0);
                    var noneClip = CreateOrReplaceClip($"{clipsFolder}/Outfit_{safeFolder}_None.anim",
                        BuildOutfitStateClip(avatarRoot, $"Outfit_{safeFolder}_None", fbNode?.targetObjects, allFolderObjects, outfitUnconditionalZeroFb ? fbNode?.blendShapeRules : null, allFolderBs, null, sharedBsKeys));
                    var outfitClips = new List<(int val, string stateName, AnimationClip clip)>();
                    for (int i = 0; i < outfits.Count; i++)
                    {
                        var o = outfits[i];
                        int val = i + 1;
                        string safeOutfit = RadialRichTextUtility.SanitizeFileName(o.title);
                        AnimationClip clip = o.transitionMode == RadialTransitionMode.CustomClips ? o.customOnClip : null;
                        if (clip == null)
                        {
                            clip = CreateOrReplaceClip($"{clipsFolder}/Outfit_{safeFolder}_{val}_{safeOutfit}.anim",
                                BuildOutfitStateClip(avatarRoot, $"Outfit_{safeFolder}_{val}_{safeOutfit}", o.targetObjects, allFolderObjects, o.blendShapeRules, allFolderBs, null, sharedBsKeys));
                        }
                        outfitClips.Add((val, $"Outfit_{val}_{safeOutfit}", clip));
                        builtMenuControls[o] = (o.title, 102, outfitParam, null, val, o.customIcon, null);
                        summary.itemsBuilt++;
                    }
                    AddOutfitRadioIntLayer(fxCtrl, addedLayers++, outfitParam, defaultOutfitIdx, noneClip, outfitClips, outfitTurnOffParams: outfitTurnOffParams, steadyParamsByVal: outfitSteadyByVal, fallbackVal: fallbackOutfitVal);
                }

                for (int i = 0; i < outfits.Count; i++)
                {
                    var o = outfits[i];
                    if (o != null && o.enablePhysBoneTrigger && !string.IsNullOrEmpty(o.physBoneParameter))
                    {
                        string stretchParam = o.physBoneParameter.EndsWith("_Stretch", StringComparison.OrdinalIgnoreCase)
                            ? o.physBoneParameter
                            : o.physBoneParameter + "_Stretch";
                        AddPhysBoneIntTriggerLayer(fxCtrl, outfitParam, i + 1, stretchParam, emptyClip);
                        addedLayers++;
                    }
                }

                if (fallbackOutfitVal > 0)
                {
                    if (outfitFloatSiblings != null && outfitFloatSiblings.Count > 0)
                    {
                        AddClothingFallbackDriverLayer(
                            fxCtrl, addedLayers++, $"Outfit_{safeFolder}", outfitParam, AnimatorControllerParameterType.Int,
                            fallbackOutfitVal, 0f, null, outfitFloatSiblings, emptyClip);
                        PatchClothingFallbackOffTransitions(fxCtrl, outfitParam, AnimatorControllerParameterType.Int, fallbackOutfitVal, outfitFloatSiblings);
                    }
                    else
                    {
                        AddIntFallbackDriverLayer(fxCtrl, addedLayers++, outfitParam, fallbackOutfitVal, emptyClip);
                    }
                }

                foreach (var o in outfits)
                {
                    if (o == null) continue;
                    QueueEnableWhileActiveForNode(
                        o,
                        outfitParam,
                        AnimatorControllerParameterType.Int,
                        o.outfitGroupValue,
                        defaultOutfitIdx == o.outfitGroupValue,
                        $"Outfit_{safeFolder}_{RadialRichTextUtility.SanitizeFileName(o.title)}");
                }

                // Применяем состояние спавна в сцене
                var activeAtSpawnObjs = defaultOutfitIdx > 0 && outfits[defaultOutfitIdx - 1].targetObjects != null
                    ? new HashSet<GameObject>(outfits[defaultOutfitIdx - 1].targetObjects.Where(g => g != null))
                    : new HashSet<GameObject>();
                foreach (var go in allFolderObjects)
                {
                    ApplySafeSpawnVisibilityInScene(go, activeAtSpawnObjs.Contains(go));
                }
            }

            // 2. Новые BlendShape-слайдеры и кнопки (VRChat RadialPuppet 0–100% или Toggle ВКЛ/ВЫКЛ)
            foreach (var entry in newSliders)
            {
                var node = entry.node;
                var parentFolder = entry.parentFolder;
                if (node.radialBlendShapeRenderer == null || string.IsNullOrEmpty(node.radialBlendShapeName)) continue;

                string safeName = RadialRichTextUtility.SanitizeFileName(node.title);
                string pName = node.ActiveParameterName;
                var turnOffTargets = CollectTurnOffTargetParams(rootMenu, node, pName, existingAvatarParams);
                EnsureFolderHasMenuAsset(parentFolder, menusFolder, avatarParamsAsset: avatarParamsAsset);

                if (node.radialControlMode == RadialBlendShapeControlMode.ToggleButton)
                {
                    RegisterParam(pName, "Bool", node.defaultActiveAtSpawn ? 1f : 0f);
                    var bsRule = new RadialBlendShapeRule
                    {
                        targetRenderer = node.radialBlendShapeRenderer,
                        targetRendererPath = AnimationUtility.CalculateTransformPath(node.radialBlendShapeRenderer.transform, avatarRoot.transform),
                        blendShapeName = node.radialBlendShapeName,
                        valueWhenOn = node.radialMaxValue,
                        valueWhenOff = node.radialMinValue
                    };
                    var singleRuleList = new List<RadialBlendShapeRule> { bsRule };
                    var onClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_BS_ON.anim",
                        BuildToggleClip(avatarRoot, $"{safeName}_BS_ON", null, singleRuleList, turnOn: true));

                    string sharedKey = $"{bsRule.targetRendererPath}::{bsRule.blendShapeName}";
                    AnimationClip offClip = sharedBsKeys.Contains(sharedKey)
                        ? emptyClip
                        : CreateOrReplaceClip($"{clipsFolder}/{safeName}_BS_OFF.anim",
                            BuildToggleClip(avatarRoot, $"{safeName}_BS_OFF", null, singleRuleList, turnOn: false));

                    AddToggleLayer(fxCtrl, addedLayers++, pName, node.defaultActiveAtSpawn, onClip, offClip, typedTurnOffParams: turnOffTargets);
                    builtMenuControls[node] = (node.title, 102, pName, null, 1f, node.customIcon, null);
                }
                else
                {
                    RegisterParam(pName, "Float", Mathf.Clamp01(node.radialDefault01));

                    var radialClip = BuildRadialBlendShapeClip(avatarRoot, $"{safeName}_Radial", node.radialBlendShapeRenderer, node.radialBlendShapeName, node.radialMinValue, node.radialMaxValue);
                    radialClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_Radial.anim", radialClip);
                    AddRadialPuppetLayer(fxCtrl, addedLayers++, pName, node.radialDefault01, radialClip);
                    if (turnOffTargets.Count > 0)
                        AddRadialFloatTurnOffDriverLayer(fxCtrl, addedLayers++, pName, turnOffTargets, emptyClip);

                    builtMenuControls[node] = (node.title, 203, string.Empty, pName, 1f, node.customIcon, null);
                }

                summary.slidersBuilt++;
            }

            // 3. Неразрушающее редактирование УЖЕ существующих кнопок VRChat (Доп. объекты + BlendShapes + Скрывать пока надето, 0 новых бит!)
            foreach (var node in existingBsOverrides)
            {
                string pName = node.ActiveParameterName;
                if (string.IsNullOrEmpty(pName)) continue;

                var pInfo = existingAvatarParams?.FirstOrDefault(p => string.Equals(p.name, pName, StringComparison.Ordinal));
                string pType = pInfo != null ? pInfo.valueType : "Bool";
                string safeName = "Edit_" + RadialRichTextUtility.SanitizeFileName(node.title) + "_" + Mathf.RoundToInt(node.nativeControlValue);

                bool hasExtraObjs = node.targetObjects != null && node.targetObjects.Any(g => g != null);
                bool hasBs = node.blendShapeRules != null && node.blendShapeRules.Count > 0;
                if (hasExtraObjs || hasBs)
                {
                    node.SyncTargetObjectStatesLength();
                    var exInverted = new HashSet<GameObject>();
                    if (node.targetObjects != null)
                    {
                        for (int oi = 0; oi < node.targetObjects.Count; oi++)
                        {
                            var ogo = node.targetObjects[oi];
                            if (ogo != null && !node.GetEffectiveTargetStateWhenOn(oi))
                                exInverted.Add(ogo);
                        }
                    }
                    var onClip = BuildToggleClip(avatarRoot, $"{safeName}_ON", node.targetObjects, node.blendShapeRules, turnOn: true, invertedObjects: exInverted);
                    var offClip = BuildToggleClip(avatarRoot, $"{safeName}_OFF", node.targetObjects, node.blendShapeRules, turnOn: false, invertedObjects: exInverted);
                    onClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_ON.anim", onClip);
                    offClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_OFF.anim", offClip);
                    AddExistingParamOverrideLayer(fxCtrl, addedLayers++, pName, pType, node.nativeControlValue, onClip, offClip);
                    summary.existingOverridesBuilt++;
                }

                var hideObjs = resolveHiddenObjectsFunc != null ? new List<GameObject>(resolveHiddenObjectsFunc(node)) : new List<GameObject>();
                // Для VRCFury AvatarDissolve список disabledNativeObjects означает «исключить из растворения аватара»
                // (пересобирается через Fuwakie), а не «скрыть объект при включении кнопки»!
                bool isFuwakieAvatarDissolveNode = string.Equals(node.nativeSourceTag, "VRCFury", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(node.nativeParamName, "AvatarDissolve", StringComparison.OrdinalIgnoreCase);
                if (!isFuwakieAvatarDissolveNode && node.disabledNativeObjects != null)
                {
                    foreach (var dgo in node.disabledNativeObjects)
                        if (dgo != null && !hideObjs.Contains(dgo)) hideObjs.Add(dgo);
                }
                if (hideObjs.Count > 0)
                {
                    var hideClip = BuildHideOthersClip(avatarRoot, $"{safeName}_HideOthers", hideObjs);
                    hideClip = CreateOrReplaceClip($"{clipsFolder}/{safeName}_HideOthers.anim", hideClip);
                    AddExistingParamOverrideLayer(fxCtrl, addedLayers++, pName, pType, node.nativeControlValue, hideClip, emptyClip, layerPrefix: "RadialEditHide_");
                    summary.existingOverridesBuilt++;
                }

                var exParamType = string.Equals(pType, "Int", StringComparison.OrdinalIgnoreCase)
                    ? AnimatorControllerParameterType.Int
                    : (string.Equals(pType, "Float", StringComparison.OrdinalIgnoreCase) ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool);
                int exMatchInt = exParamType == AnimatorControllerParameterType.Int ? Mathf.RoundToInt(node.nativeControlValue) : 0;
                QueueEnableWhileActiveForNode(node, pName, exParamType, exMatchInt, false, safeName);
            }

            // 3B. Слои «Включать вместе с этим» (по параметру + прямые объекты до слоёв HideOthers!)
            foreach (var link in pendingEnableWithParamLinks)
            {
                AddEnableWithParamLayer(fxCtrl, link.srcParam, link.srcType, link.srcMatchIntVal, link.dstParam, link.dstType, link.dstOnVal, emptyClip);
                addedLayers++;
            }
            foreach (var e in pendingEnableOthersLayers)
            {
                AddEnableOthersOverrideLayer(fxCtrl, e.paramName, e.paramType, e.matchIntVal, e.defaultOn, e.enableClip, emptyClip);
                addedLayers++;
            }

            // 4. Добавляем ВСЕ односторонние слои «Скрывать пока надето» В САМЫЙ КОНЕЦ FX (высший приоритет над всеми вещами и нарядами!)
            foreach (var h in pendingHideOthersLayers)
            {
                AddHideOthersOverrideLayer(fxCtrl, h.paramName, h.defaultOn, h.hideClip, emptyClip, h.isFloatParam);
                addedLayers++;
            }

            // 4B. Слои BodyGuard для объектов (например, Body_base), скрытие которых перенесено из ModularAvatarObjectToggle на steady-состояние костюма
            foreach (var kv in bodyGuardSteadyParamsByObj)
            {
                var bgObj = kv.Key;
                var spList = kv.Value;
                if (bgObj == null || spList == null || spList.Count == 0) continue;
                string bgSafe = RadialRichTextUtility.SanitizeFileName(bgObj.name);
                var bgVisClip = CreateOrReplaceClip($"{clipsFolder}/BodyGuard_{bgSafe}_ON.anim",
                    BuildEnableOthersClip(avatarRoot, $"BodyGuard_{bgSafe}_ON", new List<GameObject> { bgObj }));
                var bgHideClip = CreateOrReplaceClip($"{clipsFolder}/BodyGuard_{bgSafe}_OFF.anim",
                    BuildHideOthersClip(avatarRoot, $"BodyGuard_{bgSafe}_OFF", new List<GameObject> { bgObj }));
                AddBodyGuardLayer(fxCtrl, addedLayers++, bgSafe, spList, bgVisClip, bgHideClip);
            }

            // 4C. Атомарная запись меню (только после успешной сборки всех материалов, клипов и FX-слоёв!)
            ClearStudioOwnedFolderMenusRecursive(rootMenu);
            LinkSubMenuFoldersRecursive(rootMenu);
            CleanAutoMaterialSwapControlsRecursive(rootMenu);
            PruneStaleStudioControlsRecursive(rootMenu);
            AppendBuiltControlsInTreeOrderRecursive(rootMenu, builtMenuControls, menusFolder, avatarParamsAsset);

            // 5. Очищаем устаревшие клипы MatSwap, осиротевшие LiteMaterials, удалённые файлы подменю и осиротевшие радиальные VFX
            CleanupOrphanedMatSwapClips(clipsFolder, usedMatSwapClipPaths);
            CleanupOrphanedLiteMaterials(liteMatsFolder, fxCtrl, avatarRoot);
            CleanupOrphanedStudioMenuAssets(menusFolder, rootMenu);
            VrcRadialDissolveBridge.CleanupOrphanedRadialVfxOnAvatar(avatarRoot, activeLiteVfxParams, activeFullVfxParams);

            EditorUtility.SetDirty(fxCtrl);
            AssetDatabase.SaveAssets();
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null)
                AssetDatabase.DeleteAsset(ctrlPath);
            string moveErr = AssetDatabase.MoveAsset(tempCtrlPath, ctrlPath);
            if (!string.IsNullOrEmpty(moveErr))
                Debug.LogWarning($"[Fuwakie Radial Menu] MoveAsset FX controller warning: {moveErr}");
            fxCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) ?? fxCtrl;
            if (fxCtrl != null) fxCtrl.name = "VrcRadialStudio_FX";

            // Создаём VrcRadialStudio_Params.asset, синхронизируем параметры на VRCAvatarDescriptor, сохраняем манифест проекта и ставим на аватар
            var paramsAsset = BuildVrcParamsAsset($"{avFolder}/VrcRadialStudio_Params.asset", paramDefs);
            bool syncedToDescriptor = SyncIsolatedAvatarExpressionParameters(avatarRoot, avFolder, paramDefs);
            SaveProjectManifest(avatarRoot, avFolder, rootMenu, resolveHiddenObjectsFunc);
            AssetDatabase.SaveAssets();
            InstallOnAvatar(avatarRoot, fxCtrl, paramsAsset, paramDefs, skipMaParamsIfSyncedToDescriptor: syncedToDescriptor);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return summary;
            }
            catch
            {
                if (AssetDatabase.LoadAssetAtPath<AnimatorController>(tempCtrlPath) != null)
                    AssetDatabase.DeleteAsset(tempCtrlPath);
                throw;
            }
        }

        private static void AppendBuiltControlsInTreeOrderRecursive(
            RadialMenuNode folder,
            Dictionary<RadialMenuNode, (string title, int type, string paramName, string subParamName, float val, Texture2D icon, ScriptableObject subMenu)> builtControls,
            string menusFolder,
            ScriptableObject avatarParamsAsset)
        {
            if (folder == null || folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (builtControls != null && builtControls.TryGetValue(c, out var spec))
                {
                    EnsureFolderHasMenuAsset(folder, menusFolder, avatarParamsAsset: avatarParamsAsset);
                    AppendControlToVrcMenuAsset(folder.folderMenuAsset, spec.title, spec.type, spec.paramName, spec.subParamName, spec.val, spec.icon, spec.subMenu);
                }
                if (c.IsFolder)
                    AppendBuiltControlsInTreeOrderRecursive(c, builtControls, menusFolder, avatarParamsAsset);
            }
        }

        private static bool AnimatorControllerControlsObject(RuntimeAnimatorController rac)
        {
            if (rac == null || rac.animationClips == null) return false;
            foreach (var clip in rac.animationClips)
            {
                if (clip == null) continue;
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (b.propertyName == "m_IsActive" ||
                        b.propertyName == "m_Enabled" ||
                        b.propertyName.StartsWith("material._DissolveParams", StringComparison.Ordinal) ||
                        b.propertyName == "material._DissolveAlpha")
                        return true;
                }
            }
            return false;
        }

        private static AnimatorController GetOrCreateEmptyNeutralizedController(string avFolder)
        {
            if (string.IsNullOrEmpty(avFolder)) return null;
            string path = $"{avFolder}/VrcRadialStudio_EmptyNeutralized.controller";
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (existing != null)
            {
                bool dirty = false;
                while (existing.layers != null && existing.layers.Length > 0)
                {
                    existing.RemoveLayer(0);
                    dirty = true;
                }
                while (existing.parameters != null && existing.parameters.Length > 0)
                {
                    existing.RemoveParameter(0);
                    dirty = true;
                }
                if (dirty) EditorUtility.SetDirty(existing);
                return existing;
            }

            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(path);
            if (ctrl != null)
            {
                while (ctrl.layers != null && ctrl.layers.Length > 0)
                    ctrl.RemoveLayer(0);
                while (ctrl.parameters != null && ctrl.parameters.Length > 0)
                    ctrl.RemoveParameter(0);
                EditorUtility.SetDirty(ctrl);
            }
            return ctrl;
        }

        private static List<GameObject> CollectAndMergeBodyGuardObjects(
            GameObject avatarRoot,
            RadialMenuNode node,
            HashSet<GameObject> allManagedStudioTargetObjs)
        {
            if (node == null || avatarRoot == null) return new List<GameObject>();
            if (node.bodyGuardHiddenObjects == null) node.bodyGuardHiddenObjects = new List<GameObject>();

            var newlyExtracted = ExtractAndNeutralizeManagedMaObjectToggles(avatarRoot, node.targetObjects);
            foreach (var g in newlyExtracted)
            {
                if (g != null && !node.bodyGuardHiddenObjects.Contains(g))
                    node.bodyGuardHiddenObjects.Add(g);
            }

            return node.bodyGuardHiddenObjects
                .Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)
                    && (allManagedStudioTargetObjs == null || !allManagedStudioTargetObjs.Contains(g))
                    && (node.targetObjects == null || !node.targetObjects.Contains(g)))
                .Distinct()
                .ToList();
        }

        private static void RegisterBodyGuardTargets(
            Dictionary<GameObject, List<(string paramName, bool defaultOn)>> map,
            List<GameObject> targets,
            string steadyParamName,
            bool defaultOn)
        {
            if (map == null || targets == null || targets.Count == 0 || string.IsNullOrEmpty(steadyParamName)) return;
            foreach (var bgGo in targets)
            {
                if (bgGo == null) continue;
                if (!map.TryGetValue(bgGo, out var spList))
                {
                    spList = new List<(string paramName, bool defaultOn)>();
                    map[bgGo] = spList;
                }
                if (!spList.Any(x => string.Equals(x.paramName, steadyParamName, StringComparison.Ordinal)))
                    spList.Add((steadyParamName, defaultOn));
            }
        }

        private static List<GameObject> ExtractAndNeutralizeManagedMaObjectToggles(GameObject avatarRoot, IEnumerable<GameObject> targetObjects)
        {
            var result = new List<GameObject>();
            if (avatarRoot == null || targetObjects == null) return result;

            foreach (var go in targetObjects.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
            {
                var behaviours = go.GetComponentsInChildren<MonoBehaviour>(true);
                foreach (var mb in behaviours)
                {
                    if (mb == null) continue;
                    string fn = mb.GetType().FullName ?? mb.GetType().Name;
                    if (!fn.EndsWith("ModularAvatarObjectToggle", StringComparison.Ordinal)) continue;

                    var so = new SerializedObject(mb);
                    var invProp = so.FindProperty("m_inverted");
                    if (invProp != null && invProp.boolValue) continue;

                    var objsProp = so.FindProperty("m_objects");
                    if (objsProp == null || !objsProp.isArray) continue;

                    var indicesToDelete = new List<int>();
                    for (int i = 0; i < objsProp.arraySize; i++)
                    {
                        var el = objsProp.GetArrayElementAtIndex(i);
                        var actP = el.FindPropertyRelative("Active");
                        if (actP != null && actP.boolValue) continue;

                        GameObject hiddenGo = null;
                        var refProp = el.FindPropertyRelative("Object");
                        if (refProp != null)
                        {
                            var directObj = refProp.FindPropertyRelative("targetObject")?.objectReferenceValue as GameObject;
                            if (directObj != null)
                                hiddenGo = directObj;
                            else
                            {
                                string refPath = refProp.FindPropertyRelative("referencePath")?.stringValue;
                                if (!string.IsNullOrEmpty(refPath))
                                {
                                    var foundTf = avatarRoot.transform.Find(refPath);
                                    if (foundTf != null) hiddenGo = foundTf.gameObject;
                                }
                            }
                        }

                        if (hiddenGo != null && hiddenGo != avatarRoot && hiddenGo.transform.IsChildOf(avatarRoot.transform))
                        {
                            if (!result.Contains(hiddenGo)) result.Add(hiddenGo);
                            indicesToDelete.Add(i);
                        }
                    }

                    if (indicesToDelete.Count > 0)
                    {
                        // ВАЖНО: Modular Avatar FindObjectToggles НЕ проверяет mb.enabled == false!
                        // Поэтому перенесённые записи необходимо физически удалить из m_objects, иначе MA всё равно сгенерирует FX-слой!
                        Undo.RecordObject(mb, "Transfer MA Object Toggle to BodyGuard");
                        for (int di = indicesToDelete.Count - 1; di >= 0; di--)
                            objsProp.DeleteArrayElementAtIndex(indicesToDelete[di]);
                        so.ApplyModifiedPropertiesWithoutUndo();
                        if (objsProp.arraySize == 0)
                            mb.enabled = false;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(mb);
                        EditorUtility.SetDirty(mb);
                        if (avatarRoot.scene.IsValid())
                            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatarRoot.scene);
                    }
                }
            }
            return result;
        }

        private static void AttachSteadyDriverToLayerStates(AnimatorController ctrl, int layerIdx, string steadyParam, bool defaultOn)
        {
            if (ctrl == null || layerIdx < 0 || layerIdx >= ctrl.layers.Length || string.IsNullOrEmpty(steadyParam)) return;
            var sm = ctrl.layers[layerIdx].stateMachine;
            if (sm == null) return;
            if (!ctrl.parameters.Any(p => p.name == steadyParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = steadyParam, type = AnimatorControllerParameterType.Bool, defaultBool = defaultOn });

            foreach (var cs in sm.states)
            {
                var st = cs.state;
                if (st == null) continue;
                string sn = st.name ?? string.Empty;
                bool isSteadyOn = string.Equals(sn, "Init_ON", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(sn, "Idle_ON", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(sn, "ON", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(sn, "StayOn", StringComparison.OrdinalIgnoreCase);
                bool isOffOrDissolving = sn.IndexOf("OFF", StringComparison.OrdinalIgnoreCase) >= 0
                    || sn.IndexOf("Dissolve", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isSteadyOn)
                    TryAttachVrcParameterDriverSet(st, steadyParam, 1f);
                else if (isOffOrDissolving)
                    TryAttachVrcParameterDriverSet(st, steadyParam, 0f);
            }
        }

        private static void AddBodyGuardLayer(
            AnimatorController ctrl,
            int layerIdx,
            string bgSafeName,
            List<(string paramName, bool defaultOn)> steadyParams,
            AnimationClip visibleClip,
            AnimationClip hiddenClip)
        {
            if (ctrl == null || steadyParams == null || steadyParams.Count == 0) return;
            foreach (var sp in steadyParams)
            {
                if (string.IsNullOrEmpty(sp.paramName)) continue;
                if (!ctrl.parameters.Any(p => p.name == sp.paramName))
                    ctrl.AddParameter(new AnimatorControllerParameter { name = sp.paramName, type = AnimatorControllerParameterType.Bool, defaultBool = sp.defaultOn });
            }

            var sm = new AnimatorStateMachine { name = $"RadialBodyGuard_{bgSafeName}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stVisible = sm.AddState("Body_Visible", new Vector3(240, 60, 0));
            stVisible.motion = visibleClip; stVisible.writeDefaultValues = false;
            var stHidden = sm.AddState("Body_Hidden", new Vector3(240, 180, 0));
            stHidden.motion = hiddenClip; stHidden.writeDefaultValues = false;
            sm.defaultState = stVisible;

            foreach (var sp in steadyParams)
            {
                if (string.IsNullOrEmpty(sp.paramName)) continue;
                var tHide = stVisible.AddTransition(stHidden);
                tHide.hasExitTime = false; tHide.duration = 0f;
                tHide.AddCondition(AnimatorConditionMode.If, 0f, sp.paramName);
            }

            var tShow = stHidden.AddTransition(stVisible);
            tShow.hasExitTime = false; tShow.duration = 0f;
            foreach (var sp in steadyParams)
            {
                if (string.IsNullOrEmpty(sp.paramName)) continue;
                tShow.AddCondition(AnimatorConditionMode.IfNot, 0f, sp.paramName);
            }
        }

        private static void NeutralizeConflictingClothModularAvatarToggles(GameObject avatarRoot, IEnumerable<GameObject> studioTargetObjects, string avFolder)
        {
            if (avatarRoot == null || studioTargetObjects == null) return;
            int neutralizedCount = 0;
            AnimatorController emptyCtrl = null;
            AnimatorController EnsureEmptyCtrl()
            {
                if (emptyCtrl == null)
                    emptyCtrl = GetOrCreateEmptyNeutralizedController(avFolder);
                return emptyCtrl;
            }

            foreach (var go in studioTargetObjects.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
            {
                bool hasConflictingFxMerge = false;
                var behaviours = go.GetComponentsInChildren<MonoBehaviour>(true);
                foreach (var mb in behaviours)
                {
                    if (mb == null) continue;
                    string fn = mb.GetType().FullName ?? mb.GetType().Name;
                    if (!fn.EndsWith("ModularAvatarMergeAnimator", StringComparison.Ordinal)) continue;

                    var so = new SerializedObject(mb);
                    var ltProp = so.FindProperty("layerType");
                    var animProp = so.FindProperty("animator");
                    if (ltProp != null && ltProp.intValue == 5 && animProp != null)
                    {
                        var rac = animProp.objectReferenceValue as RuntimeAnimatorController;
                        if (rac != null)
                        {
                            string racPath = AssetDatabase.GetAssetPath(rac);
                            bool alreadyEmptyAsset = !string.IsNullOrEmpty(racPath) &&
                                racPath.EndsWith("/VrcRadialStudio_EmptyNeutralized.controller", StringComparison.OrdinalIgnoreCase);
                            if (!alreadyEmptyAsset && AnimatorControllerControlsObject(rac))
                            {
                                var ec = EnsureEmptyCtrl();
                                if (ec != null)
                                {
                                    Undo.RecordObject(mb, "Neutralize Conflicting Cloth MA Animator");
                                    animProp.objectReferenceValue = ec;
                                    so.ApplyModifiedPropertiesWithoutUndo();
                                    EditorUtility.SetDirty(mb);
                                    hasConflictingFxMerge = true;
                                    neutralizedCount++;
                                }
                            }
                        }
                        else if (animProp.objectReferenceValue == null)
                        {
                            // Auto-repair previously nullified MergeAnimator (prevents [MA-1300] No animator to merge specified)
                            var ec = EnsureEmptyCtrl();
                            if (ec != null)
                            {
                                Undo.RecordObject(mb, "Repair Null Neutralized Cloth MA Animator");
                                animProp.objectReferenceValue = ec;
                                so.ApplyModifiedPropertiesWithoutUndo();
                                EditorUtility.SetDirty(mb);
                                hasConflictingFxMerge = true;
                                neutralizedCount++;
                            }
                        }
                    }
                }

                foreach (var mb in behaviours)
                {
                    if (mb == null) continue;
                    string fn = mb.GetType().FullName ?? mb.GetType().Name;
                    bool isMaMenuInstaller = fn.EndsWith("ModularAvatarMenuInstaller", StringComparison.Ordinal);
                    bool isMaMenuItem = fn.EndsWith("ModularAvatarMenuItem", StringComparison.Ordinal);
                    if ((isMaMenuInstaller && (hasConflictingFxMerge || mb.gameObject == go)) ||
                        (isMaMenuItem && hasConflictingFxMerge))
                    {
                        if (mb.enabled)
                        {
                            Undo.RecordObject(mb, "Disable Conflicting Cloth MA Menu");
                            mb.enabled = false;
                            EditorUtility.SetDirty(mb);
                            neutralizedCount++;
                        }
                    }
                }
            }

            if (neutralizedCount > 0)
            {
                RadialLoc.Log(
                    $"Neutralized {neutralizedCount} built-in Modular Avatar toggle/menu component(s) on managed outfit prefabs so VrcRadialMenuStudio controls visibility cleanly.",
                    $"Отключено {neutralizedCount} встроенных Modular Avatar тогглов/меню на добавленной одежде, чтобы VrcRadialMenuStudio управлял видимостью и меню без конфликтов.",
                    $"管理対象衣装内の競合する Modular Avatar トグル/メニュー ({neutralizedCount} 件) を無効化しました。");
            }
        }

        internal static List<GameObject> CollectReparentedMaChildObjects(GameObject rootGo, GameObject avatarRoot)
        {
            var result = new List<GameObject>();
            if (rootGo == null || avatarRoot == null) return result;
            if (rootGo == avatarRoot || !rootGo.transform.IsChildOf(avatarRoot.transform)) return result;

            var added = new HashSet<GameObject> { rootGo };
            var mergeSubtrees = new List<Transform>();

            foreach (var mb in rootGo.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                string fn = mb.GetType().FullName ?? mb.GetType().Name;
                if (fn.EndsWith("ModularAvatarBoneProxy", StringComparison.Ordinal))
                {
                    if (mb.gameObject != rootGo && added.Add(mb.gameObject))
                        result.Add(mb.gameObject);
                }
                else if (fn.EndsWith("ModularAvatarMergeArmature", StringComparison.Ordinal))
                {
                    if (!mergeSubtrees.Contains(mb.transform))
                        mergeSubtrees.Add(mb.transform);
                }
            }

            foreach (var mt in mergeSubtrees)
            {
                if (mt == null) continue;
                foreach (var r in mt.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.gameObject == rootGo) continue;
                    string rn = r.gameObject.name;
                    if (rn.StartsWith("DissolveVFX", StringComparison.Ordinal) ||
                        rn.StartsWith("PoiDissolveVFX", StringComparison.Ordinal) ||
                        rn.StartsWith("AvatarDissolveVFX", StringComparison.Ordinal) ||
                        rn.StartsWith("FuwakieRadialVfx", StringComparison.Ordinal)) continue;
                    if (added.Add(r.gameObject))
                        result.Add(r.gameObject);
                }
                foreach (var ps in mt.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps == null || ps.gameObject == rootGo) continue;
                    string pn = ps.gameObject.name;
                    if (pn.StartsWith("DissolveVFX", StringComparison.Ordinal) ||
                        pn.StartsWith("PoiDissolveVFX", StringComparison.Ordinal) ||
                        pn.StartsWith("AvatarDissolveVFX", StringComparison.Ordinal) ||
                        pn.StartsWith("FuwakieRadialVfx", StringComparison.Ordinal)) continue;
                    if (added.Add(ps.gameObject))
                        result.Add(ps.gameObject);
                }
                foreach (var lt in mt.GetComponentsInChildren<Light>(true))
                {
                    if (lt == null || lt.gameObject == rootGo) continue;
                    string ln = lt.gameObject.name;
                    if (ln.StartsWith("DissolveVFX", StringComparison.Ordinal) ||
                        ln.StartsWith("PoiDissolveVFX", StringComparison.Ordinal) ||
                        ln.StartsWith("AvatarDissolveVFX", StringComparison.Ordinal) ||
                        ln.StartsWith("FuwakieRadialVfx", StringComparison.Ordinal)) continue;
                    if (added.Add(lt.gameObject))
                        result.Add(lt.gameObject);
                }
            }

            return result;
        }

        private static bool FolderContainsNodeRecursive(RadialMenuNode folder, RadialMenuNode target)
        {
            if (folder == null || folder.children == null || target == null) return false;
            foreach (var c in folder.children)
            {
                if (c == target) return true;
                if (c != null && c.IsFolder && FolderContainsNodeRecursive(c, target)) return true;
            }
            return false;
        }

        private static void ClearStudioOwnedFolderMenusRecursive(RadialMenuNode folder)
        {
            if (folder == null || folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || !c.IsFolder) continue;
                // Если это папка, созданная студией (Menu_*.asset в папке Menus), очищаем её controls перед чистой перезаписью,
                // чтобы переименованные или старые кнопки никогда не дублировались!
                if (c.slotKind == RadialSlotKind.SubMenu && c.folderMenuAsset != null)
                {
                    string assetPath = AssetDatabase.GetAssetPath(c.folderMenuAsset);
                    string fileName = string.IsNullOrEmpty(assetPath) ? string.Empty : Path.GetFileName(assetPath);
                    if (!string.IsNullOrEmpty(assetPath)
                        && assetPath.IndexOf("/Menus/", StringComparison.OrdinalIgnoreCase) >= 0
                        && fileName.StartsWith("Menu_", StringComparison.OrdinalIgnoreCase))
                    {
                        var so = new SerializedObject(c.folderMenuAsset);
                        var ctrls = so.FindProperty("controls");
                        if (ctrls != null && ctrls.isArray)
                        {
                            ctrls.ClearArray();
                            so.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(c.folderMenuAsset);
                        }
                    }
                }
                ClearStudioOwnedFolderMenusRecursive(c);
            }
        }

        private static string BuildUniqueFolderKey(RadialMenuNode folder, Dictionary<RadialMenuNode, RadialMenuNode> parentMap, HashSet<string> usedOutfitParams)
        {
            var chain = new List<string>();
            var cur = folder;
            int guard = 0;
            while (cur != null && guard++ < 8)
            {
                if (parentMap != null && parentMap.TryGetValue(cur, out var p) && p != null)
                {
                    chain.Add(RadialRichTextUtility.SanitizeFileName(cur.title));
                    cur = p;
                }
                else
                {
                    break;
                }
            }
            chain.Reverse();
            string baseKey = chain.Count > 0 ? string.Join("_", chain) : RadialRichTextUtility.SanitizeFileName(folder?.title ?? "Folder");
            if (baseKey.Length > 48) baseKey = baseKey.Substring(baseKey.Length - 48);

            string key = baseKey;
            int suffix = 2;
            while (usedOutfitParams != null && usedOutfitParams.Contains($"RadialOutfit_{key}"))
            {
                key = $"{baseKey}_{suffix++}";
            }
            return key;
        }

        private static void AssignUniqueFolderMenuAssetsRecursive(
            RadialMenuNode folder,
            string menusFolder,
            string hierarchyPrefix,
            HashSet<ScriptableObject> usedMenuAssets,
            HashSet<string> usedMenuPaths,
            Dictionary<RadialMenuNode, RadialMenuNode> parentMap,
            ScriptableObject avatarParamsAsset = null)
        {
            if (folder == null || folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                parentMap[c] = folder;
                if (!c.IsFolder) continue;

                string safeTitle = RadialRichTextUtility.SanitizeFileName(c.title);
                string curPrefix = string.IsNullOrEmpty(hierarchyPrefix) ? safeTitle : $"{hierarchyPrefix}_{safeTitle}";

                if (c.slotKind == RadialSlotKind.SubMenu)
                {
                    // Если у подпапки уже был ассет, но он уже занят другой папкой (например, две папки "Folder"
                    // ранее разделили один Menu_Folder.asset) — отвязываем дубликат, чтобы создать свой отдельный файл!
                    if (c.folderMenuAsset != null && usedMenuAssets.Contains(c.folderMenuAsset))
                    {
                        c.folderMenuAsset = null;
                        c.nativeSubMenuAsset = null;
                    }

                    EnsureFolderHasMenuAsset(c, menusFolder, curPrefix, usedMenuPaths, avatarParamsAsset);

                    if (c.folderMenuAsset != null)
                    {
                        usedMenuAssets.Add(c.folderMenuAsset);
                        string p = AssetDatabase.GetAssetPath(c.folderMenuAsset);
                        if (!string.IsNullOrEmpty(p)) usedMenuPaths.Add(p);
                    }
                }
                else if (c.folderMenuAsset != null)
                {
                    usedMenuAssets.Add(c.folderMenuAsset);
                    string p = AssetDatabase.GetAssetPath(c.folderMenuAsset);
                    if (!string.IsNullOrEmpty(p)) usedMenuPaths.Add(p);
                }

                AssignUniqueFolderMenuAssetsRecursive(c, menusFolder, curPrefix, usedMenuAssets, usedMenuPaths, parentMap, avatarParamsAsset);
            }
        }

        private static void LinkSubMenuFoldersRecursive(RadialMenuNode folder)
        {
            if (folder == null || folder.children == null) return;

            string parentPath = folder.folderMenuAsset != null ? AssetDatabase.GetAssetPath(folder.folderMenuAsset) : string.Empty;
            string parentFileName = !string.IsNullOrEmpty(parentPath) ? Path.GetFileName(parentPath) : string.Empty;
            // ТОЛЬКО папки, созданные студией (Menus/Menu_*.asset), очищаются перед пересборкой —
            // НЕ *_Isolated.asset (клоны родного меню аватара), чтобы не дублировать VRCFury/ModularAvatar папки вроде Dissolve System!
            bool parentIsStudioMenu = !string.IsNullOrEmpty(parentPath)
                && parentPath.IndexOf("/Menus/", StringComparison.OrdinalIgnoreCase) >= 0
                && parentFileName.StartsWith("Menu_", StringComparison.OrdinalIgnoreCase);

            // Если в родительском меню остались:
            // 1) дублирующая ссылка на VRCFury/ModularAvatar подменю в *_Isolated.asset (например Dissolve System), ИЛИ
            // 2) ссылка на созданную студией папку (Menus/Menu_*.asset), которую пользователь уже удалил с колеса —
            // аккуратно удаляем такие осиротевшие пункты!
            if (folder.folderMenuAsset != null)
            {
                bool isIsolatedParent = parentFileName.EndsWith("_Isolated.asset", StringComparison.OrdinalIgnoreCase);
                var externalSubMenus = new HashSet<ScriptableObject>();
                var liveSubMenus = new HashSet<ScriptableObject>();
                foreach (var ch in folder.children)
                {
                    if (ch == null || ch.slotKind == RadialSlotKind.Empty || !ch.IsFolder || ch.folderMenuAsset == null) continue;
                    liveSubMenus.Add(ch.folderMenuAsset);
                    if (isIsolatedParent && ch.slotKind == RadialSlotKind.ExistingVrcControl &&
                        (string.Equals(ch.nativeSourceTag, "VRCFury", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(ch.nativeSourceTag, "ModularAvatar", StringComparison.OrdinalIgnoreCase)))
                    {
                        externalSubMenus.Add(ch.folderMenuAsset);
                    }
                }

                var soParent = new SerializedObject(folder.folderMenuAsset);
                var ctrls = soParent.FindProperty("controls");
                if (ctrls != null && ctrls.isArray)
                {
                    bool removed = false;
                    for (int i = ctrls.arraySize - 1; i >= 0; i--)
                    {
                        var sm = ctrls.GetArrayElementAtIndex(i).FindPropertyRelative("subMenu")?.objectReferenceValue as ScriptableObject;
                        if (sm == null) continue;

                        bool isDuplicateExternal = externalSubMenus.Contains(sm);
                        bool isOrphanedStudioMenu = false;
                        if (!liveSubMenus.Contains(sm))
                        {
                            string smPath = AssetDatabase.GetAssetPath(sm);
                            string smFile = string.IsNullOrEmpty(smPath) ? string.Empty : Path.GetFileName(smPath);
                            if (!string.IsNullOrEmpty(smPath)
                                && smPath.IndexOf("/Menus/", StringComparison.OrdinalIgnoreCase) >= 0
                                && smFile.StartsWith("Menu_", StringComparison.OrdinalIgnoreCase))
                            {
                                isOrphanedStudioMenu = true;
                            }
                        }

                        if (isDuplicateExternal || isOrphanedStudioMenu)
                        {
                            ctrls.DeleteArrayElementAtIndex(i);
                            removed = true;
                        }
                    }
                    if (removed)
                    {
                        soParent.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(folder.folderMenuAsset);
                    }
                }
            }

            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty || !c.IsFolder) continue;
                bool isExternalAddonFolder = c.slotKind == RadialSlotKind.ExistingVrcControl &&
                    (string.Equals(c.nativeSourceTag, "VRCFury", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(c.nativeSourceTag, "ModularAvatar", StringComparison.OrdinalIgnoreCase));

                if (!isExternalAddonFolder && folder.folderMenuAsset != null && c.folderMenuAsset != null && folder.folderMenuAsset != c.folderMenuAsset)
                {
                    if (c.slotKind == RadialSlotKind.SubMenu || parentIsStudioMenu)
                        AppendSubMenuControlToVrcMenuAsset(folder.folderMenuAsset, c.title, c.customIcon, c.folderMenuAsset);
                }
                LinkSubMenuFoldersRecursive(c);
            }
        }

        private static void PruneStaleStudioControlsRecursive(RadialMenuNode folder)
        {
            if (folder == null || folder.children == null) return;

            if (folder.folderMenuAsset != null)
            {
                var liveSubMenus = new HashSet<ScriptableObject>();
                var liveParams = new HashSet<string>(StringComparer.Ordinal);
                foreach (var ch in folder.children)
                {
                    if (ch == null || ch.slotKind == RadialSlotKind.Empty) continue;
                    if (ch.IsFolder)
                    {
                        if (ch.folderMenuAsset != null) liveSubMenus.Add(ch.folderMenuAsset);
                        if (ch.nativeSubMenuAsset != null) liveSubMenus.Add(ch.nativeSubMenuAsset);
                    }
                    else
                    {
                        string ap = ch.ActiveParameterName;
                        if (!string.IsNullOrEmpty(ap)) liveParams.Add(ap);
                        if (!string.IsNullOrEmpty(ch.nativeParamName)) liveParams.Add(ch.nativeParamName);
                        if (!string.IsNullOrEmpty(ch.nativeSubParamName)) liveParams.Add(ch.nativeSubParamName);
                    }
                }

                var soParent = new SerializedObject(folder.folderMenuAsset);
                var ctrls = soParent.FindProperty("controls");
                if (ctrls != null && ctrls.isArray)
                {
                    bool removed = false;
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

                        bool removeControl = false;
                        if (cType == 103 && sm != null && !liveSubMenus.Contains(sm))
                        {
                            string smPath = AssetDatabase.GetAssetPath(sm);
                            string smFile = string.IsNullOrEmpty(smPath) ? string.Empty : Path.GetFileName(smPath);
                            if (!string.IsNullOrEmpty(smPath) &&
                                smPath.IndexOf("/Menus/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                smFile.StartsWith("Menu_", StringComparison.OrdinalIgnoreCase))
                            {
                                removeControl = true;
                            }
                        }

                        if (!removeControl)
                        {
                            if ((IsStudioOwnedExpressionParam(ep) && !liveParams.Contains(ep)) ||
                                (IsStudioOwnedExpressionParam(esp) && !liveParams.Contains(esp)))
                            {
                                removeControl = true;
                            }
                        }

                        if (removeControl)
                        {
                            ctrls.DeleteArrayElementAtIndex(i);
                            removed = true;
                        }
                    }

                    if (removed)
                    {
                        soParent.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(folder.folderMenuAsset);
                    }
                }
            }

            foreach (var c in folder.children)
            {
                if (c != null && c.slotKind != RadialSlotKind.Empty && c.IsFolder)
                    PruneStaleStudioControlsRecursive(c);
            }
        }

        private static void CleanupOrphanedStudioMenuAssets(string menusFolder, RadialMenuNode rootMenu)
        {
            if (string.IsNullOrEmpty(menusFolder) || !AssetDatabase.IsValidFolder(menusFolder) || rootMenu == null)
                return;

            var referencedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void CollectRefs(RadialMenuNode folder)
            {
                if (folder == null) return;
                if (folder.folderMenuAsset != null)
                {
                    string p = AssetDatabase.GetAssetPath(folder.folderMenuAsset);
                    if (!string.IsNullOrEmpty(p)) referencedPaths.Add(p);
                }
                if (folder.nativeSubMenuAsset != null)
                {
                    string p = AssetDatabase.GetAssetPath(folder.nativeSubMenuAsset);
                    if (!string.IsNullOrEmpty(p)) referencedPaths.Add(p);
                }
                if (folder.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.IsFolder) CollectRefs(c);
                }
            }
            CollectRefs(rootMenu);

            try
            {
                string absDir = Path.GetFullPath(menusFolder);
                if (!Directory.Exists(absDir)) return;
                foreach (string file in Directory.GetFiles(absDir, "Menu_*.asset", SearchOption.TopDirectoryOnly))
                {
                    string rel = file.Replace('\\', '/');
                    int idx = rel.IndexOf("/Assets/", StringComparison.OrdinalIgnoreCase);
                    string assetPath = idx >= 0 ? rel.Substring(idx + 1) : $"{menusFolder}/{Path.GetFileName(file)}";
                    if (!referencedPaths.Contains(assetPath))
                        AssetDatabase.DeleteAsset(assetPath);
                }
            }
            catch { }
        }

        private static bool ExistingControlHasStudioEdits(RadialMenuNode c, Func<RadialMenuNode, List<GameObject>> resolveHiddenObjectsFunc)
        {
            if (c == null || c.IsFolder || c.slotKind != RadialSlotKind.ExistingVrcControl) return false;
            bool hasObjs = c.targetObjects != null && c.targetObjects.Any(g => g != null);
            bool hasBs = c.blendShapeRules != null && c.blendShapeRules.Count > 0;
            bool hasHide = (resolveHiddenObjectsFunc != null && resolveHiddenObjectsFunc(c).Count > 0)
                        || (c.hideWhileActiveExtraObjects != null && c.hideWhileActiveExtraObjects.Any(g => g != null))
                        || (c.hideWhileActiveMenuNodes != null && c.hideWhileActiveMenuNodes.Count > 0);
            bool hasEnableWith = (c.enableWhileActiveExtraObjects != null && c.enableWhileActiveExtraObjects.Any(g => g != null))
                        || (c.enableWhileActiveMenuNodes != null && c.enableWhileActiveMenuNodes.Count > 0)
                        || (c.enableWhileActiveNodeKeys != null && c.enableWhileActiveNodeKeys.Count > 0);
            bool hasDisabledNative = c.disabledNativeObjects != null && c.disabledNativeObjects.Any(g => g != null);
            return hasObjs || hasBs || hasHide || hasEnableWith || hasDisabledNative;
        }

        public static string BuildNodeMenuPath(RadialMenuNode rootMenu, RadialMenuNode target)
        {
            if (rootMenu == null || target == null) return string.Empty;
            if (rootMenu == target) return RadialRichTextUtility.StripRichText(rootMenu.title ?? string.Empty).Replace("/", "-");

            bool FindPath(RadialMenuNode folder, List<string> parts)
            {
                if (folder?.children == null) return false;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    string seg = RadialRichTextUtility.StripRichText(c.title ?? string.Empty).Replace("/", "-");
                    parts.Add(seg);
                    if (c == target) return true;
                    if (c.IsFolder && FindPath(c, parts)) return true;
                    parts.RemoveAt(parts.Count - 1);
                }
                return false;
            }

            var pathParts = new List<string>();
            return FindPath(rootMenu, pathParts) ? string.Join("/", pathParts) : string.Empty;
        }

        private static RadialMenuNode FindParentFolder(RadialMenuNode rootMenu, RadialMenuNode target)
        {
            if (rootMenu == null || target == null || rootMenu.children == null) return null;
            foreach (var c in rootMenu.children)
            {
                if (c == null) continue;
                if (c == target) return rootMenu;
                if (c.IsFolder)
                {
                    var found = FindParentFolder(c, target);
                    if (found != null) return found;
                }
            }
            return null;
        }

        public static string BuildNodeLookupKey(RadialMenuNode rootMenu, RadialMenuNode target)
        {
            if (rootMenu == null || target == null) return string.Empty;
            string menuPath = BuildNodeMenuPath(rootMenu, target);
            if (target.IsFolder)
            {
                string fGuid = GetAssetGuid(target.folderMenuAsset != null ? target.folderMenuAsset : target.nativeSubMenuAsset);
                return $"F|{fGuid}|{menuPath}";
            }

            var pf = FindParentFolder(rootMenu, target);
            string pGuid = pf != null ? GetAssetGuid(pf.folderMenuAsset) : string.Empty;
            int val = target.slotKind == RadialSlotKind.ExistingVrcControl
                ? Mathf.RoundToInt(target.nativeControlValue)
                : (!string.IsNullOrEmpty(target.outfitGroupParamName) ? target.outfitGroupValue : 1);
            return $"I|{pGuid}|{target.ActiveParameterName}|{val}|{menuPath}";
        }

        public static RadialMenuNode ResolveNodeFromLookupKey(RadialMenuNode rootMenu, string key)
        {
            if (rootMenu == null || string.IsNullOrEmpty(key)) return null;
            string[] parts = key.Split(new[] { '|' }, 5);
            if (parts.Length < 3) return null;

            bool wantFolder = parts[0] == "F";
            var allNodes = new List<(RadialMenuNode node, RadialMenuNode parent, string menuPath)>();
            void CollectAll(RadialMenuNode folder, string prefix)
            {
                if (folder?.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    string seg = RadialRichTextUtility.StripRichText(c.title ?? string.Empty).Replace("/", "-");
                    string mp = string.IsNullOrEmpty(prefix) ? seg : $"{prefix}/{seg}";
                    allNodes.Add((c, folder, mp));
                    if (c.IsFolder) CollectAll(c, mp);
                }
            }
            CollectAll(rootMenu, string.Empty);

            if (wantFolder)
            {
                string wantGuid = parts[1];
                string wantPath = parts[2];
                if (!string.IsNullOrEmpty(wantGuid))
                {
                    var byGuid = allNodes.FirstOrDefault(x => x.node.IsFolder &&
                        (string.Equals(GetAssetGuid(x.node.folderMenuAsset), wantGuid, StringComparison.Ordinal) ||
                         string.Equals(GetAssetGuid(x.node.nativeSubMenuAsset), wantGuid, StringComparison.Ordinal)));
                    if (byGuid.node != null) return byGuid.node;
                }
                if (!string.IsNullOrEmpty(wantPath))
                {
                    var byPath = allNodes.FirstOrDefault(x => x.node.IsFolder && string.Equals(x.menuPath, wantPath, StringComparison.OrdinalIgnoreCase));
                    if (byPath.node != null) return byPath.node;
                }
                return null;
            }

            if (parts.Length < 5) return null;
            string pGuid = parts[1];
            string pName = parts[2];
            int.TryParse(parts[3], out int val);
            string iPath = parts[4];

            bool NodeMatchesParam(RadialMenuNode n, string wantParam)
            {
                if (n == null || string.IsNullOrEmpty(wantParam)) return false;
                if (string.Equals(n.ActiveParameterName, wantParam, StringComparison.Ordinal)) return true;
                if (string.Equals(n.nativeParamName, wantParam, StringComparison.Ordinal)) return true;
                if (string.Equals(n.nativeSubParamName, wantParam, StringComparison.Ordinal)) return true;
                string fallbackItemParam = "RadialItem_" + RadialRichTextUtility.SanitizeFileName(n.title);
                return string.Equals(fallbackItemParam, wantParam, StringComparison.Ordinal);
            }

            int NodeValue(RadialMenuNode n) =>
                n.slotKind == RadialSlotKind.ExistingVrcControl
                    ? Mathf.RoundToInt(n.nativeControlValue)
                    : (!string.IsNullOrEmpty(n.outfitGroupParamName) ? n.outfitGroupValue : 1);

            if (!string.IsNullOrEmpty(pGuid) && !string.IsNullOrEmpty(pName))
            {
                var exact = allNodes.FirstOrDefault(x => !x.node.IsFolder &&
                    string.Equals(GetAssetGuid(x.parent?.folderMenuAsset), pGuid, StringComparison.Ordinal) &&
                    NodeMatchesParam(x.node, pName) &&
                    NodeValue(x.node) == val);
                if (exact.node != null) return exact.node;
            }
            if (!string.IsNullOrEmpty(iPath))
            {
                var byPath = allNodes.FirstOrDefault(x => !x.node.IsFolder && string.Equals(x.menuPath, iPath, StringComparison.OrdinalIgnoreCase));
                if (byPath.node != null) return byPath.node;
            }
            if (!string.IsNullOrEmpty(pName))
            {
                var byParamVal = allNodes.Where(x => !x.node.IsFolder && NodeMatchesParam(x.node, pName) && NodeValue(x.node) == val).ToList();
                if (byParamVal.Count == 1) return byParamVal[0].node;
                var byParam = allNodes.Where(x => !x.node.IsFolder && NodeMatchesParam(x.node, pName)).ToList();
                if (byParam.Count == 1) return byParam[0].node;
            }
            return null;
        }

        public static void SyncDefaultIgnoreKeys(RadialMenuNode rootMenu, RadialMenuNode node)
        {
            if (node == null) return;
            if (node.defaultIgnoreMenuNodes == null) node.defaultIgnoreMenuNodes = new List<RadialMenuNode>();
            if (node.defaultIgnoreNodeKeys == null) node.defaultIgnoreNodeKeys = new List<string>();
            if (node.defaultIgnoreExtraObjects == null) node.defaultIgnoreExtraObjects = new List<GameObject>();

            if (rootMenu == null) return;
            node.defaultIgnoreMenuNodes.RemoveAll(n => n == null);
            var keys = new List<string>();
            foreach (var n in node.defaultIgnoreMenuNodes)
            {
                string k = BuildNodeLookupKey(rootMenu, n);
                if (!string.IsNullOrEmpty(k) && !keys.Contains(k)) keys.Add(k);
            }
            node.defaultIgnoreNodeKeys = keys;
        }

        public static void EnsureDefaultIgnoreNodesHydrated(RadialMenuNode rootMenu, RadialMenuNode node)
        {
            if (node == null) return;
            if (node.defaultIgnoreMenuNodes == null) node.defaultIgnoreMenuNodes = new List<RadialMenuNode>();
            if (node.defaultIgnoreNodeKeys == null) node.defaultIgnoreNodeKeys = new List<string>();
            if (node.defaultIgnoreExtraObjects == null) node.defaultIgnoreExtraObjects = new List<GameObject>();

            node.defaultIgnoreMenuNodes.RemoveAll(n => n == null);
            if (rootMenu != null && node.defaultIgnoreMenuNodes.Count == 0 && node.defaultIgnoreNodeKeys.Count > 0)
            {
                foreach (var k in node.defaultIgnoreNodeKeys)
                {
                    var resolved = ResolveNodeFromLookupKey(rootMenu, k);
                    if (resolved != null && resolved != node && !node.defaultIgnoreMenuNodes.Contains(resolved))
                        node.defaultIgnoreMenuNodes.Add(resolved);
                }
            }
        }

        public static void SyncTurnOffKeys(RadialMenuNode rootMenu, RadialMenuNode node)
        {
            if (node == null) return;
            if (node.turnOffWhenActiveMenuNodes == null) node.turnOffWhenActiveMenuNodes = new List<RadialMenuNode>();
            if (node.turnOffWhenActiveNodeKeys == null) node.turnOffWhenActiveNodeKeys = new List<string>();

            if (rootMenu == null) return;
            node.turnOffWhenActiveMenuNodes.RemoveAll(n => n == null);
            var keys = new List<string>();
            foreach (var n in node.turnOffWhenActiveMenuNodes)
            {
                string k = BuildNodeLookupKey(rootMenu, n);
                if (!string.IsNullOrEmpty(k) && !keys.Contains(k)) keys.Add(k);
            }
            node.turnOffWhenActiveNodeKeys = keys;
        }

        public static void EnsureTurnOffNodesHydrated(RadialMenuNode rootMenu, RadialMenuNode node)
        {
            if (node == null) return;
            if (node.turnOffWhenActiveMenuNodes == null) node.turnOffWhenActiveMenuNodes = new List<RadialMenuNode>();
            if (node.turnOffWhenActiveNodeKeys == null) node.turnOffWhenActiveNodeKeys = new List<string>();

            node.turnOffWhenActiveMenuNodes.RemoveAll(n => n == null);
            if (rootMenu != null && node.turnOffWhenActiveMenuNodes.Count == 0 && node.turnOffWhenActiveNodeKeys.Count > 0)
            {
                foreach (var k in node.turnOffWhenActiveNodeKeys)
                {
                    var resolved = ResolveNodeFromLookupKey(rootMenu, k);
                    if (resolved != null && resolved != node && !node.turnOffWhenActiveMenuNodes.Contains(resolved))
                        node.turnOffWhenActiveMenuNodes.Add(resolved);
                }
            }
        }

        public static void SyncEnableWhileActiveKeys(RadialMenuNode rootMenu, RadialMenuNode node)
        {
            if (node == null) return;
            if (node.enableWhileActiveMenuNodes == null) node.enableWhileActiveMenuNodes = new List<RadialMenuNode>();
            if (node.enableWhileActiveNodeKeys == null) node.enableWhileActiveNodeKeys = new List<string>();
            if (node.enableWhileActiveExtraObjects == null) node.enableWhileActiveExtraObjects = new List<GameObject>();

            if (rootMenu == null) return;
            node.enableWhileActiveMenuNodes.RemoveAll(n => n == null);
            var keys = new List<string>();
            foreach (var n in node.enableWhileActiveMenuNodes)
            {
                string k = BuildNodeLookupKey(rootMenu, n);
                if (!string.IsNullOrEmpty(k) && !keys.Contains(k)) keys.Add(k);
            }
            node.enableWhileActiveNodeKeys = keys;
        }

        public static void EnsureEnableWhileActiveNodesHydrated(RadialMenuNode rootMenu, RadialMenuNode node)
        {
            if (node == null) return;
            if (node.enableWhileActiveMenuNodes == null) node.enableWhileActiveMenuNodes = new List<RadialMenuNode>();
            if (node.enableWhileActiveNodeKeys == null) node.enableWhileActiveNodeKeys = new List<string>();
            if (node.enableWhileActiveExtraObjects == null) node.enableWhileActiveExtraObjects = new List<GameObject>();

            node.enableWhileActiveMenuNodes.RemoveAll(n => n == null);
            if (rootMenu != null && node.enableWhileActiveMenuNodes.Count == 0 && node.enableWhileActiveNodeKeys.Count > 0)
            {
                foreach (var k in node.enableWhileActiveNodeKeys)
                {
                    var resolved = ResolveNodeFromLookupKey(rootMenu, k);
                    if (resolved != null && resolved != node && !node.enableWhileActiveMenuNodes.Contains(resolved))
                        node.enableWhileActiveMenuNodes.Add(resolved);
                }
            }
        }

        internal static void CollectEnableWhileActiveTargets(
            RadialMenuNode rootMenu,
            RadialMenuNode srcNode,
            List<RadialMenuNode> outLeafNodes,
            List<GameObject> outRawExtraObjects)
        {
            if (outLeafNodes != null) outLeafNodes.Clear();
            if (outRawExtraObjects != null) outRawExtraObjects.Clear();
            if (srcNode == null) return;
            EnsureEnableWhileActiveNodesHydrated(rootMenu, srcNode);

            var visited = new HashSet<RadialMenuNode>();
            void Expand(RadialMenuNode n)
            {
                if (n == null || n == srcNode || n.slotKind == RadialSlotKind.Empty || !visited.Add(n)) return;
                if (n.IsFolder)
                {
                    if (n.children != null)
                        foreach (var ch in n.children) Expand(ch);
                    return;
                }
                if (outLeafNodes != null && !outLeafNodes.Contains(n))
                    outLeafNodes.Add(n);
            }

            if (srcNode.enableWhileActiveMenuNodes != null)
                foreach (var n in srcNode.enableWhileActiveMenuNodes) Expand(n);

            if (outRawExtraObjects != null && srcNode.enableWhileActiveExtraObjects != null)
            {
                foreach (var go in srcNode.enableWhileActiveExtraObjects)
                {
                    if (go == null) continue;
                    if (srcNode.targetObjects != null && srcNode.targetObjects.Contains(go)) continue;
                    if (!outRawExtraObjects.Contains(go)) outRawExtraObjects.Add(go);
                }
            }
        }

        private static List<(string paramName, AnimatorControllerParameterType paramType)> CollectTurnOffTargetParams(
            RadialMenuNode rootMenu,
            RadialMenuNode srcNode,
            string selfParam,
            List<RadialParamDebugInfo> existingAvatarParams)
        {
            var result = new List<(string paramName, AnimatorControllerParameterType paramType)>();
            if (srcNode == null) return result;
            EnsureTurnOffNodesHydrated(rootMenu, srcNode);

            var visitedNodes = new HashSet<RadialMenuNode>();
            var addedParams = new HashSet<string>(StringComparer.Ordinal);

            AnimatorControllerParameterType ResolveNodeParamType(RadialMenuNode lf, string pName)
            {
                if (lf.slotKind == RadialSlotKind.BlendShapeSlider)
                    return lf.radialControlMode == RadialBlendShapeControlMode.ToggleButton
                        ? AnimatorControllerParameterType.Bool
                        : AnimatorControllerParameterType.Float;
                if (!string.IsNullOrEmpty(lf.outfitGroupParamName))
                    return AnimatorControllerParameterType.Int;
                if (lf.slotKind == RadialSlotKind.ItemOrOutfit && lf.HasMaterialVariants)
                    return AnimatorControllerParameterType.Float;
                if (lf.slotKind == RadialSlotKind.ExistingVrcControl)
                {
                    var info = existingAvatarParams?.FirstOrDefault(p => string.Equals(p.name, pName, StringComparison.Ordinal));
                    if (info != null)
                    {
                        if (info.valueType == "Int") return AnimatorControllerParameterType.Int;
                        if (info.valueType == "Float") return AnimatorControllerParameterType.Float;
                        return AnimatorControllerParameterType.Bool;
                    }
                    return lf.nativeControlType == 203 ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool;
                }
                return AnimatorControllerParameterType.Bool;
            }

            void AddNodeRecursive(RadialMenuNode n)
            {
                if (n == null || n == srcNode || !visitedNodes.Add(n)) return;
                if (n.IsFolder)
                {
                    if (n.children != null)
                        foreach (var ch in n.children)
                            if (ch != null && ch.slotKind != RadialSlotKind.Empty) AddNodeRecursive(ch);
                    return;
                }
                string p = n.ActiveParameterName;
                if (string.IsNullOrEmpty(p) || string.Equals(p, selfParam, StringComparison.Ordinal)) return;
                if (addedParams.Add(p))
                    result.Add((p, ResolveNodeParamType(n, p)));
            }

            if (srcNode.turnOffWhenActiveMenuNodes != null)
                foreach (var n in srcNode.turnOffWhenActiveMenuNodes) AddNodeRecursive(n);

            if (srcNode.turnOffWhenActiveNodeKeys != null)
            {
                foreach (var k in srcNode.turnOffWhenActiveNodeKeys)
                {
                    if (string.IsNullOrEmpty(k) || !k.StartsWith("I|", StringComparison.Ordinal)) continue;
                    string[] parts = k.Split(new[] { '|' }, 5);
                    if (parts.Length < 3) continue;
                    string kp = parts[2];
                    if (string.IsNullOrEmpty(kp) || string.Equals(kp, selfParam, StringComparison.Ordinal)) continue;
                    if (addedParams.Add(kp))
                        result.Add((kp, AnimatorControllerParameterType.Bool));
                }
            }

            return result;
        }

        internal static void CollectIgnoredFallbackTargets(
            RadialMenuNode rootMenu,
            RadialMenuNode fbNode,
            HashSet<RadialMenuNode> ignoredNodes,
            HashSet<string> ignoredParams,
            HashSet<GameObject> ignoredObjects)
        {
            if (fbNode == null) return;
            EnsureDefaultIgnoreNodesHydrated(rootMenu, fbNode);

            void AddExpandedNode(RadialMenuNode n)
            {
                if (n == null || n == fbNode || !ignoredNodes.Add(n)) return;
                if (n.IsFolder)
                {
                    if (n.children != null)
                        foreach (var ch in n.children)
                            if (ch != null && ch.slotKind != RadialSlotKind.Empty) AddExpandedNode(ch);
                    return;
                }
                if (!string.IsNullOrEmpty(n.ActiveParameterName)) ignoredParams.Add(n.ActiveParameterName);
                if (!string.IsNullOrEmpty(n.nativeParamName)) ignoredParams.Add(n.nativeParamName);
                if (!string.IsNullOrEmpty(n.nativeSubParamName)) ignoredParams.Add(n.nativeSubParamName);
                if (!string.IsNullOrEmpty(n.outfitGroupParamName)) ignoredParams.Add(n.outfitGroupParamName);
                if (n.targetObjects != null)
                    foreach (var go in n.targetObjects) if (go != null) ignoredObjects.Add(go);
                if (n.nativeLinkedObjects != null)
                    foreach (var go in n.nativeLinkedObjects) if (go != null) ignoredObjects.Add(go);
            }

            if (fbNode.defaultIgnoreMenuNodes != null)
                foreach (var n in fbNode.defaultIgnoreMenuNodes) AddExpandedNode(n);

            if (fbNode.defaultIgnoreNodeKeys != null)
            {
                foreach (var k in fbNode.defaultIgnoreNodeKeys)
                {
                    if (string.IsNullOrEmpty(k) || !k.StartsWith("I|", StringComparison.Ordinal)) continue;
                    string[] parts = k.Split(new[] { '|' }, 5);
                    if (parts.Length >= 3 && !string.IsNullOrEmpty(parts[2]))
                        ignoredParams.Add(parts[2]);
                }
            }

            if (fbNode.defaultIgnoreExtraObjects != null)
                foreach (var go in fbNode.defaultIgnoreExtraObjects)
                    if (go != null) ignoredObjects.Add(go);
        }

        private static List<(string paramName, AnimatorControllerParameterType paramType)> CollectNonIgnoredFallbackSiblings(
            RadialMenuNode folder,
            RadialMenuNode fbNode,
            string fbParam,
            List<(RadialMenuNode node, RadialMenuNode parentFolder)> newItems,
            RadialMenuNode rootMenu)
        {
            var result = new List<(string paramName, AnimatorControllerParameterType paramType)>();
            if (folder == null || fbNode == null || newItems == null) return result;

            var ignoredNodes = new HashSet<RadialMenuNode>();
            var ignoredParams = new HashSet<string>(StringComparer.Ordinal);
            var ignoredObjects = new HashSet<GameObject>();
            CollectIgnoredFallbackTargets(rootMenu, fbNode, ignoredNodes, ignoredParams, ignoredObjects);

            var seenSibs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in newItems)
            {
                if (entry.parentFolder != folder || entry.node == null || entry.node == fbNode) continue;
                var sib = entry.node;
                string sp = sib.ActiveParameterName;
                var spType = !string.IsNullOrEmpty(sib.outfitGroupParamName)
                    ? AnimatorControllerParameterType.Int
                    : (sib.HasMaterialVariants ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool);
                if (string.IsNullOrEmpty(sp) || sp == fbParam) continue;
                if (ignoredNodes.Contains(sib) || ignoredParams.Contains(sp)) continue;
                if (sib.targetObjects != null && sib.targetObjects.Any(g => g != null && ignoredObjects.Contains(g))) continue;

                if (seenSibs.Add(sp))
                    result.Add((sp, spType));
            }
            return result;
        }

        private static void AssignUniqueStudioParameterNames(RadialMenuNode rootMenu)
        {
            if (rootMenu == null) return;
            var usedParams = new HashSet<string>(StringComparer.Ordinal);

            void CollectExistingNativeParams(RadialMenuNode folder)
            {
                if (folder?.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ExistingVrcControl)
                    {
                        if (!string.IsNullOrEmpty(c.nativeSubParamName)) usedParams.Add(c.nativeSubParamName);
                        if (!string.IsNullOrEmpty(c.nativeParamName)) usedParams.Add(c.nativeParamName);
                    }
                    if (c.IsFolder) CollectExistingNativeParams(c);
                }
            }
            CollectExistingNativeParams(rootMenu);

            void AssignRecursive(RadialMenuNode folder)
            {
                if (folder?.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ItemOrOutfit || c.slotKind == RadialSlotKind.BlendShapeSlider)
                    {
                        if (!string.IsNullOrEmpty(c.outfitGroupParamName) &&
                            c.outfitGroupParamName.StartsWith("RadialOutfit_", StringComparison.Ordinal))
                        {
                            c.resolvedParamName = string.Empty;
                        }
                        else
                        {
                            bool isStudioItemOrBs = (c.slotKind == RadialSlotKind.BlendShapeSlider && c.radialBlendShapeRenderer != null && !string.IsNullOrEmpty(c.radialBlendShapeName))
                                || (c.slotKind == RadialSlotKind.ItemOrOutfit && (c.targetObjects.Any(g => g != null) || c.customOnClip != null || c.blendShapeRules.Count > 0));
                            if (isStudioItemOrBs)
                            {
                                string prevOutfitGroup = c.outfitGroupParamName;
                                c.outfitGroupParamName = string.Empty;
                                c.resolvedParamName = string.Empty;
                                string baseParam = c.ActiveParameterName;
                                c.outfitGroupParamName = prevOutfitGroup;

                                if (usedParams.Add(baseParam))
                                {
                                    c.resolvedParamName = baseParam;
                                }
                                else
                                {
                                    int suffix = 2;
                                    string cand = $"{baseParam}_{suffix}";
                                    while (!usedParams.Add(cand))
                                    {
                                        suffix++;
                                        cand = $"{baseParam}_{suffix}";
                                    }
                                    c.resolvedParamName = cand;
                                }
                            }
                        }
                    }
                    if (c.IsFolder) AssignRecursive(c);
                }
            }
            AssignRecursive(rootMenu);
        }

        private static void CollectBuildTargetsRecursive(
            RadialMenuNode folder,
            List<(RadialMenuNode, RadialMenuNode)> newItems,
            List<(RadialMenuNode, List<RadialMenuNode>)> outfitFolders,
            List<(RadialMenuNode, RadialMenuNode)> newSliders,
            List<RadialMenuNode> existingBsOverrides,
            Func<RadialMenuNode, List<GameObject>> resolveHiddenObjectsFunc,
            RadialMenuNode rootMenu,
            HashSet<RadialMenuNode> outfitFolderFloatNodes = null)
        {
            if (folder == null || folder.children == null) return;

            if (folder.folderMode == RadialFolderMode.Outfits)
            {
                var fbInOutfit = folder.children.FirstOrDefault(c =>
                    c != null && c.slotKind == RadialSlotKind.ItemOrOutfit && c.isDefaultFallbackInFolder);
                var ignoredNodes = new HashSet<RadialMenuNode>();
                var ignoredParams = new HashSet<string>(StringComparer.Ordinal);
                var ignoredObjects = new HashSet<GameObject>();
                if (fbInOutfit != null)
                    CollectIgnoredFallbackTargets(rootMenu ?? folder, fbInOutfit, ignoredNodes, ignoredParams, ignoredObjects);

                var enabledBySiblingInOutfit = new HashSet<RadialMenuNode>();
                foreach (var src in folder.children)
                {
                    if (src == null || src.slotKind != RadialSlotKind.ItemOrOutfit) continue;
                    var enLeaves = new List<RadialMenuNode>();
                    CollectEnableWhileActiveTargets(rootMenu ?? folder, src, enLeaves, null);
                    foreach (var lf in enLeaves)
                    {
                        if (lf != null && lf != src && lf != fbInOutfit && folder.children.Contains(lf))
                            enabledBySiblingInOutfit.Add(lf);
                    }
                }

                var outfits = new List<RadialMenuNode>();
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ItemOrOutfit && (c.targetObjects.Any(g => g != null) || c.customOnClip != null || c.blendShapeRules.Count > 0))
                    {
                        bool isIgnoredFromOutfits = fbInOutfit != null && c != fbInOutfit &&
                            (ignoredNodes.Contains(c) ||
                             (!string.IsNullOrEmpty(c.ActiveParameterName) && ignoredParams.Contains(c.ActiveParameterName)) ||
                             (c.targetObjects != null && c.targetObjects.Any(g => g != null && ignoredObjects.Contains(g))));
                        bool isPromotedEnableTarget = enabledBySiblingInOutfit.Contains(c);
                        if (isIgnoredFromOutfits || c.HasMaterialVariants || isPromotedEnableTarget)
                        {
                            c.outfitGroupParamName = string.Empty;
                            c.outfitGroupValue = 0;
                            if (!isIgnoredFromOutfits && (c.HasMaterialVariants || isPromotedEnableTarget))
                                outfitFolderFloatNodes?.Add(c);
                            newItems.Add((c, folder));
                        }
                        else
                        {
                            outfits.Add(c);
                        }
                    }
                    else if (c.slotKind == RadialSlotKind.BlendShapeSlider && c.radialBlendShapeRenderer != null && !string.IsNullOrEmpty(c.radialBlendShapeName))
                        newSliders.Add((c, folder));
                    else if (ExistingControlHasStudioEdits(c, resolveHiddenObjectsFunc))
                        existingBsOverrides.Add(c);
                    else if (c.IsFolder)
                        CollectBuildTargetsRecursive(c, newItems, outfitFolders, newSliders, existingBsOverrides, resolveHiddenObjectsFunc, rootMenu, outfitFolderFloatNodes);
                }
                if (outfits.Count > 0)
                    outfitFolders.Add((folder, outfits));
                return;
            }

            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (c.slotKind == RadialSlotKind.ItemOrOutfit && (c.targetObjects.Any(g => g != null) || c.customOnClip != null || c.blendShapeRules.Count > 0))
                    newItems.Add((c, folder));
                else if (c.slotKind == RadialSlotKind.BlendShapeSlider && c.radialBlendShapeRenderer != null && !string.IsNullOrEmpty(c.radialBlendShapeName))
                    newSliders.Add((c, folder));
                else if (ExistingControlHasStudioEdits(c, resolveHiddenObjectsFunc))
                    existingBsOverrides.Add(c);
                else if (c.IsFolder)
                    CollectBuildTargetsRecursive(c, newItems, outfitFolders, newSliders, existingBsOverrides, resolveHiddenObjectsFunc, rootMenu, outfitFolderFloatNodes);
            }
        }


        // ==========================================================================================
        // СОХРАНЕНИЕ И ВОССТАНОВЛЕНИЕ ПРОЕКТА СТУДИИ (ЧТОБЫ ВСЕ СОЗДАННЫЕ ВЕЩИ/НАРЯДЫ ОСТАВАЛИСЬ РЕДАКТИРУЕМЫМИ!)
        // ==========================================================================================
        private static string GetAssetGuid(UnityEngine.Object obj)
        {
            if (obj == null) return string.Empty;
            string path = AssetDatabase.GetAssetPath(obj);
            return string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path);
        }

        private static T LoadAssetByGuid<T>(string guid) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(guid)) return null;
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static string GetRelPath(GameObject avatarRoot, GameObject target)
        {
            if (avatarRoot == null || target == null || !target.transform.IsChildOf(avatarRoot.transform)) return string.Empty;
            return AnimationUtility.CalculateTransformPath(target.transform, avatarRoot.transform);
        }

        private static GameObject ResolveRelPath(GameObject avatarRoot, string relPath)
        {
            if (avatarRoot == null || string.IsNullOrEmpty(relPath)) return null;
            var tr = avatarRoot.transform.Find(relPath);
            return tr != null ? tr.gameObject : null;
        }

        public static void SaveProjectManifest(
            GameObject avatarRoot,
            string avFolder,
            RadialMenuNode rootMenu,
            Func<RadialMenuNode, List<GameObject>> resolveHiddenObjectsFunc)
        {
            if (avatarRoot == null || rootMenu == null || string.IsNullOrEmpty(avFolder)) return;
            var manifest = new RadialStudioProjectManifest { builderRevision = CurrentBuilderRevision };

            void Walk(RadialMenuNode folder)
            {
                if (folder == null) return;
                string folderGuid = GetAssetGuid(folder.folderMenuAsset);
                if (folder != rootMenu && (folder.slotKind == RadialSlotKind.SubMenu || folder.folderMode == RadialFolderMode.Outfits) && !string.IsNullOrEmpty(folderGuid))
                {
                    manifest.folders.Add(new RadialSavedFolderRecord
                    {
                        menuAssetGuid = folderGuid,
                        title = folder.title,
                        folderMode = (int)folder.folderMode,
                        transitionMode = (int)folder.transitionMode,
                        dissolveTier = (int)folder.dissolveTier,
                        dissolvePresetId = folder.dissolvePresetId ?? "builtin:fire_ash",
                        dissolveEnableParticles = folder.dissolveEnableParticles,
                        dissolveEnableLaser = folder.dissolveEnableLaser,
                        dissolveSeamOffset = folder.dissolveSeamOffset
                    });
                }

                if (folder.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.slotKind == RadialSlotKind.ItemOrOutfit || c.slotKind == RadialSlotKind.BlendShapeSlider || ExistingControlHasStudioEdits(c, resolveHiddenObjectsFunc))
                    {
                        var rec = new RadialSavedItemRecord
                        {
                            parentMenuAssetGuid = folderGuid,
                            paramName = c.ActiveParameterName,
                            controlValue = c.slotKind == RadialSlotKind.ExistingVrcControl ? c.nativeControlValue : (!string.IsNullOrEmpty(c.outfitGroupParamName) ? c.outfitGroupValue : 1f),
                            slotKind = (int)c.slotKind,
                            title = c.title,
                            defaultActiveAtSpawn = c.defaultActiveAtSpawn,
                            isDefaultFallbackInFolder = c.isDefaultFallbackInFolder,
                            transitionMode = (int)c.transitionMode,
                            dissolveTier = (int)c.dissolveTier,
                            dissolvePresetId = c.dissolvePresetId ?? "builtin:fire_ash",
                            inverseCondition = c.inverseCondition,
                            dissolveEnableParticles = c.dissolveEnableParticles,
                            dissolveEnableLaser = c.dissolveEnableLaser,
                            dissolveSeamOffset = c.dissolveSeamOffset,
                            customOnClipGuid = GetAssetGuid(c.customOnClip),
                            customOffClipGuid = GetAssetGuid(c.customOffClip),
                            radialControlMode = (int)c.radialControlMode,
                            radialRendererPath = c.radialBlendShapeRenderer != null ? GetRelPath(avatarRoot, c.radialBlendShapeRenderer.gameObject) : string.Empty,
                            radialBlendShapeName = c.radialBlendShapeName ?? string.Empty,
                            radialMinValue = c.radialMinValue,
                            radialMaxValue = c.radialMaxValue,
                            radialDefault01 = c.radialDefault01,
                            enablePhysBoneTrigger = c.enablePhysBoneTrigger,
                            physBoneObjectPath = GetRelPath(avatarRoot, c.physBoneTargetObject),
                            physBoneParameter = c.physBoneParameter ?? string.Empty,
                            outfitGroupParamName = c.outfitGroupParamName ?? string.Empty,
                            outfitGroupValue = c.outfitGroupValue,
                            materialSwapMenuName = c.materialSwapMenuName ?? string.Empty
                        };

                        if (c.baseMaterialSnapshot != null)
                        {
                            foreach (var be in c.baseMaterialSnapshot)
                            {
                                if (be == null || string.IsNullOrEmpty(be.rendererPath)) continue;
                                Material m = ResolveValidMaterial(be.material, be.materialGuid);
                                string mGuid = !string.IsNullOrEmpty(GetAssetGuid(m)) ? GetAssetGuid(m) : (be.materialGuid ?? string.Empty);
                                rec.baseMaterialSnapshot.Add(new RadialMaterialSlotEntry
                                {
                                    rendererPath = be.rendererPath,
                                    rendererTypeName = be.rendererTypeName,
                                    slotIndex = be.slotIndex,
                                    material = null,
                                    materialGuid = mGuid
                                });
                            }
                        }

                        if (c.materialVariants != null)
                        {
                            foreach (var mv in c.materialVariants)
                            {
                                if (mv == null) continue;
                                var savedVar = new RadialMaterialVariant { name = mv.name ?? "Variant" };
                                if (mv.entries != null)
                                {
                                    foreach (var ve in mv.entries)
                                    {
                                        if (ve == null || string.IsNullOrEmpty(ve.rendererPath)) continue;
                                        Material m = ResolveValidMaterial(ve.material, ve.materialGuid);
                                        string mGuid = !string.IsNullOrEmpty(GetAssetGuid(m)) ? GetAssetGuid(m) : (ve.materialGuid ?? string.Empty);
                                        savedVar.entries.Add(new RadialMaterialSlotEntry
                                        {
                                            rendererPath = ve.rendererPath,
                                            rendererTypeName = ve.rendererTypeName,
                                            slotIndex = ve.slotIndex,
                                            material = null,
                                            materialGuid = mGuid
                                        });
                                    }
                                }
                                rec.materialVariants.Add(savedVar);
                            }
                        }

                        if (c.targetObjects != null)
                        {
                            c.SyncTargetObjectStatesLength();
                            var seenObjPaths = new HashSet<string>(StringComparer.Ordinal);
                            for (int oi = 0; oi < c.targetObjects.Count; oi++)
                            {
                                var go = c.targetObjects[oi];
                                if (go == null) continue;
                                string rp = GetRelPath(avatarRoot, go);
                                if (!string.IsNullOrEmpty(rp) && seenObjPaths.Add(rp))
                                {
                                    rec.targetObjectPaths.Add(rp);
                                    rec.targetObjectStates.Add(oi < c.targetObjectStates.Count ? c.targetObjectStates[oi] : true);
                                }
                            }
                        }

                        var hideObjs = resolveHiddenObjectsFunc != null ? resolveHiddenObjectsFunc(c) : c.hideWhileActiveExtraObjects;
                        if (hideObjs != null)
                        {
                            foreach (var go in hideObjs.Where(g => g != null).Distinct())
                            {
                                string rp = GetRelPath(avatarRoot, go);
                                if (!string.IsNullOrEmpty(rp) && !rec.hideWhileActiveObjectPaths.Contains(rp))
                                    rec.hideWhileActiveObjectPaths.Add(rp);
                            }
                        }

                        EnsureDefaultIgnoreNodesHydrated(rootMenu, c);
                        SyncDefaultIgnoreKeys(rootMenu, c);
                        if (c.defaultIgnoreNodeKeys != null)
                        {
                            foreach (var dk in c.defaultIgnoreNodeKeys)
                                if (!string.IsNullOrEmpty(dk) && !rec.defaultIgnoreNodeKeys.Contains(dk))
                                    rec.defaultIgnoreNodeKeys.Add(dk);
                        }
                        if (c.defaultIgnoreExtraObjects != null)
                        {
                            foreach (var go in c.defaultIgnoreExtraObjects.Where(g => g != null).Distinct())
                            {
                                string rp = GetRelPath(avatarRoot, go);
                                if (!string.IsNullOrEmpty(rp) && !rec.defaultIgnoreObjectPaths.Contains(rp))
                                    rec.defaultIgnoreObjectPaths.Add(rp);
                            }
                        }

                        EnsureTurnOffNodesHydrated(rootMenu, c);
                        SyncTurnOffKeys(rootMenu, c);
                        if (c.turnOffWhenActiveNodeKeys != null)
                        {
                            foreach (var tk in c.turnOffWhenActiveNodeKeys)
                                if (!string.IsNullOrEmpty(tk) && !rec.turnOffWhenActiveNodeKeys.Contains(tk))
                                    rec.turnOffWhenActiveNodeKeys.Add(tk);
                        }

                        EnsureEnableWhileActiveNodesHydrated(rootMenu, c);
                        SyncEnableWhileActiveKeys(rootMenu, c);
                        if (c.enableWhileActiveNodeKeys != null)
                        {
                            foreach (var ek in c.enableWhileActiveNodeKeys)
                                if (!string.IsNullOrEmpty(ek) && !rec.enableWhileActiveNodeKeys.Contains(ek))
                                    rec.enableWhileActiveNodeKeys.Add(ek);
                        }
                        if (c.enableWhileActiveExtraObjects != null)
                        {
                            foreach (var go in c.enableWhileActiveExtraObjects.Where(g => g != null).Distinct())
                            {
                                string rp = GetRelPath(avatarRoot, go);
                                if (!string.IsNullOrEmpty(rp) && !rec.enableWhileActiveObjectPaths.Contains(rp))
                                    rec.enableWhileActiveObjectPaths.Add(rp);
                            }
                        }

                        if (c.disabledNativeObjects != null)
                        {
                            foreach (var go in c.disabledNativeObjects.Where(g => g != null).Distinct())
                            {
                                string rp = GetRelPath(avatarRoot, go);
                                if (!string.IsNullOrEmpty(rp) && !rec.disabledNativeObjectPaths.Contains(rp))
                                    rec.disabledNativeObjectPaths.Add(rp);
                            }
                        }

                        if (c.bodyGuardHiddenObjects != null)
                        {
                            foreach (var go in c.bodyGuardHiddenObjects.Where(g => g != null).Distinct())
                            {
                                string rp = GetRelPath(avatarRoot, go);
                                if (!string.IsNullOrEmpty(rp) && !rec.bodyGuardHiddenObjectPaths.Contains(rp))
                                    rec.bodyGuardHiddenObjectPaths.Add(rp);
                            }
                        }

                        if (c.blendShapeRules != null)
                        {
                            foreach (var r in c.blendShapeRules)
                            {
                                if (r == null || string.IsNullOrEmpty(r.blendShapeName)) continue;
                                var smr = r.ResolveRenderer(avatarRoot);
                                string rp = smr != null ? GetRelPath(avatarRoot, smr.gameObject) : r.targetRendererPath;
                                rec.blendShapeRules.Add(new RadialSavedBsRule
                                {
                                    rendererPath = rp ?? string.Empty,
                                    blendShapeName = r.blendShapeName,
                                    valueWhenOn = r.valueWhenOn,
                                    valueWhenOff = r.valueWhenOff
                                });
                            }
                        }

                        manifest.items.Add(rec);
                    }
                    else if (c.IsFolder)
                    {
                        Walk(c);
                    }
                }
            }

            Walk(rootMenu);

            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";
            if (File.Exists(jsonPath))
            {
                try
                {
                    var prev = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath));
                    if (prev?.textureQualityExceptions != null && prev.textureQualityExceptions.Count > 0)
                        manifest.textureQualityExceptions = prev.textureQualityExceptions;
                    if (prev?.slotTexturePresets != null && prev.slotTexturePresets.Count > 0)
                        manifest.slotTexturePresets = prev.slotTexturePresets;
                }
                catch { }
            }
            File.WriteAllText(jsonPath, JsonUtility.ToJson(manifest, true));
        }

        public static List<RadialTextureQualityException> LoadTextureQualityExceptions(GameObject avatarRoot, string outputBaseFolder)
        {
            var result = new List<RadialTextureQualityException>();
            if (avatarRoot == null) return result;
            string avFolder = GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder);
            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";
            if (!File.Exists(jsonPath)) return result;
            try
            {
                var manifest = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath));
                if (manifest?.textureQualityExceptions != null)
                {
                    foreach (var ex in manifest.textureQualityExceptions)
                    {
                        if (ex != null)
                        {
                            result.Add(new RadialTextureQualityException
                            {
                                ownerSlotKey = ex.ownerSlotKey ?? string.Empty,
                                targetObjectPath = ex.targetObjectPath ?? string.Empty,
                                targetAssetGuid = ex.targetAssetGuid ?? string.Empty,
                                displayName = ex.displayName ?? string.Empty,
                                maxSize = ex.maxSize > 0 ? ex.maxSize : 2048,
                                useCrunch = ex.useCrunch
                            });
                        }
                    }
                }
            }
            catch { }
            return result;
        }

        public static void SaveTextureQualityExceptions(GameObject avatarRoot, string outputBaseFolder, List<RadialTextureQualityException> exceptions)
        {
            if (avatarRoot == null) return;
            string avFolder = GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder);
            EnsureAssetFolder(avFolder);
            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";
            RadialStudioProjectManifest manifest = null;
            if (File.Exists(jsonPath))
            {
                try { manifest = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath)); }
                catch { manifest = null; }
            }
            if (manifest == null) manifest = new RadialStudioProjectManifest();
            manifest.textureQualityExceptions = exceptions != null
                ? new List<RadialTextureQualityException>(exceptions.Where(e => e != null))
                : new List<RadialTextureQualityException>();
            try { File.WriteAllText(jsonPath, JsonUtility.ToJson(manifest, true)); }
            catch { }
        }

        public static List<RadialSlotTexturePreset> LoadSlotTexturePresets(GameObject avatarRoot, string outputBaseFolder)
        {
            var result = new List<RadialSlotTexturePreset>();
            if (avatarRoot == null) return result;
            string avFolder = GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder);
            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";
            if (!File.Exists(jsonPath)) return result;
            try
            {
                var manifest = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath));
                if (manifest?.slotTexturePresets != null)
                {
                    foreach (var sp in manifest.slotTexturePresets)
                    {
                        if (sp != null && !string.IsNullOrEmpty(sp.slotKey))
                        {
                            result.Add(new RadialSlotTexturePreset
                            {
                                slotKey = sp.slotKey,
                                maxSize = sp.maxSize > 0 ? sp.maxSize : 1024,
                                useCrunch = sp.useCrunch
                            });
                        }
                    }
                }
            }
            catch { }
            return result;
        }

        public static void SaveSlotTexturePresets(GameObject avatarRoot, string outputBaseFolder, List<RadialSlotTexturePreset> presets)
        {
            if (avatarRoot == null) return;
            string avFolder = GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder);
            EnsureAssetFolder(avFolder);
            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";
            RadialStudioProjectManifest manifest = null;
            if (File.Exists(jsonPath))
            {
                try { manifest = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath)); }
                catch { manifest = null; }
            }
            if (manifest == null) manifest = new RadialStudioProjectManifest();
            manifest.slotTexturePresets = presets != null
                ? new List<RadialSlotTexturePreset>(presets.Where(p => p != null && !string.IsNullOrEmpty(p.slotKey)))
                : new List<RadialSlotTexturePreset>();
            try { File.WriteAllText(jsonPath, JsonUtility.ToJson(manifest, true)); }
            catch { }
        }

        public static string GetAvatarUniqueId(GameObject avatarRoot)
        {
            if (avatarRoot == null) return "00000000";
            try
            {
                var gid = GlobalObjectId.GetGlobalObjectIdSlow(avatarRoot);
                string key = $"{gid.assetGUID}_{gid.targetObjectId}_{gid.targetPrefabId}";
                unchecked
                {
                    uint hash = 2166136261u;
                    for (int i = 0; i < key.Length; i++)
                        hash = (hash ^ key[i]) * 16777619u;
                    return hash.ToString("X8");
                }
            }
            catch
            {
                return ((uint)avatarRoot.GetInstanceID()).ToString("X8");
            }
        }

        public static string GetAvatarOutputFolderPath(GameObject avatarRoot, string outputBaseFolder)
        {
            string baseDir = string.IsNullOrWhiteSpace(outputBaseFolder) ? "Assets/VrcRadialMenuStudio" : outputBaseFolder.Replace('\\', '/').TrimEnd('/');
            string safeAv = avatarRoot != null ? RadialRichTextUtility.SanitizeFileName(avatarRoot.name) : "Avatar";
            string uid = GetAvatarUniqueId(avatarRoot);
            return $"{baseDir}/{safeAv}_{uid}";
        }

        private static bool SubtreeHasStudioWrites(RadialMenuNode folder)
        {
            if (folder == null || folder.children == null) return false;
            foreach (var c in folder.children)
            {
                if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                if (c.slotKind == RadialSlotKind.ItemOrOutfit || c.slotKind == RadialSlotKind.BlendShapeSlider || c.slotKind == RadialSlotKind.SubMenu)
                    return true;
                if (c.IsFolder && SubtreeHasStudioWrites(c))
                    return true;
            }
            return false;
        }

        private static ScriptableObject CloneMenuIntoAvatarFolder(ScriptableObject srcMenu, string avFolder, string menusFolder, Dictionary<ScriptableObject, ScriptableObject> cloneMap)
        {
            if (srcMenu == null) return null;
            if (cloneMap.TryGetValue(srcMenu, out var already)) return already;

            string srcPath = AssetDatabase.GetAssetPath(srcMenu);
            if (!string.IsNullOrEmpty(srcPath) && srcPath.StartsWith(avFolder + "/", StringComparison.OrdinalIgnoreCase))
            {
                cloneMap[srcMenu] = srcMenu;
                return srcMenu;
            }

            string baseName = RadialRichTextUtility.SanitizeFileName(srcMenu.name);
            string dstPath = $"{menusFolder}/{baseName}_Isolated.asset";
            var existing = AssetDatabase.LoadAssetAtPath<ScriptableObject>(dstPath);
            ScriptableObject cloned;
            if (existing != null)
            {
                EditorUtility.CopySerialized(srcMenu, existing);
                cloned = existing;
            }
            else
            {
                cloned = ScriptableObject.Instantiate(srcMenu);
                cloned.name = baseName + "_Isolated";
                AssetDatabase.CreateAsset(cloned, dstPath);
            }
            EditorUtility.SetDirty(cloned);
            cloneMap[srcMenu] = cloned;
            return cloned;
        }

        private static void EnsureAvatarIsolatedMenus(GameObject avatarRoot, RadialMenuNode rootMenu, string avFolder, string menusFolder)
        {
            if (avatarRoot == null || rootMenu == null) return;
            if (!SubtreeHasStudioWrites(rootMenu)) return;

            var cloneMap = new Dictionary<ScriptableObject, ScriptableObject>();

            void CloneNeededRecursive(RadialMenuNode folder, ScriptableObject parentClonedMenu)
            {
                if (folder == null) return;
                bool isExternalAddonFolder = folder != rootMenu
                    && folder.slotKind == RadialSlotKind.ExistingVrcControl
                    && (string.Equals(folder.nativeSourceTag, "VRCFury", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(folder.nativeSourceTag, "ModularAvatar", StringComparison.OrdinalIgnoreCase));

                bool needHere = !isExternalAddonFolder && SubtreeHasStudioWrites(folder);
                ScriptableObject curMenu = folder.folderMenuAsset;
                if (needHere && curMenu != null)
                {
                    ScriptableObject isolated = CloneMenuIntoAvatarFolder(curMenu, avFolder, menusFolder, cloneMap);
                    if (isolated != null && isolated != curMenu)
                    {
                        folder.folderMenuAsset = isolated;
                        if (folder.nativeSubMenuAsset == curMenu)
                            folder.nativeSubMenuAsset = isolated;

                        // Перенаправляем ссылку в родительском клонированном меню на изолированный подменю-ассет
                        if (parentClonedMenu != null)
                        {
                            var soParent = new SerializedObject(parentClonedMenu);
                            var ctrls = soParent.FindProperty("controls");
                            if (ctrls != null && ctrls.isArray)
                            {
                                bool updated = false;
                                for (int i = 0; i < ctrls.arraySize; i++)
                                {
                                    var subP = ctrls.GetArrayElementAtIndex(i).FindPropertyRelative("subMenu");
                                    if (subP != null && subP.objectReferenceValue == curMenu)
                                    {
                                        subP.objectReferenceValue = isolated;
                                        updated = true;
                                    }
                                }
                                if (updated)
                                {
                                    soParent.ApplyModifiedPropertiesWithoutUndo();
                                    EditorUtility.SetDirty(parentClonedMenu);
                                }
                            }
                        }

                        if (folder.children != null)
                        {
                            foreach (var ch in folder.children)
                            {
                                if (ch != null && ch.nativeSourceMenuAsset == curMenu)
                                    ch.nativeSourceMenuAsset = isolated;
                            }
                        }
                        curMenu = isolated;
                    }
                }

                if (folder.children != null)
                {
                    foreach (var ch in folder.children)
                    {
                        if (ch != null && ch.IsFolder)
                            CloneNeededRecursive(ch, curMenu);
                    }
                }
            }

            CloneNeededRecursive(rootMenu, null);

            if (rootMenu.folderMenuAsset != null)
            {
                Component desc = null;
                foreach (var c in avatarRoot.GetComponents<Component>())
                {
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") { desc = c; break; }
                }
                if (desc != null)
                {
                    var soDesc = new SerializedObject(desc);
                    var menuProp = soDesc.FindProperty("expressionsMenu");
                    if (menuProp != null && menuProp.objectReferenceValue != rootMenu.folderMenuAsset)
                    {
                        Undo.RecordObject(desc, "Assign Isolated Avatar Expressions Menu");
                        menuProp.objectReferenceValue = rootMenu.folderMenuAsset;
                        soDesc.ApplyModifiedProperties();
                        PrefabUtility.RecordPrefabInstancePropertyModifications(desc);
                        EditorUtility.SetDirty(desc);
                        if (avatarRoot.scene.IsValid())
                            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatarRoot.scene);
                    }
                }
            }
        }

        public static void HydrateStudioNodesFromManifestAndFx(GameObject avatarRoot, string outputBaseFolder, RadialMenuNode rootMenu)
        {
            if (avatarRoot == null || rootMenu == null) return;
            string avFolder = GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder);
            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";

            RadialStudioProjectManifest manifest = null;
            if (File.Exists(jsonPath))
            {
                try { manifest = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath)); }
                catch { manifest = null; }
            }

            var studioFx = AssetDatabase.LoadAssetAtPath<AnimatorController>($"{avFolder}/VrcRadialStudio_FX.controller");
            var matchedRecords = new HashSet<RadialSavedItemRecord>();

            void ApplySavedItemRecordToNode(RadialMenuNode c, RadialSavedItemRecord matched, bool markSaved, ref bool hasAnyOutfitChild)
            {
                c.slotKind = (RadialSlotKind)matched.slotKind;
                c.isExistingVrc = c.slotKind == RadialSlotKind.ExistingVrcControl;
                c.isSaved = markSaved;
                if (!c.isExistingVrc && !string.IsNullOrEmpty(matched.paramName) &&
                    !matched.paramName.StartsWith("RadialOutfit_", StringComparison.Ordinal) &&
                    !matched.paramName.StartsWith("RadialPool_", StringComparison.Ordinal))
                {
                    c.resolvedParamName = matched.paramName;
                }
                c.defaultActiveAtSpawn = matched.defaultActiveAtSpawn;
                c.isDefaultFallbackInFolder = matched.isDefaultFallbackInFolder;
                c.transitionMode = (RadialTransitionMode)matched.transitionMode;
                c.dissolvePresetId = string.IsNullOrEmpty(matched.dissolvePresetId) ? "builtin:fire_ash" : matched.dissolvePresetId;
                if (matched.dissolveTier != 0)
                    c.dissolveTier = (RadialDissolveTier)matched.dissolveTier;
                else if (c.transitionMode == RadialTransitionMode.Dissolve)
                    c.dissolveTier = (string.IsNullOrEmpty(matched.dissolvePresetId) || string.Equals(matched.dissolvePresetId, "builtin:lite_white", StringComparison.OrdinalIgnoreCase))
                        ? RadialDissolveTier.Lite
                        : RadialDissolveTier.Full;
                c.dissolveEnableParticles = matched.dissolveEnableParticles;
                c.dissolveEnableLaser = matched.dissolveEnableLaser;
                c.dissolveSeamOffset = matched.dissolveSeamOffset;
                c.inverseCondition = matched.inverseCondition;
                c.outfitGroupParamName = matched.outfitGroupParamName ?? string.Empty;
                c.outfitGroupValue = matched.outfitGroupValue;
                c.customOnClip = LoadAssetByGuid<AnimationClip>(matched.customOnClipGuid);
                c.customOffClip = LoadAssetByGuid<AnimationClip>(matched.customOffClipGuid);

                c.targetObjects = new List<GameObject>();
                c.targetObjectStates = new List<bool>();
                if (matched.targetObjectPaths != null)
                {
                    for (int oi = 0; oi < matched.targetObjectPaths.Count; oi++)
                    {
                        var go = ResolveRelPath(avatarRoot, matched.targetObjectPaths[oi]);
                        if (go != null && !c.targetObjects.Contains(go))
                        {
                            c.targetObjects.Add(go);
                            bool st = (matched.targetObjectStates != null && oi < matched.targetObjectStates.Count)
                                ? matched.targetObjectStates[oi]
                                : true;
                            c.targetObjectStates.Add(st);
                        }
                    }
                }

                c.hideWhileActiveExtraObjects = new List<GameObject>();
                if (matched.hideWhileActiveObjectPaths != null)
                {
                    foreach (var rp in matched.hideWhileActiveObjectPaths)
                    {
                        var go = ResolveRelPath(avatarRoot, rp);
                        if (go != null && !c.hideWhileActiveExtraObjects.Contains(go)) c.hideWhileActiveExtraObjects.Add(go);
                    }
                }

                c.defaultIgnoreMenuNodes = new List<RadialMenuNode>();
                c.defaultIgnoreNodeKeys = matched.defaultIgnoreNodeKeys != null
                    ? new List<string>(matched.defaultIgnoreNodeKeys.Where(k => !string.IsNullOrEmpty(k)))
                    : new List<string>();
                c.defaultIgnoreExtraObjects = new List<GameObject>();
                if (matched.defaultIgnoreObjectPaths != null)
                {
                    foreach (var rp in matched.defaultIgnoreObjectPaths)
                    {
                        var go = ResolveRelPath(avatarRoot, rp);
                        if (go != null && !c.defaultIgnoreExtraObjects.Contains(go)) c.defaultIgnoreExtraObjects.Add(go);
                    }
                }

                c.disabledNativeObjects = new List<GameObject>();
                if (matched.disabledNativeObjectPaths != null)
                {
                    foreach (var rp in matched.disabledNativeObjectPaths)
                    {
                        var go = ResolveRelPath(avatarRoot, rp);
                        if (go != null && !c.disabledNativeObjects.Contains(go)) c.disabledNativeObjects.Add(go);
                    }
                }

                c.bodyGuardHiddenObjects = new List<GameObject>();
                if (matched.bodyGuardHiddenObjectPaths != null)
                {
                    foreach (var rp in matched.bodyGuardHiddenObjectPaths)
                    {
                        var go = ResolveRelPath(avatarRoot, rp);
                        if (go != null && !c.bodyGuardHiddenObjects.Contains(go)) c.bodyGuardHiddenObjects.Add(go);
                    }
                }

                c.blendShapeRules = new List<RadialBlendShapeRule>();
                if (matched.blendShapeRules != null)
                {
                    foreach (var br in matched.blendShapeRules)
                    {
                        var go = ResolveRelPath(avatarRoot, br.rendererPath);
                        c.blendShapeRules.Add(new RadialBlendShapeRule
                        {
                            targetRenderer = go != null ? go.GetComponent<SkinnedMeshRenderer>() : null,
                            targetRendererPath = br.rendererPath,
                            blendShapeName = br.blendShapeName,
                            valueWhenOn = br.valueWhenOn,
                            valueWhenOff = br.valueWhenOff
                        });
                    }
                }

                if (c.slotKind == RadialSlotKind.BlendShapeSlider)
                {
                    c.radialControlMode = (RadialBlendShapeControlMode)matched.radialControlMode;
                    var rGo = ResolveRelPath(avatarRoot, matched.radialRendererPath);
                    c.radialBlendShapeRenderer = rGo != null ? rGo.GetComponent<SkinnedMeshRenderer>() : null;
                    c.radialBlendShapeName = matched.radialBlendShapeName ?? string.Empty;
                    c.radialMinValue = matched.radialMinValue;
                    c.radialMaxValue = matched.radialMaxValue;
                    c.radialDefault01 = matched.radialDefault01;
                }

                c.turnOffWhenActiveMenuNodes = new List<RadialMenuNode>();
                c.turnOffWhenActiveNodeKeys = matched.turnOffWhenActiveNodeKeys != null
                    ? new List<string>(matched.turnOffWhenActiveNodeKeys.Where(k => !string.IsNullOrEmpty(k)))
                    : new List<string>();

                c.enableWhileActiveMenuNodes = new List<RadialMenuNode>();
                c.enableWhileActiveNodeKeys = matched.enableWhileActiveNodeKeys != null
                    ? new List<string>(matched.enableWhileActiveNodeKeys.Where(k => !string.IsNullOrEmpty(k)))
                    : new List<string>();
                c.enableWhileActiveExtraObjects = new List<GameObject>();
                if (matched.enableWhileActiveObjectPaths != null)
                {
                    foreach (var rp in matched.enableWhileActiveObjectPaths)
                    {
                        var go = ResolveRelPath(avatarRoot, rp);
                        if (go != null && !c.enableWhileActiveExtraObjects.Contains(go)) c.enableWhileActiveExtraObjects.Add(go);
                    }
                }

                c.materialSwapMenuName = matched.materialSwapMenuName ?? string.Empty;
                c.baseMaterialSnapshot = new List<RadialMaterialSlotEntry>();
                if (matched.baseMaterialSnapshot != null)
                {
                    foreach (var be in matched.baseMaterialSnapshot)
                    {
                        if (be == null || string.IsNullOrEmpty(be.rendererPath)) continue;
                        Material m = ResolveValidMaterial(be.material, be.materialGuid, ignoreCandidate: true);
                        c.baseMaterialSnapshot.Add(new RadialMaterialSlotEntry
                        {
                            rendererPath = be.rendererPath,
                            rendererTypeName = be.rendererTypeName,
                            slotIndex = be.slotIndex,
                            material = m,
                            materialGuid = !string.IsNullOrEmpty(be.materialGuid) ? be.materialGuid : GetAssetGuid(m)
                        });
                    }
                }
                c.materialVariants = new List<RadialMaterialVariant>();
                if (matched.materialVariants != null)
                {
                    foreach (var mv in matched.materialVariants)
                    {
                        if (mv == null) continue;
                        var hydratedVar = new RadialMaterialVariant { name = mv.name ?? "Variant" };
                        if (mv.entries != null)
                        {
                            foreach (var ve in mv.entries)
                            {
                                if (ve == null || string.IsNullOrEmpty(ve.rendererPath)) continue;
                                Material m = ResolveValidMaterial(ve.material, ve.materialGuid, ignoreCandidate: true);
                                hydratedVar.entries.Add(new RadialMaterialSlotEntry
                                {
                                    rendererPath = ve.rendererPath,
                                    rendererTypeName = ve.rendererTypeName,
                                    slotIndex = ve.slotIndex,
                                    material = m,
                                    materialGuid = !string.IsNullOrEmpty(ve.materialGuid) ? ve.materialGuid : GetAssetGuid(m)
                                });
                            }
                        }
                        c.materialVariants.Add(hydratedVar);
                    }
                }

                c.enablePhysBoneTrigger = matched.enablePhysBoneTrigger;
                c.physBoneTargetObject = ResolveRelPath(avatarRoot, matched.physBoneObjectPath);
                c.physBoneParameter = matched.physBoneParameter ?? string.Empty;

                if (!string.IsNullOrEmpty(c.outfitGroupParamName) && c.outfitGroupParamName.StartsWith("RadialOutfit_", StringComparison.Ordinal))
                    hasAnyOutfitChild = true;
            }

            void Walk(RadialMenuNode folder)
            {
                if (folder == null) return;
                string folderGuid = GetAssetGuid(folder.folderMenuAsset);

                if (manifest != null && manifest.folders != null && !string.IsNullOrEmpty(folderGuid))
                {
                    var fRec = manifest.folders.FirstOrDefault(f => f.menuAssetGuid == folderGuid);
                    if (fRec != null)
                    {
                        folder.folderMode = (RadialFolderMode)fRec.folderMode;
                        folder.transitionMode = (RadialTransitionMode)fRec.transitionMode;
                        folder.dissolvePresetId = string.IsNullOrEmpty(fRec.dissolvePresetId) ? "builtin:fire_ash" : fRec.dissolvePresetId;
                        if (fRec.dissolveTier != 0)
                            folder.dissolveTier = (RadialDissolveTier)fRec.dissolveTier;
                        else if (folder.transitionMode == RadialTransitionMode.Dissolve)
                            folder.dissolveTier = (string.IsNullOrEmpty(fRec.dissolvePresetId) || string.Equals(fRec.dissolvePresetId, "builtin:lite_white", StringComparison.OrdinalIgnoreCase))
                                ? RadialDissolveTier.Lite
                                : RadialDissolveTier.Full;
                        folder.dissolveEnableParticles = fRec.dissolveEnableParticles;
                        folder.dissolveEnableLaser = fRec.dissolveEnableLaser;
                        folder.dissolveSeamOffset = fRec.dissolveSeamOffset;
                        if (folder.slotKind == RadialSlotKind.ExistingVrcControl && folder.nativeControlType == 103)
                        {
                            folder.slotKind = RadialSlotKind.SubMenu;
                            folder.isSaved = true;
                        }
                    }
                }

                if (folder.children == null) return;
                bool hasAnyOutfitChild = false;

                foreach (var c in folder.children)
                {
                    if (c == null) continue;
                    if (c.IsFolder)
                    {
                        Walk(c);
                        continue;
                    }

                    if (c.slotKind != RadialSlotKind.ExistingVrcControl) continue;
                    string pName = c.ActiveParameterName;
                    float cVal = c.nativeControlValue;

                    // 1. Сначала пробуем восстановить из точного VrcRadialStudio_Project.json
                    RadialSavedItemRecord matched = null;
                    if (manifest != null && manifest.items != null)
                    {
                        matched = manifest.items.FirstOrDefault(r =>
                            string.Equals(r.paramName, pName, StringComparison.Ordinal) &&
                            Mathf.Approximately(r.controlValue, cVal) &&
                            (string.IsNullOrEmpty(r.parentMenuAssetGuid) || r.parentMenuAssetGuid == folderGuid));
                    }

                    if (matched != null)
                    {
                        matchedRecords.Add(matched);
                        ApplySavedItemRecordToNode(c, matched, markSaved: true, ref hasAnyOutfitChild);
                        continue;
                    }

                    // 2. Авто-восстановление для вещей/нарядов, созданных студией ДО появления Project.json!
                    if (!string.IsNullOrEmpty(pName) &&
                        (pName.StartsWith("RadialItem_", StringComparison.Ordinal) ||
                         pName.StartsWith("RadialPool_", StringComparison.Ordinal) ||
                         pName.StartsWith("RadialOutfit_", StringComparison.Ordinal) ||
                         pName.StartsWith("RadialBS_", StringComparison.Ordinal)))
                    {
                        bool isOutfit = pName.StartsWith("RadialOutfit_", StringComparison.Ordinal);
                        bool isBs = pName.StartsWith("RadialBS_", StringComparison.Ordinal);
                        c.slotKind = isBs ? RadialSlotKind.BlendShapeSlider : RadialSlotKind.ItemOrOutfit;
                        if (isBs)
                            c.radialControlMode = c.nativeControlType == 102 ? RadialBlendShapeControlMode.ToggleButton : RadialBlendShapeControlMode.RadialSlider;
                        c.isExistingVrc = false;
                        c.isSaved = true;
                        if (isOutfit)
                        {
                            c.outfitGroupParamName = pName;
                            c.outfitGroupValue = Mathf.Max(1, Mathf.RoundToInt(cVal));
                            hasAnyOutfitChild = true;
                        }

                        if (studioFx != null && !isBs)
                            RecoverTargetObjectsFromStudioFx(avatarRoot, studioFx, pName, cVal, c);
                    }
                }

                // Авто-восстановление потерянных Studio-пунктов из VrcRadialStudio_Project.json
                // (например, если ассет меню в памяти был очищен прерванной сборкой до сохранения).
                if (manifest != null && manifest.items != null && !string.IsNullOrEmpty(folderGuid))
                {
                    foreach (var rec in manifest.items)
                    {
                        if (rec == null || matchedRecords.Contains(rec)) continue;
                        if (!string.Equals(rec.parentMenuAssetGuid, folderGuid, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rec.slotKind != (int)RadialSlotKind.ItemOrOutfit && rec.slotKind != (int)RadialSlotKind.BlendShapeSlider) continue;

                        bool alreadyExists = folder.children.Any(x =>
                            x != null && !x.IsFolder &&
                            string.Equals(x.ActiveParameterName, rec.paramName, StringComparison.Ordinal) &&
                            Mathf.Approximately(
                                x.slotKind == RadialSlotKind.ExistingVrcControl
                                    ? x.nativeControlValue
                                    : (!string.IsNullOrEmpty(x.outfitGroupParamName) ? x.outfitGroupValue : 1f),
                                rec.controlValue));
                        if (alreadyExists) continue;

                        var recovered = new RadialMenuNode
                        {
                            title = string.IsNullOrWhiteSpace(rec.title) ? (rec.paramName ?? "Item") : rec.title,
                            nativeParamName = rec.paramName ?? string.Empty,
                            nativeControlValue = rec.controlValue
                        };
                        ApplySavedItemRecordToNode(recovered, rec, markSaved: false, ref hasAnyOutfitChild);
                        recovered.nativeControlType =
                            (recovered.HasMaterialVariants ||
                             (recovered.slotKind == RadialSlotKind.BlendShapeSlider && recovered.radialControlMode == RadialBlendShapeControlMode.RadialSlider))
                                ? 203
                                : 102;
                        matchedRecords.Add(rec);
                        folder.EnsureChildren();
                        folder.children.Add(recovered);
                    }
                }

                if (hasAnyOutfitChild && folder != rootMenu)
                {
                    folder.folderMode = RadialFolderMode.Outfits;
                    if (folder.slotKind == RadialSlotKind.ExistingVrcControl && folder.nativeControlType == 103)
                    {
                        folder.slotKind = RadialSlotKind.SubMenu;
                        folder.isSaved = true;
                    }
                }
            }

            Walk(rootMenu);

            void ResolveDefaultIgnorePass(RadialMenuNode folder)
            {
                if (folder?.children == null) return;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    EnsureDefaultIgnoreNodesHydrated(rootMenu, c);
                    EnsureTurnOffNodesHydrated(rootMenu, c);
                    EnsureEnableWhileActiveNodesHydrated(rootMenu, c);
                    if (c.IsFolder) ResolveDefaultIgnorePass(c);
                }
            }
            ResolveDefaultIgnorePass(rootMenu);
        }

        internal static bool NeedsSilentRevisionRebuildForPhysBones(GameObject avatarRoot, string outputBaseFolder, RadialMenuNode rootMenu)
        {
            if (avatarRoot == null || rootMenu == null) return false;
            string avFolder = GetAvatarOutputFolderPath(avatarRoot, outputBaseFolder);
            string jsonPath = $"{avFolder}/VrcRadialStudio_Project.json";
            if (!File.Exists(jsonPath)) return false;

            RadialStudioProjectManifest manifest = null;
            try { manifest = JsonUtility.FromJson<RadialStudioProjectManifest>(File.ReadAllText(jsonPath)); }
            catch { return false; }
            if (manifest == null || manifest.builderRevision >= CurrentBuilderRevision) return false;

            var visited = new HashSet<GameObject>();
            bool HasUnmigratedPhysics(RadialMenuNode folder)
            {
                if (folder?.children == null) return false;
                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (!c.isExistingVrc && c.slotKind == RadialSlotKind.ItemOrOutfit)
                    {
                        var candidates = new List<GameObject>();
                        if (c.targetObjects != null) candidates.AddRange(c.targetObjects);
                        if (c.hideWhileActiveExtraObjects != null) candidates.AddRange(c.hideWhileActiveExtraObjects);
                        if (c.enableWhileActiveExtraObjects != null) candidates.AddRange(c.enableWhileActiveExtraObjects);

                        foreach (var go in candidates)
                        {
                            if (go == null || go == avatarRoot || !go.transform.IsChildOf(avatarRoot.transform)) continue;
                            if (!visited.Add(go)) continue;

                            if (IsSafeToToggleGameObjectActive(go) && go.activeSelf)
                            {
                                bool anyValid = false;
                                bool allDisabled = true;
                                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                                {
                                    if (!IsValidVisualRenderer(r) || !r.gameObject.activeSelf) continue;
                                    anyValid = true;
                                    if (r.enabled) { allDisabled = false; break; }
                                }
                                if (anyValid && allDisabled) return true;
                            }

                            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                            {
                                if (mb == null) continue;
                                string tn = mb.GetType().Name;
                                if (tn.IndexOf("VRCPhysBone", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                if (tn.IndexOf("Collider", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                try
                                {
                                    var so = new SerializedObject(mb);
                                    var allowPosingProp = so.FindProperty("allowPosing");
                                    var resetProp = so.FindProperty("resetWhenDisabled");
                                    var gravityProp = so.FindProperty("gravity");
                                    bool allowsPosing = allowPosingProp != null && allowPosingProp.propertyType == SerializedPropertyType.Boolean && allowPosingProp.boolValue;
                                    float gravityVal = (gravityProp != null && gravityProp.propertyType == SerializedPropertyType.Float) ? gravityProp.floatValue : 0f;
                                    if (resetProp != null && resetProp.propertyType == SerializedPropertyType.Boolean && !resetProp.boolValue &&
                                        (!allowsPosing || Mathf.Abs(gravityVal) > 0.001f))
                                        return true;
                                }
                                catch { }
                            }

                            foreach (var anim in go.GetComponentsInChildren<Animator>(true))
                            {
                                if (anim != null && anim.gameObject != avatarRoot && anim.cullingMode != AnimatorCullingMode.AlwaysAnimate)
                                    return true;
                            }
                        }
                    }
                    if (c.IsFolder && HasUnmigratedPhysics(c)) return true;
                }
                return false;
            }

            return HasUnmigratedPhysics(rootMenu);
        }

        private static void RecoverTargetObjectsFromStudioFx(GameObject avatarRoot, AnimatorController fxCtrl, string paramName, float matchVal, RadialMenuNode node)
        {
            if (avatarRoot == null || fxCtrl == null || node == null) return;
            node.targetObjects = new List<GameObject>();
            foreach (var layer in fxCtrl.layers)
            {
                if (layer?.stateMachine == null) continue;
                var sm = layer.stateMachine;
                var allTrans = new List<AnimatorStateTransition>();
                if (sm.anyStateTransitions != null) allTrans.AddRange(sm.anyStateTransitions);
                if (sm.states != null)
                    foreach (var cs in sm.states)
                        if (cs.state?.transitions != null) allTrans.AddRange(cs.state.transitions);

                foreach (var tr in allTrans)
                {
                    if (tr?.destinationState == null || tr.conditions == null) continue;
                    bool matches = tr.conditions.Any(cond =>
                        string.Equals(cond.parameter, paramName, StringComparison.Ordinal) &&
                        (cond.mode == AnimatorConditionMode.If ||
                         (cond.mode == AnimatorConditionMode.Equals && Mathf.Approximately(cond.threshold, matchVal))));
                    if (!matches) continue;

                    if (tr.destinationState.motion is AnimationClip clip)
                    {
                        foreach (var b in AnimationUtility.GetCurveBindings(clip))
                        {
                            if (b.type == typeof(GameObject) && b.propertyName == "m_IsActive")
                            {
                                var curve = AnimationUtility.GetEditorCurve(clip, b);
                                if (curve != null && curve.length > 0 && curve.keys[curve.length - 1].value > 0.5f)
                                {
                                    var go = ResolveRelPath(avatarRoot, b.path);
                                    if (go != null && !node.targetObjects.Contains(go))
                                        node.targetObjects.Add(go);
                                }
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Помечает папку меню DissolveSystem как отредактированную пользователем в VRC Radial Menu Studio,
        /// чтобы авто-санитайзеры Fuwakie (lilToon / Poiyomi) больше не перезаписывали её обратно!
        /// </summary>
        public static void MarkNativeMenuAsUserCustomized(ScriptableObject menuAsset)
        {
            if (menuAsset == null) return;
            string assetPath = AssetDatabase.GetAssetPath(menuAsset);
            if (string.IsNullOrEmpty(assetPath)) return;
            if (assetPath.IndexOf("DissolveSystem_", StringComparison.OrdinalIgnoreCase) < 0) return;

            string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(dir)) return;
            string flagPath = $"{dir}/DissolveSystem_MenuCustomized.flag";
            try { File.WriteAllText(flagPath, "Customized by VrcRadialMenuStudio"); } catch { }
        }

        private static Type FindType(string fullOrShortName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullOrShortName);
                if (t != null) return t;
            }
            return null;
        }
    }
}
#endif
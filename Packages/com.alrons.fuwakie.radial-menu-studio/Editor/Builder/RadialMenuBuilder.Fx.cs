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
        internal static bool IsValidVisualRenderer(Renderer r)
        {
            if (r == null) return false;
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh != null;
            if (r is MeshRenderer)
                return r.TryGetComponent<MeshFilter>(out var mf) && mf != null && mf.sharedMesh != null;
            return true;
        }

        internal static bool IsSafeToToggleGameObjectActive(GameObject go)
        {
            if (go == null) return false;
            bool hasValidRenderer = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (IsValidVisualRenderer(r))
                {
                    hasValidRenderer = true;
                    break;
                }
            }
            if (!hasValidRenderer) return true;

            foreach (var comp in go.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                string tn = comp.GetType().Name;
                if (tn.IndexOf("DynamicBone", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
                if (comp is Animator anim && anim.runtimeAnimatorController != null)
                    return false;
            }

            return true;
        }

        internal static bool IsSafeObjectVisibleInScene(GameObject go)
        {
            if (go == null || !go.activeSelf) return false;
            if (IsSafeToToggleGameObjectActive(go)) return true;
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            bool anyValid = false;
            foreach (var r in renderers)
            {
                if (!IsValidVisualRenderer(r)) continue;
                anyValid = true;
                if (r.enabled) return true;
            }
            return !anyValid;
        }

        internal static void ApplySafeSpawnVisibilityInScene(GameObject go, bool visible)
        {
            if (go == null) return;
            if (IsSafeToToggleGameObjectActive(go))
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (!IsValidVisualRenderer(r)) continue;
                    if (!r.enabled && r.gameObject.activeSelf)
                    {
                        Undo.RecordObject(r, "Restore Outfit Renderer Enabled");
                        r.enabled = true;
                        EditorUtility.SetDirty(r);
                    }
                }
                Undo.RecordObject(go, "Apply Safe Spawn Visibility");
                if (go.activeSelf != visible)
                    go.SetActive(visible);
                return;
            }

            if (!go.activeSelf)
            {
                Undo.RecordObject(go, "Keep PhysBone Root Active");
                go.SetActive(true);
            }

            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!IsValidVisualRenderer(r)) continue;
                if (r.enabled != visible)
                {
                    Undo.RecordObject(r, "Apply Safe Renderer Visibility");
                    r.enabled = visible;
                    EditorUtility.SetDirty(r);
                }
            }
        }

        internal static void SanitizeManagedPhysBonesAndAnimators(GameObject avatarRoot, IEnumerable<GameObject> targetObjects)
        {
            if (avatarRoot == null || targetObjects == null) return;
            var visited = new HashSet<GameObject>();
            foreach (var go in targetObjects)
            {
                if (go == null || go == avatarRoot || !go.transform.IsChildOf(avatarRoot.transform)) continue;
                if (!visited.Add(go)) continue;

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
                        {
                            Undo.RecordObject(mb, "Enable PhysBone ResetWhenDisabled");
                            resetProp.boolValue = true;
                            so.ApplyModifiedPropertiesWithoutUndo();
                            PrefabUtility.RecordPrefabInstancePropertyModifications(mb);
                            EditorUtility.SetDirty(mb);
                        }
                    }
                    catch { }
                }

                foreach (var anim in go.GetComponentsInChildren<Animator>(true))
                {
                    if (anim == null || anim.gameObject == avatarRoot) continue;
                    if (anim.cullingMode != AnimatorCullingMode.AlwaysAnimate)
                    {
                        Undo.RecordObject(anim, "Set Accessory Animator AlwaysAnimate");
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(anim);
                        EditorUtility.SetDirty(anim);
                    }
                }

                if (IsSafeToToggleGameObjectActive(go))
                {
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (!IsValidVisualRenderer(r)) continue;
                        if (!r.enabled && r.gameObject.activeSelf)
                        {
                            Undo.RecordObject(r, "Restore Outfit Renderer Enabled");
                            r.enabled = true;
                            EditorUtility.SetDirty(r);
                        }
                    }
                }
            }
        }

        private static void WriteSafeToggleVisibility(AnimationClip clip, GameObject avatarRoot, GameObject go, bool visible)
        {
            string path = AnimationUtility.CalculateTransformPath(go.transform, avatarRoot.transform);
            if (IsSafeToToggleGameObjectActive(go))
            {
                float v = visible ? 1f : 0f;
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), ConstantCurve(v));
                foreach (var repGo in CollectReparentedMaChildObjects(go, avatarRoot))
                {
                    string repPath = AnimationUtility.CalculateTransformPath(repGo.transform, avatarRoot.transform);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(repPath, typeof(GameObject), "m_IsActive"), ConstantCurve(v));
                }
            }
            else
            {
                if (!go.activeSelf)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), ConstantCurve(1f));

                foreach (var repGo in CollectReparentedMaChildObjects(go, avatarRoot))
                {
                    if (!repGo.activeSelf)
                    {
                        string repPath = AnimationUtility.CalculateTransformPath(repGo.transform, avatarRoot.transform);
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(repPath, typeof(GameObject), "m_IsActive"), ConstantCurve(1f));
                    }
                }

                float v = visible ? 1f : 0f;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (!IsValidVisualRenderer(r)) continue;
                    if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                    string rPath = AnimationUtility.CalculateTransformPath(r.transform, avatarRoot.transform);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, r.GetType(), "m_Enabled"), ConstantCurve(v));
                }
                foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps == null || !IsAuxEffectActiveUnderTarget(ps.transform, go.transform)) continue;
                    string psPath = AnimationUtility.CalculateTransformPath(ps.transform, avatarRoot.transform);
                    if (ps.emission.enabled)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(psPath, typeof(ParticleSystem), "EmissionModule.enabled"), ConstantCurve(v));
                    if (ps.TryGetComponent<ParticleSystemRenderer>(out var psr) && psr != null && psr.enabled)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(psPath, typeof(ParticleSystemRenderer), "m_Enabled"), ConstantCurve(v));
                }
                foreach (var comp in go.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null || !IsAuxEffectActiveUnderTarget(comp.transform, go.transform)) continue;
                    if (comp is Light lt && lt.enabled)
                    {
                        string lPath = AnimationUtility.CalculateTransformPath(lt.transform, avatarRoot.transform);
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(lPath, typeof(Light), "m_Enabled"), ConstantCurve(v));
                    }
                    else if (comp is TrailRenderer tr && tr.enabled)
                    {
                        string trPath = AnimationUtility.CalculateTransformPath(tr.transform, avatarRoot.transform);
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(trPath, typeof(TrailRenderer), "m_Enabled"), ConstantCurve(v));
                    }
                    else if (comp is LineRenderer lr && lr.enabled)
                    {
                        string lrPath = AnimationUtility.CalculateTransformPath(lr.transform, avatarRoot.transform);
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(lrPath, typeof(LineRenderer), "m_Enabled"), ConstantCurve(v));
                    }
                }
            }
        }

        private static bool IsAuxEffectActiveUnderTarget(Transform tf, Transform targetRoot)
        {
            if (tf == null || targetRoot == null) return false;
            Transform cur = tf;
            while (cur != null && cur != targetRoot)
            {
                if (!cur.gameObject.activeSelf) return false;
                string n = cur.name;
                if (n.StartsWith("DissolveVFX", StringComparison.Ordinal) ||
                    n.StartsWith("PoiDissolveVFX", StringComparison.Ordinal) ||
                    n.StartsWith("AvatarDissolveVFX", StringComparison.Ordinal) ||
                    n.StartsWith("FuwakieRadialVfx", StringComparison.Ordinal))
                    return false;
                cur = cur.parent;
            }
            return true;
        }

        private static AnimationClip BuildToggleClip(GameObject avatarRoot, string clipName, List<GameObject> objs, List<RadialBlendShapeRule> bsRules, bool turnOn, HashSet<GameObject> invertedObjects = null)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };

            if (objs != null)
            {
                foreach (var go in objs.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
                {
                    bool effOn = (invertedObjects != null && invertedObjects.Contains(go)) ? !turnOn : turnOn;
                    WriteSafeToggleVisibility(clip, avatarRoot, go, effOn);
                }
            }

            if (bsRules != null)
            {
                foreach (var rule in bsRules)
                {
                    if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                    var smr = rule.ResolveRenderer(avatarRoot);
                    if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;

                    string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                    float w = turnOn ? rule.valueWhenOn : rule.valueWhenOff;
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{rule.blendShapeName}"), ConstantCurve(w));
                }
            }

            return clip;
        }

        private static AnimationClip BuildHideOthersClip(GameObject avatarRoot, string clipName, List<GameObject> hideObjs)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            foreach (var go in hideObjs.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
            {
                WriteSafeToggleVisibility(clip, avatarRoot, go, false);
            }
            return clip;
        }

        private static AnimationClip BuildEnableOthersClip(GameObject avatarRoot, string clipName, List<GameObject> enableObjs)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            foreach (var go in enableObjs.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
            {
                WriteSafeToggleVisibility(clip, avatarRoot, go, true);
            }
            return clip;
        }

        private static AnimationClip BuildRadialBlendShapeClip(GameObject avatarRoot, string clipName, SkinnedMeshRenderer smr, string bsName, float minV, float maxV)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{bsName}"), AnimationCurve.Linear(0f, minV, 1f, maxV));
            return clip;
        }

        private static AnimationCurve ConstantCurve(float v) => new AnimationCurve(new Keyframe(0f, v), new Keyframe(0.02f, v));

        private static float ComputeSpawnSettleSpeed(AnimationClip clip, float targetSeconds = 0.25f)
        {
            float len = (clip != null && clip.length > 0.001f) ? clip.length : 1.0f;
            return Mathf.Clamp(len / Mathf.Max(0.05f, targetSeconds), 0.01f, 10f);
        }

        private static AnimationClip CreateOrReplaceClip(string path, AnimationClip clip)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
                AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        }

        private static void AddLayerToController(AnimatorController ctrl, int layerIndex, string name, AnimatorStateMachine sm)
        {
            AssetDatabase.AddObjectToAsset(sm, ctrl);
            var layer = new AnimatorControllerLayer { name = name, defaultWeight = 1f, stateMachine = sm };
            if (layerIndex == 0 && ctrl.layers.Length > 0)
            {
                var arr = ctrl.layers;
                arr[0] = layer;
                ctrl.layers = arr;
            }
            else ctrl.AddLayer(layer);
        }

        private static AnimationClip BuildOutfitStateClip(
            GameObject avatarRoot,
            string clipName,
            List<GameObject> activeObjs,
            List<GameObject> allFolderObjs,
            List<RadialBlendShapeRule> activeBsRules,
            List<RadialBlendShapeRule> allFolderBsRules,
            HashSet<GameObject> forceOffObjs = null,
            HashSet<string> sharedBsKeys = null)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            var activeSet = activeObjs != null ? new HashSet<GameObject>(activeObjs.Where(g => g != null)) : new HashSet<GameObject>();

            if (allFolderObjs != null)
            {
                foreach (var go in allFolderObjs.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
                {
                    bool isOn = activeSet.Contains(go) && (forceOffObjs == null || !forceOffObjs.Contains(go));
                    WriteSafeToggleVisibility(clip, avatarRoot, go, isOn);
                }
            }

            var activeBsMap = new Dictionary<string, (SkinnedMeshRenderer smr, string bs, float val)>();
            if (activeBsRules != null)
            {
                foreach (var rule in activeBsRules)
                {
                    if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                    var smr = rule.ResolveRenderer(avatarRoot);
                    if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;
                    string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                    activeBsMap[$"{path}::{rule.blendShapeName}"] = (smr, rule.blendShapeName, rule.valueWhenOn);
                }
            }

            var writtenBs = new HashSet<string>();
            if (allFolderBsRules != null)
            {
                foreach (var rule in allFolderBsRules)
                {
                    if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                    var smr = rule.ResolveRenderer(avatarRoot);
                    if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;
                    string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                    string key = $"{path}::{rule.blendShapeName}";
                    if (!writtenBs.Add(key)) continue;
                    if (activeBsMap.TryGetValue(key, out var act))
                    {
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{rule.blendShapeName}"), ConstantCurve(act.val));
                    }
                    else if (sharedBsKeys == null || !sharedBsKeys.Contains(key))
                    {
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{rule.blendShapeName}"), ConstantCurve(rule.valueWhenOff));
                    }
                }
            }

            return clip;
        }

        private static void WritePoolBlendShapeCurves(
            AnimationClip clip,
            GameObject avatarRoot,
            List<RadialBlendShapeRule> activeBsRules,
            List<RadialBlendShapeRule> allPoolBsRules,
            float dur,
            HashSet<string> sharedBsKeys = null)
        {
            if (clip == null || avatarRoot == null || allPoolBsRules == null || allPoolBsRules.Count == 0) return;

            var activeBsMap = new Dictionary<string, float>();
            if (activeBsRules != null)
            {
                foreach (var rule in activeBsRules)
                {
                    if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                    var smr = rule.ResolveRenderer(avatarRoot);
                    if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;
                    string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                    activeBsMap[$"{path}::{rule.blendShapeName}"] = rule.valueWhenOn;
                }
            }

            var written = new HashSet<string>();
            foreach (var rule in allPoolBsRules)
            {
                if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                var smr = rule.ResolveRenderer(avatarRoot);
                if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;
                string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                string key = $"{path}::{rule.blendShapeName}";
                if (!written.Add(key)) continue;
                float w;
                if (activeBsMap.TryGetValue(key, out float av))
                    w = av;
                else if (sharedBsKeys != null && sharedBsKeys.Contains(key))
                    continue;
                else
                    w = rule.valueWhenOff;
                AnimationUtility.SetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{rule.blendShapeName}"),
                    new AnimationCurve(new Keyframe(0f, w), new Keyframe(dur, w)));
            }
        }

        private static void AddParamActiveCondition(AnimatorStateTransition tr, string paramName, AnimatorControllerParameterType paramType)
        {
            if (tr == null || string.IsNullOrEmpty(paramName)) return;
            if (paramType == AnimatorControllerParameterType.Int)
                tr.AddCondition(AnimatorConditionMode.NotEqual, 0f, paramName);
            else if (paramType == AnimatorControllerParameterType.Float)
                tr.AddCondition(AnimatorConditionMode.Greater, RadialMatSwapActiveThreshold, paramName);
            else
                tr.AddCondition(AnimatorConditionMode.If, 0f, paramName);
        }

        private static void AddParamInactiveCondition(AnimatorStateTransition tr, string paramName, AnimatorControllerParameterType paramType)
        {
            if (tr == null || string.IsNullOrEmpty(paramName)) return;
            if (paramType == AnimatorControllerParameterType.Int)
                tr.AddCondition(AnimatorConditionMode.Equals, 0f, paramName);
            else if (paramType == AnimatorControllerParameterType.Float)
                tr.AddCondition(AnimatorConditionMode.Less, RadialMatSwapActiveThreshold, paramName);
            else
                tr.AddCondition(AnimatorConditionMode.IfNot, 0f, paramName);
        }

        private static void EnsureDriverConditionParamsExist(AnimatorController ctrl, List<(string paramName, AnimatorControllerParameterType paramType)> siblings)
        {
            if (ctrl == null || siblings == null) return;
            foreach (var sc in siblings)
            {
                if (string.IsNullOrEmpty(sc.paramName)) continue;
                if (!ctrl.parameters.Any(p => p.name == sc.paramName))
                {
                    ctrl.AddParameter(new AnimatorControllerParameter
                    {
                        name = sc.paramName,
                        type = sc.paramType
                    });
                }
            }
        }

        private static void AttachTurnOffDriverToFullFuwakiePoolStates(
            AnimatorController ctrl,
            string intParamName,
            List<(string paramName, AnimatorControllerParameterType paramType)> turnOffParams)
        {
            if (ctrl == null || turnOffParams == null || turnOffParams.Count == 0) return;
            EnsureTypedResetParamsExist(ctrl, turnOffParams);
            var resetNames = turnOffParams
                .Where(t => !string.IsNullOrEmpty(t.paramName))
                .Select(t => t.paramName)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (resetNames.Count == 0) return;

            string safeParam = RadialRichTextUtility.SanitizeFileName(intParamName);
            foreach (var layer in ctrl.layers)
            {
                if (layer?.stateMachine?.states == null) continue;
                string ln = layer.name ?? string.Empty;
                if (ln.IndexOf(intParamName, StringComparison.Ordinal) < 0 &&
                    (string.IsNullOrEmpty(safeParam) || ln.IndexOf(safeParam, StringComparison.Ordinal) < 0))
                    continue;
                foreach (var cs in layer.stateMachine.states)
                {
                    var st = cs.state;
                    if (st == null) continue;
                    string sn = st.name ?? string.Empty;
                    if (sn.StartsWith("Play_", StringComparison.Ordinal) && !sn.StartsWith("Play_0_", StringComparison.Ordinal))
                        TryAttachVrcParameterDriverReset(st, resetNames);
                }
            }
        }

        private static void AttachSteadyDriversToFullFuwakiePoolStates(
            AnimatorController ctrl,
            string intParamName,
            int defaultVal,
            Dictionary<int, string> steadyParamsByVal)
        {
            if (ctrl == null || steadyParamsByVal == null || steadyParamsByVal.Count == 0) return;
            foreach (var kv in steadyParamsByVal)
            {
                if (!string.IsNullOrEmpty(kv.Value) && !ctrl.parameters.Any(p => p.name == kv.Value))
                    ctrl.AddParameter(new AnimatorControllerParameter { name = kv.Value, type = AnimatorControllerParameterType.Bool, defaultBool = kv.Key == defaultVal });
            }

            string safeParam = RadialRichTextUtility.SanitizeFileName(intParamName);
            foreach (var layer in ctrl.layers)
            {
                if (layer?.stateMachine?.states == null) continue;
                string ln = layer.name ?? string.Empty;
                if (ln.IndexOf(intParamName, StringComparison.Ordinal) < 0 &&
                    (string.IsNullOrEmpty(safeParam) || ln.IndexOf(safeParam, StringComparison.Ordinal) < 0))
                    continue;
                if (ln.StartsWith("RadialOutfitsBS_", StringComparison.Ordinal) || ln.StartsWith("RadialDissolveVfx_", StringComparison.Ordinal))
                    continue;

                foreach (var cs in layer.stateMachine.states)
                {
                    var st = cs.state;
                    if (st == null) continue;
                    string sn = st.name ?? string.Empty;
                    foreach (var kv in steadyParamsByVal)
                    {
                        if (string.IsNullOrEmpty(kv.Value)) continue;
                        if (string.Equals(sn, $"Idle_{kv.Key}", StringComparison.OrdinalIgnoreCase) ||
                            sn.StartsWith($"Idle_{kv.Key}_", StringComparison.OrdinalIgnoreCase))
                        {
                            TryAttachVrcParameterDriverSet(st, kv.Value, 1f);
                        }
                        else if (sn.StartsWith("Idle_", StringComparison.OrdinalIgnoreCase) ||
                                 sn.StartsWith("Play_", StringComparison.OrdinalIgnoreCase) ||
                                 sn.IndexOf("OFF", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            TryAttachVrcParameterDriverSet(st, kv.Value, 0f);
                        }
                    }
                }
            }
        }

        private static void BuildDissolveRadioIntGroupLayers(
            AnimatorController ctrl,
            ref int addedLayers,
            GameObject avatarRoot,
            string avFolder,
            string clipsFolder,
            string liteMatsFolder,
            string prefix,
            string intParamName,
            int defaultVal,
            List<(int val, string name, List<GameObject> targetObjects, List<RadialBlendShapeRule> bsRules)> entries,
            List<GameObject> allObjs,
            List<RadialBlendShapeRule> allBs,
            RadialShaderFamily family,
            RadialDissolvePresetSpec preset,
            int fallbackVal = 0,
            float seamOffset = 0.021f,
            List<(string paramName, AnimatorControllerParameterType paramType)> fallbackSiblings = null,
            List<(string paramName, AnimatorControllerParameterType paramType)> poolTurnOffParams = null,
            float overrideTopY = float.NaN,
            float overrideBotY = float.NaN,
            bool allowFullTier = true,
            Dictionary<int, string> steadyParamsByVal = null,
            HashSet<string> sharedBsKeys = null,
            Dictionary<int, float> seamOffsetByVal = null,
            HashSet<string> activeLiteVfxParams = null,
            HashSet<string> activeFullVfxParams = null)
        {
            if (ctrl == null || entries == null || entries.Count == 0) return;
            if (!ctrl.parameters.Any(p => p.name == intParamName))
                ctrl.AddParameter(new AnimatorControllerParameter { name = intParamName, type = AnimatorControllerParameterType.Int, defaultInt = defaultVal });

            bool unconditionalZeroFallback = fallbackVal > 0 && (fallbackSiblings == null || fallbackSiblings.Count == 0);
            bool conditionalZeroFallback = fallbackVal > 0 && fallbackSiblings != null && fallbackSiblings.Count > 0;
            if (conditionalZeroFallback)
                EnsureDriverConditionParamsExist(ctrl, fallbackSiblings);

            var poolResetNames = new List<string>();
            if (poolTurnOffParams != null && poolTurnOffParams.Count > 0)
            {
                EnsureTypedResetParamsExist(ctrl, poolTurnOffParams);
                foreach (var tp in poolTurnOffParams)
                    if (!string.IsNullOrEmpty(tp.paramName) && !poolResetNames.Contains(tp.paramName))
                        poolResetNames.Add(tp.paramName);
            }

            List<RadialBlendShapeRule> fallbackBsRules = null;
            if (fallbackVal > 0)
            {
                var fbEntry = entries.FirstOrDefault(x => x.val == fallbackVal);
                fallbackBsRules = fbEntry.bsRules;
            }

            var slotValues = new List<int>(entries.Count + 1);
            var slotNames = new List<string>(entries.Count + 1);
            var slotObjsList = new List<List<GameObject>>(entries.Count + 1);
            List<GameObject> fallbackObjs = null;
            foreach (var e in entries)
            {
                slotValues.Add(e.val);
                slotNames.Add(e.name);
                slotObjsList.Add(e.targetObjects ?? new List<GameObject>());
                if (fallbackVal > 0 && e.val == fallbackVal)
                    fallbackObjs = e.targetObjects;
            }
            // КРИТИЧНО ДЛЯ «ПО УМОЛЧАНИЮ» БЕЗ ПОВТОРНОГО ПРОИГРЫВАНИЯ АНИМАЦИИ:
            // Если нет неигнорируемых соседей, значение 0 входит в allowedVals fallback-наряда!
            // При повторном клике на кнопку fallback VRChat кратковременно сбрасывает Int в 0 ->
            // fallback остаётся СТАТИЧНО в Init_ON (0 входит в allowedVals!), без моргания и перезапуска анимации,
            // а RadialFallback-драйвер мгновенно возвращает Int обратно в fallbackVal!
            if (unconditionalZeroFallback && fallbackObjs != null && fallbackObjs.Count > 0)
            {
                slotValues.Add(0);
                slotNames.Add("Fallback0");
                slotObjsList.Add(fallbackObjs);
            }

            string fullMatsBase = family == RadialShaderFamily.LilToon
                ? $"{avFolder}/FuwakieLiltoon"
                : $"{avFolder}/FuwakiePoiyomi";

            if (allowFullTier && VrcRadialDissolveBridge.TryBuildFullFuwakieOutfitDissolve(
                    avatarRoot,
                    ctrl,
                    clipsFolder,
                    fullMatsBase,
                    intParamName,
                    defaultVal,
                    family,
                    preset,
                    slotValues,
                    slotNames,
                    slotObjsList))
            {
                VrcRadialDissolveBridge.RemoveRadialVfxObject(avatarRoot, intParamName);
                if (preset != null && (preset.enableParticles || preset.enableLaser))
                    activeFullVfxParams?.Add(intParamName);
                addedLayers = ctrl.layers.Length;

                if (allBs != null && allBs.Count > 0)
                {
                    var zeroStateBsRules = unconditionalZeroFallback ? fallbackBsRules : null;
                    var rawBsNone = new AnimationClip { name = $"{prefix}_{intParamName}_BS_0", frameRate = 60f };
                    WritePoolBlendShapeCurves(rawBsNone, avatarRoot, zeroStateBsRules, allBs, 0.02f, sharedBsKeys);
                    var bsNoneClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_BS_0.anim", rawBsNone);

                    var bsClips = new List<(int val, string stateName, AnimationClip clip)>();
                    foreach (var e in entries)
                    {
                        var rawBs = new AnimationClip { name = $"{prefix}_{intParamName}_BS_{e.val}", frameRate = 60f };
                        WritePoolBlendShapeCurves(rawBs, avatarRoot, e.bsRules, allBs, 0.02f, sharedBsKeys);
                        var bsClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_BS_{e.val}.anim", rawBs);
                        bsClips.Add((e.val, $"BS_{e.val}_{e.name}", bsClip));
                    }
                    AddOutfitRadioIntLayer(ctrl, addedLayers++, intParamName, defaultVal, bsNoneClip, bsClips, layerPrefix: "RadialOutfitsBS_");
                }
                if (poolResetNames.Count > 0)
                    AttachTurnOffDriverToFullFuwakiePoolStates(ctrl, intParamName, poolTurnOffParams);
                if (steadyParamsByVal != null && steadyParamsByVal.Count > 0)
                    AttachSteadyDriversToFullFuwakiePoolStates(ctrl, intParamName, defaultVal, steadyParamsByVal);
                return;
            }

            VrcRadialDissolveBridge.RemoveExternalFullRadialVfx(avatarRoot, intParamName);
            float sharedTopY, sharedBotY;
            if (!float.IsNaN(overrideTopY) && !float.IsNaN(overrideBotY))
            {
                sharedTopY = overrideTopY;
                sharedBotY = overrideBotY;
            }
            else
            {
                VrcRadialDissolveBridge.ComputeUnifiedWorldYBounds(allObjs, out sharedTopY, out sharedBotY);
            }
            VrcRadialDissolveBridge.PrepareLiteDissolveMaterials(avatarRoot, allObjs, liteMatsFolder, sharedTopY, sharedBotY, preset);

            float dur = preset != null ? Mathf.Clamp(preset.duration > 0.1f ? preset.duration : VrcRadialDissolveBridge.LiteDurationSeconds, 0.4f, 6.0f) : VrcRadialDissolveBridge.LiteDurationSeconds;
            float borderW = preset != null ? preset.borderWidth : 0.045f;

            // Группируем каждый GameObject строго по набору значений параметра, при которых он должен быть включён.
            // Благодаря этому каждый предмет принадлежит ОДНОМУ слою: при 1 -> 2 слот 1 исчезает, слот 2 синхронно появляется по той же линии,
            // а неактивный слот 3 вообще не дёргается и не моргает!
            var groups = new Dictionary<string, (List<int> allowedVals, List<GameObject> objs)>(StringComparer.Ordinal);
            if (allObjs != null)
            {
                foreach (var go in allObjs.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
                {
                    var allowed = new List<int>();
                    foreach (var e in entries)
                    {
                        if (e.targetObjects != null && e.targetObjects.Contains(go))
                        {
                            allowed.Add(e.val);
                            if (unconditionalZeroFallback && e.val == fallbackVal && !allowed.Contains(0))
                                allowed.Add(0);
                        }
                    }
                    if (allowed.Count == 0) continue;
                    allowed.Sort();
                    string key = string.Join(",", allowed);
                    if (!groups.TryGetValue(key, out var g))
                    {
                        g = (allowed, new List<GameObject>());
                        groups[key] = g;
                    }
                    g.objs.Add(go);
                }
            }

            int gIdx = 0;
            foreach (var g in groups.Values)
            {
                gIdx++;
                var initOnClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_G{gIdx}_InitON.anim",
                    VrcRadialDissolveBridge.BuildLiteStaticStateClip(avatarRoot, $"{prefix}_{intParamName}_G{gIdx}_InitON", g.objs, null, visible: true));
                var initOffClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_G{gIdx}_InitOFF.anim",
                    VrcRadialDissolveBridge.BuildLiteStaticStateClip(avatarRoot, $"{prefix}_{intParamName}_G{gIdx}_InitOFF", g.objs, null, visible: false));
                float groupSeamOffset = seamOffset;
                if (seamOffsetByVal != null)
                {
                    foreach (int v in g.allowedVals)
                    {
                        if (v > 0 && seamOffsetByVal.TryGetValue(v, out float ov))
                        {
                            groupSeamOffset = ov;
                            break;
                        }
                    }
                }
                var dissOnClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_G{gIdx}_DissolveON.anim",
                    VrcRadialDissolveBridge.BuildLiteDissolveClip(avatarRoot, $"{prefix}_{intParamName}_G{gIdx}_DissolveON", g.objs, null, turnOn: true, sharedTopY, sharedBotY, dur, borderW, enableSeamOverlap: true, seamOffset: groupSeamOffset));
                var dissOffClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_G{gIdx}_DissolveOFF.anim",
                    VrcRadialDissolveBridge.BuildLiteDissolveClip(avatarRoot, $"{prefix}_{intParamName}_G{gIdx}_DissolveOFF", g.objs, null, turnOn: false, sharedTopY, sharedBotY, dur, borderW, enableSeamOverlap: false));

                var sm = new AnimatorStateMachine { name = $"RadialDissolveSlot_{intParamName}_{gIdx}" };
                AddLayerToController(ctrl, addedLayers++, sm.name, sm);

                bool startsOnByDefault = g.allowedVals.Contains(defaultVal);
                AnimationClip spawnSlotClip = startsOnByDefault ? initOnClip : initOffClip;
                var stInitSpawn = sm.AddState("Init_Spawn", new Vector3(20, 100, 0));
                stInitSpawn.motion = spawnSlotClip; stInitSpawn.writeDefaultValues = false;
                stInitSpawn.speed = ComputeSpawnSettleSpeed(spawnSlotClip, 0.25f);

                var stInitOff = sm.AddState("Init_OFF", new Vector3(220, 40, 0));
                stInitOff.motion = initOffClip; stInitOff.writeDefaultValues = false;
                var stInitOn = sm.AddState("Init_ON", new Vector3(220, 160, 0));
                stInitOn.motion = initOnClip; stInitOn.writeDefaultValues = false;
                var stDissOn = sm.AddState("Dissolve_ON", new Vector3(500, 40, 0));
                stDissOn.motion = dissOnClip; stDissOn.writeDefaultValues = false;
                if (poolResetNames.Count > 0)
                    TryAttachVrcParameterDriverReset(stDissOn, poolResetNames);
                var stDissOff = sm.AddState("Dissolve_OFF", new Vector3(500, 160, 0));
                stDissOff.motion = dissOffClip; stDissOff.writeDefaultValues = false;

                sm.defaultState = stInitSpawn;

                if (steadyParamsByVal != null && steadyParamsByVal.Count > 0)
                {
                    var ownedSteady = steadyParamsByVal
                        .Where(kv => g.allowedVals.Contains(kv.Key) && g.allowedVals.All(v => v == kv.Key || (unconditionalZeroFallback && kv.Key == fallbackVal && v == 0)))
                        .Select(kv => (paramName: kv.Value, isDefault: kv.Key == defaultVal))
                        .ToList();
                    foreach (var osp in ownedSteady)
                    {
                        if (!ctrl.parameters.Any(p => p.name == osp.paramName))
                            ctrl.AddParameter(new AnimatorControllerParameter { name = osp.paramName, type = AnimatorControllerParameterType.Bool, defaultBool = osp.isDefault });
                        TryAttachVrcParameterDriverSet(stInitSpawn, osp.paramName, startsOnByDefault ? 1f : 0f);
                        TryAttachVrcParameterDriverSet(stInitOn, osp.paramName, 1f);
                        TryAttachVrcParameterDriverSet(stInitOff, osp.paramName, 0f);
                        TryAttachVrcParameterDriverSet(stDissOn, osp.paramName, 0f);
                        TryAttachVrcParameterDriverSet(stDissOff, osp.paramName, 0f);
                    }
                }

                var tFinOn = stDissOn.AddTransition(stInitOn); tFinOn.hasExitTime = true; tFinOn.exitTime = 1f; tFinOn.duration = 0f;
                var tFinOff = stDissOff.AddTransition(stInitOff); tFinOff.hasExitTime = true; tFinOff.exitTime = 1f; tFinOff.duration = 0f;

                bool guardGroupWithConditionalZero = conditionalZeroFallback && g.allowedVals.Contains(fallbackVal);
                foreach (int v in g.allowedVals)
                {
                    var tSpawnOn = stInitSpawn.AddTransition(stInitOn);
                    tSpawnOn.hasExitTime = true; tSpawnOn.exitTime = 1f; tSpawnOn.duration = 0f;
                    tSpawnOn.AddCondition(AnimatorConditionMode.Equals, v, intParamName);
                }
                if (guardGroupWithConditionalZero)
                {
                    var tSpawnRevOn = stInitSpawn.AddTransition(stInitOn);
                    tSpawnRevOn.hasExitTime = true; tSpawnRevOn.exitTime = 1f; tSpawnRevOn.duration = 0f;
                    tSpawnRevOn.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                    foreach (var sib in fallbackSiblings)
                        AddParamInactiveCondition(tSpawnRevOn, sib.paramName, sib.paramType);
                }
                var tSpawnOff = stInitSpawn.AddTransition(stInitOff);
                tSpawnOff.hasExitTime = true; tSpawnOff.exitTime = 1f; tSpawnOff.duration = 0f;
                foreach (int v in g.allowedVals)
                    tSpawnOff.AddCondition(AnimatorConditionMode.NotEqual, v, intParamName);
                if (guardGroupWithConditionalZero)
                {
                    tSpawnOff.AddCondition(AnimatorConditionMode.NotEqual, 0, intParamName);
                    foreach (var sib in fallbackSiblings)
                    {
                        var tSpawnSibOff = stInitSpawn.AddTransition(stInitOff);
                        tSpawnSibOff.hasExitTime = true; tSpawnSibOff.exitTime = 1f; tSpawnSibOff.duration = 0f;
                        tSpawnSibOff.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                        AddParamActiveCondition(tSpawnSibOff, sib.paramName, sib.paramType);
                    }
                }
                foreach (int v in g.allowedVals)
                {
                    var tStartOn = stInitOff.AddTransition(stDissOn);
                    tStartOn.hasExitTime = false; tStartOn.duration = 0f;
                    tStartOn.AddCondition(AnimatorConditionMode.Equals, v, intParamName);

                    var tIntOn = stDissOff.AddTransition(stDissOn);
                    tIntOn.hasExitTime = false; tIntOn.duration = 0f;
                    tIntOn.AddCondition(AnimatorConditionMode.Equals, v, intParamName);
                    if (guardGroupWithConditionalZero && v == fallbackVal)
                    {
                        foreach (var sib in fallbackSiblings)
                            AddParamInactiveCondition(tIntOn, sib.paramName, sib.paramType);
                    }
                }

                if (guardGroupWithConditionalZero)
                {
                    var tRevStartOn = stInitOff.AddTransition(stDissOn);
                    tRevStartOn.hasExitTime = false; tRevStartOn.duration = 0f;
                    tRevStartOn.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                    foreach (var sib in fallbackSiblings)
                        AddParamInactiveCondition(tRevStartOn, sib.paramName, sib.paramType);

                    var tRevIntOn = stDissOff.AddTransition(stDissOn);
                    tRevIntOn.hasExitTime = false; tRevIntOn.duration = 0f;
                    tRevIntOn.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                    foreach (var sib in fallbackSiblings)
                        AddParamInactiveCondition(tRevIntOn, sib.paramName, sib.paramType);
                }

                var tStartOff = stInitOn.AddTransition(stDissOff);
                tStartOff.hasExitTime = false; tStartOff.duration = 0f;
                var tIntOff = stDissOn.AddTransition(stDissOff);
                tIntOff.hasExitTime = false; tIntOff.duration = 0f;
                foreach (int v in g.allowedVals)
                {
                    tStartOff.AddCondition(AnimatorConditionMode.NotEqual, v, intParamName);
                    tIntOff.AddCondition(AnimatorConditionMode.NotEqual, v, intParamName);
                }
                if (guardGroupWithConditionalZero)
                {
                    tStartOff.AddCondition(AnimatorConditionMode.NotEqual, 0, intParamName);
                    tIntOff.AddCondition(AnimatorConditionMode.NotEqual, 0, intParamName);
                    foreach (var sib in fallbackSiblings)
                    {
                        var tSibStart = stInitOn.AddTransition(stDissOff);
                        tSibStart.hasExitTime = false; tSibStart.duration = 0f;
                        tSibStart.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                        AddParamActiveCondition(tSibStart, sib.paramName, sib.paramType);

                        var tSibInt = stDissOn.AddTransition(stDissOff);
                        tSibInt.hasExitTime = false; tSibInt.duration = 0f;
                        tSibInt.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                        AddParamActiveCondition(tSibInt, sib.paramName, sib.paramType);
                    }
                }
            }

            // Отдельный синхронизирующий слой для VFX (частицы / 3D-лазер) и BlendShapes
            bool hasBs = allBs != null && allBs.Count > 0;
            var staticClips = new List<AnimationClip>();
            var transClips = new List<AnimationClip>();
            var vfxStates = new List<(int val, string stateSuffix, AnimationClip idleClip, AnimationClip playClip)>();

            if (hasBs)
            {
                var zeroStateBsRules = unconditionalZeroFallback ? fallbackBsRules : null;
                var rawIdle0 = new AnimationClip { name = $"{prefix}_{intParamName}_VfxIdle_0", frameRate = 60f };
                WritePoolBlendShapeCurves(rawIdle0, avatarRoot, zeroStateBsRules, allBs, 0.02f, sharedBsKeys);
                var idle0 = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_VfxIdle_0.anim", rawIdle0);

                var play0 = new AnimationClip { name = $"{prefix}_{intParamName}_VfxPlay_0", frameRate = 60f };
                var play0Settings = AnimationUtility.GetAnimationClipSettings(play0);
                play0Settings.loopTime = false;
                AnimationUtility.SetAnimationClipSettings(play0, play0Settings);
                WritePoolBlendShapeCurves(play0, avatarRoot, zeroStateBsRules, allBs, dur, sharedBsKeys);
                play0 = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_VfxPlay_0.anim", play0);

                staticClips.Add(idle0);
                transClips.Add(play0);
                vfxStates.Add((0, "0_None", idle0, play0));

                foreach (var e in entries)
                {
                    var rawIdleK = new AnimationClip { name = $"{prefix}_{intParamName}_VfxIdle_{e.val}", frameRate = 60f };
                    WritePoolBlendShapeCurves(rawIdleK, avatarRoot, e.bsRules, allBs, 0.02f, sharedBsKeys);
                    var idleK = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_VfxIdle_{e.val}.anim", rawIdleK);

                    var playK = new AnimationClip { name = $"{prefix}_{intParamName}_VfxPlay_{e.val}", frameRate = 60f };
                    var pkSettings = AnimationUtility.GetAnimationClipSettings(playK);
                    pkSettings.loopTime = false;
                    AnimationUtility.SetAnimationClipSettings(playK, pkSettings);
                    WritePoolBlendShapeCurves(playK, avatarRoot, e.bsRules, allBs, dur, sharedBsKeys);
                    playK = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_VfxPlay_{e.val}.anim", playK);

                    staticClips.Add(idleK);
                    transClips.Add(playK);
                    vfxStates.Add((e.val, $"{e.val}_{e.name}", idleK, playK));
                }
            }
            else
            {
                var vfxIdleClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_VfxIdle.anim",
                    new AnimationClip { name = $"{prefix}_{intParamName}_VfxIdle", frameRate = 60f });
                var rawPlay = new AnimationClip { name = $"{prefix}_{intParamName}_VfxPlay", frameRate = 60f };
                var vpSettings = AnimationUtility.GetAnimationClipSettings(rawPlay);
                vpSettings.loopTime = false;
                AnimationUtility.SetAnimationClipSettings(rawPlay, vpSettings);
                var vfxPlayClip = CreateOrReplaceClip($"{clipsFolder}/{prefix}_{intParamName}_VfxPlay.anim", rawPlay);

                staticClips.Add(vfxIdleClip);
                transClips.Add(vfxPlayClip);
                vfxStates.Add((0, "0_None", vfxIdleClip, vfxPlayClip));
                foreach (var e in entries)
                    vfxStates.Add((e.val, $"{e.val}_{e.name}", vfxIdleClip, vfxPlayClip));
            }

            if (allowFullTier)
            {
                VrcRadialDissolveBridge.AttachFullFuwakieVfxIfInstalled(
                    avatarRoot, intParamName, family, allObjs, sharedTopY, sharedBotY, preset,
                    transClips.ToArray(), staticClips.ToArray());
                if (preset != null && (preset.enableParticles || preset.enableLaser))
                    activeLiteVfxParams?.Add(intParamName);
            }

            bool hasAnyVfxOrBsCurves =
                transClips.Any(c => c != null && AnimationUtility.GetCurveBindings(c).Length > 0) ||
                staticClips.Any(c => c != null && AnimationUtility.GetCurveBindings(c).Length > 0);

            if (hasAnyVfxOrBsCurves)
            {
                var vfxSm = new AnimatorStateMachine { name = $"RadialDissolveVfx_{intParamName}" };
                AddLayerToController(ctrl, addedLayers++, vfxSm.name, vfxSm);

                var idleMap = new Dictionary<int, AnimatorState>();
                var playMap = new Dictionary<int, AnimatorState>();
                for (int i = 0; i < vfxStates.Count; i++)
                {
                    var vs = vfxStates[i];
                    var stIdle = vfxSm.AddState($"Idle_{vs.stateSuffix}", new Vector3(220, 40 + i * 70, 0));
                    stIdle.motion = vs.idleClip; stIdle.writeDefaultValues = false;
                    var stPlay = vfxSm.AddState($"Play_{vs.stateSuffix}", new Vector3(500, 40 + i * 70, 0));
                    stPlay.motion = vs.playClip; stPlay.writeDefaultValues = false;
                    var tFin = stPlay.AddTransition(stIdle); tFin.hasExitTime = true; tFin.exitTime = 1f; tFin.duration = 0f;

                    idleMap[vs.val] = stIdle;
                    playMap[vs.val] = stPlay;
                    if (vs.val == defaultVal) vfxSm.defaultState = stIdle;
                }
                var defaultIdleState = idleMap.TryGetValue(defaultVal, out var defVfxIdle)
                    ? defVfxIdle
                    : (idleMap.TryGetValue(0, out var zeroVfxIdle) ? zeroVfxIdle : idleMap.Values.First());
                var stVfxSpawn = vfxSm.AddState("Init_Spawn", new Vector3(20, 40, 0));
                stVfxSpawn.motion = defaultIdleState.motion;
                stVfxSpawn.writeDefaultValues = false;
                stVfxSpawn.speed = ComputeSpawnSettleSpeed(defaultIdleState.motion as AnimationClip, 0.25f);
                vfxSm.defaultState = stVfxSpawn;

                var allVals = idleMap.Keys.ToList();
                foreach (int v in allVals)
                {
                    var tVfxSpawn = stVfxSpawn.AddTransition(idleMap[v]);
                    tVfxSpawn.hasExitTime = true; tVfxSpawn.exitTime = 1f; tVfxSpawn.duration = 0f;
                    tVfxSpawn.AddCondition(AnimatorConditionMode.Equals, v, intParamName);
                }
                var tVfxSpawnFallback = stVfxSpawn.AddTransition(defaultIdleState);
                tVfxSpawnFallback.hasExitTime = true; tVfxSpawnFallback.exitTime = 1f; tVfxSpawnFallback.duration = 0f;
                foreach (int v in allVals)
                    tVfxSpawnFallback.AddCondition(AnimatorConditionMode.NotEqual, v, intParamName);
                foreach (int fromV in allVals)
                {
                    var fromIdle = idleMap[fromV];
                    var fromPlay = playMap[fromV];
                    foreach (int toV in allVals)
                    {
                        if (toV == fromV) continue;
                        if (unconditionalZeroFallback && ((fromV == fallbackVal && toV == 0) || (fromV == 0 && toV == fallbackVal)))
                            continue;
                        if (conditionalZeroFallback && fromV == fallbackVal && toV == 0)
                        {
                            foreach (var sib in fallbackSiblings)
                            {
                                var ts1 = fromIdle.AddTransition(playMap[toV]);
                                ts1.hasExitTime = false; ts1.duration = 0f;
                                ts1.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                                AddParamActiveCondition(ts1, sib.paramName, sib.paramType);

                                var ts2 = fromPlay.AddTransition(playMap[toV]);
                                ts2.hasExitTime = false; ts2.duration = 0f;
                                ts2.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);
                                AddParamActiveCondition(ts2, sib.paramName, sib.paramType);
                            }
                            continue;
                        }
                        var t1 = fromIdle.AddTransition(playMap[toV]);
                        t1.hasExitTime = false; t1.duration = 0f;
                        t1.AddCondition(AnimatorConditionMode.Equals, toV, intParamName);

                        var t2 = fromPlay.AddTransition(playMap[toV]);
                        t2.hasExitTime = false; t2.duration = 0f;
                        t2.AddCondition(AnimatorConditionMode.Equals, toV, intParamName);
                    }
                }
            }
        }

        private static void AddOutfitRadioIntLayer(
            AnimatorController ctrl,
            int layerIdx,
            string intParamName,
            int defaultVal,
            AnimationClip noneClip,
            List<(int val, string stateName, AnimationClip clip)> outfits,
            string layerPrefix = "RadialOutfits_",
            List<(string paramName, AnimatorControllerParameterType paramType)> outfitTurnOffParams = null,
            Dictionary<int, string> steadyParamsByVal = null,
            int fallbackVal = 0)
        {
            if (!ctrl.parameters.Any(p => p.name == intParamName))
                ctrl.AddParameter(new AnimatorControllerParameter { name = intParamName, type = AnimatorControllerParameterType.Int, defaultInt = defaultVal });

            var outfitResetNames = new List<string>();
            if (outfitTurnOffParams != null && outfitTurnOffParams.Count > 0)
            {
                EnsureTypedResetParamsExist(ctrl, outfitTurnOffParams);
                foreach (var tp in outfitTurnOffParams)
                    if (!string.IsNullOrEmpty(tp.paramName) && !outfitResetNames.Contains(tp.paramName))
                        outfitResetNames.Add(tp.paramName);
            }

            if (steadyParamsByVal != null)
            {
                foreach (var kv in steadyParamsByVal)
                {
                    if (!string.IsNullOrEmpty(kv.Value) && !ctrl.parameters.Any(p => p.name == kv.Value))
                        ctrl.AddParameter(new AnimatorControllerParameter { name = kv.Value, type = AnimatorControllerParameterType.Bool, defaultBool = kv.Key == defaultVal });
                }
            }

            var sm = new AnimatorStateMachine { name = $"{layerPrefix}{intParamName}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stNone = sm.AddState("Outfit_0_None", new Vector3(240, 40, 0));
            stNone.motion = noneClip; stNone.writeDefaultValues = false;
            if (steadyParamsByVal != null)
            {
                foreach (var kv in steadyParamsByVal)
                {
                    if (!string.IsNullOrEmpty(kv.Value))
                        TryAttachVrcParameterDriverSet(stNone, kv.Value, kv.Key == fallbackVal ? 1f : 0f);
                }
            }
            sm.defaultState = stNone;

            var tNone = sm.AddAnyStateTransition(stNone);
            tNone.hasExitTime = false; tNone.duration = 0f; tNone.canTransitionToSelf = false;
            tNone.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);

            for (int i = 0; i < outfits.Count; i++)
            {
                var o = outfits[i];
                var st = sm.AddState(o.stateName, new Vector3(240, 110 + i * 65, 0));
                st.motion = o.clip; st.writeDefaultValues = false;
                if (outfitResetNames.Count > 0)
                    TryAttachVrcParameterDriverReset(st, outfitResetNames);
                if (steadyParamsByVal != null)
                {
                    foreach (var kv in steadyParamsByVal)
                    {
                        if (!string.IsNullOrEmpty(kv.Value))
                            TryAttachVrcParameterDriverSet(st, kv.Value, kv.Key == o.val ? 1f : 0f);
                    }
                }
                if (o.val == defaultVal) sm.defaultState = st;

                var tr = sm.AddAnyStateTransition(st);
                tr.hasExitTime = false; tr.duration = 0f; tr.canTransitionToSelf = false;
                tr.AddCondition(AnimatorConditionMode.Equals, o.val, intParamName);
            }
        }

        private static void AddDissolveToggleLayer(
            AnimatorController ctrl,
            int layerIdx,
            string paramName,
            bool defaultOn,
            AnimationClip initOnClip,
            AnimationClip initOffClip,
            AnimationClip dissolveOnClip,
            AnimationClip dissolveOffClip,
            List<string> mutualResetParams = null,
            bool isFallback = false,
            List<(string paramName, AnimatorControllerParameterType paramType)> fallbackSiblings = null,
            bool isFloatParam = false,
            float defaultFloatVal = 0f,
            List<(string paramName, AnimatorControllerParameterType paramType)> typedTurnOffParams = null,
            string steadyStateBoolParam = null)
        {
            var pType = isFloatParam ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool;
            if (!ctrl.parameters.Any(p => p.name == paramName))
            {
                ctrl.AddParameter(new AnimatorControllerParameter
                {
                    name = paramName,
                    type = pType,
                    defaultBool = !isFloatParam && defaultOn,
                    defaultFloat = isFloatParam && defaultOn ? defaultFloatVal : 0f
                });
            }

            if (isFallback && fallbackSiblings != null && fallbackSiblings.Count > 0)
                EnsureDriverConditionParamsExist(ctrl, fallbackSiblings);

            var sm = new AnimatorStateMachine { name = $"RadialDissolve_{paramName}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            AnimationClip spawnToggleClip = defaultOn ? initOnClip : initOffClip;
            var stInitSpawn = sm.AddState("Init_Spawn", new Vector3(20, 100, 0));
            stInitSpawn.motion = spawnToggleClip; stInitSpawn.writeDefaultValues = false;
            stInitSpawn.speed = ComputeSpawnSettleSpeed(spawnToggleClip, 0.25f);

            var stInitOff = sm.AddState("Init_OFF", new Vector3(220, 40, 0));
            stInitOff.motion = initOffClip; stInitOff.writeDefaultValues = false;
            var stInitOn = sm.AddState("Init_ON", new Vector3(220, 160, 0));
            stInitOn.motion = initOnClip; stInitOn.writeDefaultValues = false;
            var stDissOn = sm.AddState("Dissolve_ON", new Vector3(500, 40, 0));
            stDissOn.motion = dissolveOnClip; stDissOn.writeDefaultValues = false;
            var stDissOff = sm.AddState("Dissolve_OFF", new Vector3(500, 160, 0));
            stDissOff.motion = dissolveOffClip; stDissOff.writeDefaultValues = false;

            sm.defaultState = stInitSpawn;

            if (!string.IsNullOrEmpty(steadyStateBoolParam))
            {
                if (!ctrl.parameters.Any(p => p.name == steadyStateBoolParam))
                    ctrl.AddParameter(new AnimatorControllerParameter { name = steadyStateBoolParam, type = AnimatorControllerParameterType.Bool, defaultBool = defaultOn });
                TryAttachVrcParameterDriverSet(stInitSpawn, steadyStateBoolParam, defaultOn ? 1f : 0f);
                TryAttachVrcParameterDriverSet(stInitOn, steadyStateBoolParam, 1f);
                TryAttachVrcParameterDriverSet(stInitOff, steadyStateBoolParam, 0f);
                TryAttachVrcParameterDriverSet(stDissOn, steadyStateBoolParam, 0f);
                TryAttachVrcParameterDriverSet(stDissOff, steadyStateBoolParam, 0f);
            }

            var combinedResetNames = new List<string>();
            if (mutualResetParams != null && mutualResetParams.Count > 0)
            {
                foreach (var rp in mutualResetParams)
                {
                    if (string.IsNullOrEmpty(rp)) continue;
                    if (!ctrl.parameters.Any(p => p.name == rp))
                        ctrl.AddParameter(new AnimatorControllerParameter { name = rp, type = AnimatorControllerParameterType.Bool, defaultBool = false });
                    if (!combinedResetNames.Contains(rp))
                        combinedResetNames.Add(rp);
                }
            }
            if (typedTurnOffParams != null && typedTurnOffParams.Count > 0)
            {
                EnsureTypedResetParamsExist(ctrl, typedTurnOffParams);
                foreach (var tp in typedTurnOffParams)
                {
                    if (!string.IsNullOrEmpty(tp.paramName) && !combinedResetNames.Contains(tp.paramName))
                        combinedResetNames.Add(tp.paramName);
                }
            }
            if (combinedResetNames.Count > 0)
                TryAttachVrcParameterDriverReset(stDissOn, combinedResetNames);

            bool hasFallbackSibs = isFallback && fallbackSiblings != null && fallbackSiblings.Count > 0;
            if (isFallback && !hasFallbackSibs)
            {
                var tSpawnAlwaysOn = stInitSpawn.AddTransition(stInitOn);
                tSpawnAlwaysOn.hasExitTime = true; tSpawnAlwaysOn.exitTime = 1f; tSpawnAlwaysOn.duration = 0f;
            }
            else
            {
                var tSpawnOn = stInitSpawn.AddTransition(stInitOn);
                tSpawnOn.hasExitTime = true; tSpawnOn.exitTime = 1f; tSpawnOn.duration = 0f;
                AddParamActiveCondition(tSpawnOn, paramName, pType);

                if (hasFallbackSibs)
                {
                    var tSpawnRevOn = stInitSpawn.AddTransition(stInitOn);
                    tSpawnRevOn.hasExitTime = true; tSpawnRevOn.exitTime = 1f; tSpawnRevOn.duration = 0f;
                    AddParamInactiveCondition(tSpawnRevOn, paramName, pType);
                    foreach (var sib in fallbackSiblings)
                        AddParamInactiveCondition(tSpawnRevOn, sib.paramName, sib.paramType);

                    foreach (var sib in fallbackSiblings)
                    {
                        var tSpawnSibOff = stInitSpawn.AddTransition(stInitOff);
                        tSpawnSibOff.hasExitTime = true; tSpawnSibOff.exitTime = 1f; tSpawnSibOff.duration = 0f;
                        AddParamInactiveCondition(tSpawnSibOff, paramName, pType);
                        AddParamActiveCondition(tSpawnSibOff, sib.paramName, sib.paramType);
                    }
                }
                else
                {
                    var tSpawnOff = stInitSpawn.AddTransition(stInitOff);
                    tSpawnOff.hasExitTime = true; tSpawnOff.exitTime = 1f; tSpawnOff.duration = 0f;
                    AddParamInactiveCondition(tSpawnOff, paramName, pType);
                }
            }

            var tStartOn = stInitOff.AddTransition(stDissOn); tStartOn.hasExitTime = false; tStartOn.duration = 0f; AddParamActiveCondition(tStartOn, paramName, pType);
            if (hasFallbackSibs)
            {
                var tRevStartOn = stInitOff.AddTransition(stDissOn);
                tRevStartOn.hasExitTime = false; tRevStartOn.duration = 0f;
                foreach (var sib in fallbackSiblings)
                    AddParamInactiveCondition(tRevStartOn, sib.paramName, sib.paramType);
            }
            var tFinishOn = stDissOn.AddTransition(stInitOn); tFinishOn.hasExitTime = true; tFinishOn.exitTime = 1f; tFinishOn.duration = 0f;
            var tFinishOff = stDissOff.AddTransition(stInitOff); tFinishOff.hasExitTime = true; tFinishOff.exitTime = 1f; tFinishOff.duration = 0f;
            var tIntOn = stDissOff.AddTransition(stDissOn); tIntOn.hasExitTime = false; tIntOn.duration = 0f;
            if (!hasFallbackSibs)
            {
                AddParamActiveCondition(tIntOn, paramName, pType);
            }
            else
            {
                foreach (var sib in fallbackSiblings)
                    AddParamInactiveCondition(tIntOn, sib.paramName, sib.paramType);
            }

            if (!isFallback)
            {
                var tIntOff = stDissOn.AddTransition(stDissOff); tIntOff.hasExitTime = false; tIntOff.duration = 0f; AddParamInactiveCondition(tIntOff, paramName, pType);
                var tStartOff = stInitOn.AddTransition(stDissOff); tStartOff.hasExitTime = false; tStartOff.duration = 0f; AddParamInactiveCondition(tStartOff, paramName, pType);
            }
            else if (hasFallbackSibs)
            {
                foreach (var sib in fallbackSiblings)
                {
                    var tIntOff = stDissOn.AddTransition(stDissOff); tIntOff.hasExitTime = false; tIntOff.duration = 0f;
                    AddParamInactiveCondition(tIntOff, paramName, pType);
                    AddParamActiveCondition(tIntOff, sib.paramName, sib.paramType);

                    var tStartOff = stInitOn.AddTransition(stDissOff); tStartOff.hasExitTime = false; tStartOff.duration = 0f;
                    AddParamInactiveCondition(tStartOff, paramName, pType);
                    AddParamActiveCondition(tStartOff, sib.paramName, sib.paramType);
                }
            }
        }

        private static void EnsureTypedResetParamsExist(
            AnimatorController ctrl,
            List<(string paramName, AnimatorControllerParameterType paramType)> targets)
        {
            if (ctrl == null || targets == null) return;
            foreach (var t in targets)
            {
                if (string.IsNullOrEmpty(t.paramName)) continue;
                if (!ctrl.parameters.Any(p => p.name == t.paramName))
                {
                    ctrl.AddParameter(new AnimatorControllerParameter
                    {
                        name = t.paramName,
                        type = t.paramType
                    });
                }
            }
        }

        private static void AddToggleLayer(
            AnimatorController ctrl,
            int layerIdx,
            string paramName,
            bool defaultOn,
            AnimationClip onClip,
            AnimationClip offClip,
            List<string> mutualResetParams = null,
            bool isFallback = false,
            List<(string paramName, AnimatorControllerParameterType paramType)> fallbackSiblings = null,
            List<(string paramName, AnimatorControllerParameterType paramType)> typedTurnOffParams = null,
            bool isFloatParam = false,
            float defaultFloatVal = 0f,
            string steadyStateBoolParam = null)
        {
            var pType = isFloatParam ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool;
            if (!ctrl.parameters.Any(p => p.name == paramName))
            {
                ctrl.AddParameter(new AnimatorControllerParameter
                {
                    name = paramName,
                    type = pType,
                    defaultBool = !isFloatParam && defaultOn,
                    defaultFloat = isFloatParam && defaultOn ? defaultFloatVal : 0f
                });
            }

            if (isFallback && fallbackSiblings != null && fallbackSiblings.Count > 0)
                EnsureDriverConditionParamsExist(ctrl, fallbackSiblings);

            var sm = new AnimatorStateMachine { name = $"RadialToggle_{paramName}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stOff = sm.AddState("OFF", new Vector3(240, 60, 0));
            stOff.motion = offClip; stOff.writeDefaultValues = false;
            var stOn = sm.AddState("ON", new Vector3(240, 160, 0));
            stOn.motion = onClip; stOn.writeDefaultValues = false;
            sm.defaultState = defaultOn ? stOn : stOff;

            if (!string.IsNullOrEmpty(steadyStateBoolParam))
            {
                if (!ctrl.parameters.Any(p => p.name == steadyStateBoolParam))
                    ctrl.AddParameter(new AnimatorControllerParameter { name = steadyStateBoolParam, type = AnimatorControllerParameterType.Bool, defaultBool = defaultOn });
                TryAttachVrcParameterDriverSet(stOn, steadyStateBoolParam, 1f);
                TryAttachVrcParameterDriverSet(stOff, steadyStateBoolParam, 0f);
            }

            var combinedResetNames = new List<string>();
            if (mutualResetParams != null && mutualResetParams.Count > 0)
            {
                foreach (var rp in mutualResetParams)
                {
                    if (string.IsNullOrEmpty(rp)) continue;
                    if (!ctrl.parameters.Any(p => p.name == rp))
                        ctrl.AddParameter(new AnimatorControllerParameter { name = rp, type = AnimatorControllerParameterType.Bool, defaultBool = false });
                    if (!combinedResetNames.Contains(rp))
                        combinedResetNames.Add(rp);
                }
            }
            if (typedTurnOffParams != null && typedTurnOffParams.Count > 0)
            {
                EnsureTypedResetParamsExist(ctrl, typedTurnOffParams);
                foreach (var tp in typedTurnOffParams)
                {
                    if (!string.IsNullOrEmpty(tp.paramName) && !combinedResetNames.Contains(tp.paramName))
                        combinedResetNames.Add(tp.paramName);
                }
            }
            if (combinedResetNames.Count > 0)
                TryAttachVrcParameterDriverReset(stOn, combinedResetNames);

            var t1 = stOff.AddTransition(stOn); t1.hasExitTime = false; t1.duration = 0f; AddParamActiveCondition(t1, paramName, pType);
            if (!isFallback)
            {
                var t2 = stOn.AddTransition(stOff); t2.hasExitTime = false; t2.duration = 0f; AddParamInactiveCondition(t2, paramName, pType);
            }
            else if (fallbackSiblings != null && fallbackSiblings.Count > 0)
            {
                foreach (var sib in fallbackSiblings)
                {
                    var t2 = stOn.AddTransition(stOff); t2.hasExitTime = false; t2.duration = 0f;
                    AddParamInactiveCondition(t2, paramName, pType);
                    AddParamActiveCondition(t2, sib.paramName, sib.paramType);
                }
            }
        }

        private static void TryAttachVrcParameterDriverReset(AnimatorState state, List<string> paramsToResetToZero)
        {
            if (state == null || paramsToResetToZero == null || paramsToResetToZero.Count == 0) return;
            Type driverType = FindType("VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver") ?? FindType("VRCAvatarParameterDriver");
            if (driverType == null) return;

            var driver = state.AddStateMachineBehaviour(driverType);
            if (driver == null) return;

            var so = new SerializedObject(driver);
            var localOnlyProp = so.FindProperty("localOnly");
            if (localOnlyProp != null && localOnlyProp.propertyType == SerializedPropertyType.Boolean)
                localOnlyProp.boolValue = false;

            var paramsProp = so.FindProperty("parameters");
            if (paramsProp != null && paramsProp.isArray)
            {
                paramsProp.ClearArray();
                for (int i = 0; i < paramsToResetToZero.Count; i++)
                {
                    paramsProp.InsertArrayElementAtIndex(i);
                    var el = paramsProp.GetArrayElementAtIndex(i);
                    var typeP = el.FindPropertyRelative("type");
                    if (typeP != null) typeP.intValue = 0; // Set
                    var nameP = el.FindPropertyRelative("name");
                    if (nameP != null) nameP.stringValue = paramsToResetToZero[i];
                    var valP = el.FindPropertyRelative("value");
                    if (valP != null) valP.floatValue = 0f;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void TryAttachVrcParameterDriverSet(AnimatorState state, string paramName, float value)
        {
            if (state == null || string.IsNullOrEmpty(paramName)) return;
            Type driverType = FindType("VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver") ?? FindType("VRCAvatarParameterDriver");
            if (driverType == null) return;

            var driver = state.AddStateMachineBehaviour(driverType);
            if (driver == null) return;

            var so = new SerializedObject(driver);
            var localOnlyProp = so.FindProperty("localOnly");
            if (localOnlyProp != null && localOnlyProp.propertyType == SerializedPropertyType.Boolean)
                localOnlyProp.boolValue = false;

            var paramsProp = so.FindProperty("parameters");
            if (paramsProp != null && paramsProp.isArray)
            {
                paramsProp.ClearArray();
                paramsProp.InsertArrayElementAtIndex(0);
                var el = paramsProp.GetArrayElementAtIndex(0);
                var typeP = el.FindPropertyRelative("type");
                if (typeP != null) typeP.intValue = 0; // Set
                var nameP = el.FindPropertyRelative("name");
                if (nameP != null) nameP.stringValue = paramName;
                var valP = el.FindPropertyRelative("value");
                if (valP != null) valP.floatValue = value;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void TryAttachVrcParameterDriverSetPair(AnimatorState state, string paramA, float valA, string paramB, float valB)
        {
            if (state == null || string.IsNullOrEmpty(paramA) || string.IsNullOrEmpty(paramB)) return;
            Type driverType = FindType("VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver") ?? FindType("VRCAvatarParameterDriver");
            if (driverType == null) return;

            var driver = state.AddStateMachineBehaviour(driverType);
            if (driver == null) return;

            var so = new SerializedObject(driver);
            var localOnlyProp = so.FindProperty("localOnly");
            if (localOnlyProp != null && localOnlyProp.propertyType == SerializedPropertyType.Boolean)
                localOnlyProp.boolValue = false;

            var paramsProp = so.FindProperty("parameters");
            if (paramsProp != null && paramsProp.isArray)
            {
                paramsProp.ClearArray();
                void AddSetEntry(int idx, string pName, float pVal)
                {
                    paramsProp.InsertArrayElementAtIndex(idx);
                    var el = paramsProp.GetArrayElementAtIndex(idx);
                    var typeP = el.FindPropertyRelative("type");
                    if (typeP != null) typeP.intValue = 0; // Set
                    var nameP = el.FindPropertyRelative("name");
                    if (nameP != null) nameP.stringValue = pName;
                    var valP = el.FindPropertyRelative("value");
                    if (valP != null) valP.floatValue = pVal;
                }
                AddSetEntry(0, paramA, valA);
                AddSetEntry(1, paramB, valB);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void TryAttachVrcParameterDriverCopy(AnimatorState state, string sourceParam, string destParam)
        {
            if (state == null || string.IsNullOrEmpty(sourceParam) || string.IsNullOrEmpty(destParam)) return;
            Type driverType = FindType("VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver") ?? FindType("VRCAvatarParameterDriver");
            if (driverType == null) return;

            var driver = state.AddStateMachineBehaviour(driverType);
            if (driver == null) return;

            var so = new SerializedObject(driver);
            var localOnlyProp = so.FindProperty("localOnly");
            if (localOnlyProp != null && localOnlyProp.propertyType == SerializedPropertyType.Boolean)
                localOnlyProp.boolValue = false;

            var paramsProp = so.FindProperty("parameters");
            if (paramsProp != null && paramsProp.isArray)
            {
                paramsProp.ClearArray();
                paramsProp.InsertArrayElementAtIndex(0);
                var el = paramsProp.GetArrayElementAtIndex(0);
                var typeP = el.FindPropertyRelative("type");
                if (typeP != null) typeP.intValue = 3; // ChangeType.Copy
                var srcP = el.FindPropertyRelative("source");
                if (srcP != null) srcP.stringValue = sourceParam;
                var nameP = el.FindPropertyRelative("name");
                if (nameP != null) nameP.stringValue = destParam;
                var convP = el.FindPropertyRelative("convertRange");
                if (convP != null) convP.boolValue = false;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AddIntFallbackDriverLayer(AnimatorController ctrl, int layerIdx, string intParamName, int fallbackVal, AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(intParamName) || fallbackVal <= 0) return;
            if (!ctrl.parameters.Any(p => p.name == intParamName))
                ctrl.AddParameter(new AnimatorControllerParameter { name = intParamName, type = AnimatorControllerParameterType.Int, defaultInt = fallbackVal });

            var sm = new AnimatorStateMachine { name = $"RadialFallback_{intParamName}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stWatch = sm.AddState("Watch", new Vector3(240, 60, 0));
            stWatch.motion = emptyClip; stWatch.writeDefaultValues = false;
            var stForce = sm.AddState("ForceDefault", new Vector3(240, 160, 0));
            stForce.motion = emptyClip; stForce.writeDefaultValues = false;
            sm.defaultState = stWatch;

            TryAttachVrcParameterDriverSet(stForce, intParamName, fallbackVal);

            var tToForce = stWatch.AddTransition(stForce);
            tToForce.hasExitTime = false; tToForce.duration = 0f;
            tToForce.AddCondition(AnimatorConditionMode.Equals, 0, intParamName);

            var tBack = stForce.AddTransition(stWatch);
            tBack.hasExitTime = false; tBack.duration = 0f;
            tBack.AddCondition(AnimatorConditionMode.NotEqual, 0, intParamName);

            var tBackExit = stForce.AddTransition(stWatch);
            tBackExit.hasExitTime = true; tBackExit.exitTime = 0.05f; tBackExit.duration = 0f;
        }

        private static void AddClothingFallbackDriverLayer(
            AnimatorController ctrl,
            int layerIdx,
            string safeFolderKey,
            string fbParam,
            AnimatorControllerParameterType fbParamType,
            int fbTargetIntVal,
            float fbTargetFloatVal,
            string fbCopyFromSourceParam,
            List<(string paramName, AnimatorControllerParameterType paramType)> siblingConds,
            AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(fbParam)) return;
            if (!ctrl.parameters.Any(p => p.name == fbParam))
            {
                ctrl.AddParameter(new AnimatorControllerParameter
                {
                    name = fbParam,
                    type = fbParamType,
                    defaultBool = fbParamType == AnimatorControllerParameterType.Bool,
                    defaultInt = fbParamType == AnimatorControllerParameterType.Int ? fbTargetIntVal : 0,
                    defaultFloat = fbParamType == AnimatorControllerParameterType.Float ? fbTargetFloatVal : 0f
                });
            }

            var sm = new AnimatorStateMachine { name = $"RadialFallbackCloth_{safeFolderKey}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stWatch = sm.AddState("Watch", new Vector3(240, 60, 0));
            stWatch.motion = emptyClip; stWatch.writeDefaultValues = false;
            var stForce = sm.AddState("ForceDefault", new Vector3(240, 160, 0));
            stForce.motion = emptyClip; stForce.writeDefaultValues = false;
            sm.defaultState = stWatch;

            if (fbParamType == AnimatorControllerParameterType.Float && !string.IsNullOrEmpty(fbCopyFromSourceParam))
            {
                if (!ctrl.parameters.Any(p => p.name == fbCopyFromSourceParam))
                {
                    ctrl.AddParameter(new AnimatorControllerParameter
                    {
                        name = fbCopyFromSourceParam,
                        type = AnimatorControllerParameterType.Float,
                        defaultFloat = fbTargetFloatVal
                    });
                }
                TryAttachVrcParameterDriverCopy(stForce, fbCopyFromSourceParam, fbParam);
            }
            else if (fbParamType == AnimatorControllerParameterType.Float)
            {
                TryAttachVrcParameterDriverSet(stForce, fbParam, fbTargetFloatVal);
            }
            else
            {
                TryAttachVrcParameterDriverSet(stForce, fbParam, fbParamType == AnimatorControllerParameterType.Int ? fbTargetIntVal : 1f);
            }

            var tToForce = stWatch.AddTransition(stForce);
            tToForce.hasExitTime = false; tToForce.duration = 0f;
            AddParamInactiveCondition(tToForce, fbParam, fbParamType);

            if (siblingConds != null && siblingConds.Count > 0)
            {
                EnsureDriverConditionParamsExist(ctrl, siblingConds);
                foreach (var sc in siblingConds)
                    AddParamInactiveCondition(tToForce, sc.paramName, sc.paramType);
            }

            var tBack = stForce.AddTransition(stWatch);
            tBack.hasExitTime = false; tBack.duration = 0f;
            AddParamActiveCondition(tBack, fbParam, fbParamType);

            var tBackExit = stForce.AddTransition(stWatch);
            tBackExit.hasExitTime = true; tBackExit.exitTime = 0.05f; tBackExit.duration = 0f;
        }

        /// <summary>
        /// Запрещает fallback-вещи/наряду в «Меню одежды» переходить в OFF/Dissolve_OFF при повторном клике по себе,
        /// пока НИ ОДНА другая вещь в папке не включена: наряд остаётся 100% статичным (без перезапуска анимации),
        /// а при переключении на другой наряд пула или включении другой вещи в папке — свободно снимается!
        /// </summary>
        private static void PatchClothingFallbackOffTransitions(
            AnimatorController ctrl,
            string fbParam,
            AnimatorControllerParameterType fbParamType,
            int fbTargetVal,
            List<(string paramName, AnimatorControllerParameterType paramType)> siblingConds)
        {
            if (ctrl == null || string.IsNullOrEmpty(fbParam)) return;
            EnsureDriverConditionParamsExist(ctrl, siblingConds);
            string safeFbParam = RadialRichTextUtility.SanitizeFileName(fbParam);
            bool fbIsInt = fbParamType == AnimatorControllerParameterType.Int;

            foreach (var layer in ctrl.layers)
            {
                if (layer?.stateMachine?.states == null) continue;
                string ln = layer.name ?? string.Empty;
                if (ln.StartsWith("RadialFallback", StringComparison.Ordinal)) continue;
                if (ln.IndexOf(fbParam, StringComparison.Ordinal) < 0 &&
                    (string.IsNullOrEmpty(safeFbParam) || ln.IndexOf(safeFbParam, StringComparison.Ordinal) < 0))
                    continue;

                foreach (var cs in layer.stateMachine.states)
                {
                    var st = cs.state;
                    if (st == null || st.transitions == null) continue;
                    string sn = st.name ?? string.Empty;
                    bool isVisibleSource =
                        sn == "Init_ON" || sn == "Dissolve_ON" || sn == "ON" ||
                        (fbIsInt && (sn.StartsWith($"Idle_{fbTargetVal}_", StringComparison.Ordinal) ||
                                     sn.StartsWith($"Play_{fbTargetVal}_", StringComparison.Ordinal)));
                    if (!isVisibleSource) continue;

                    var notEqToPatch = new List<AnimatorStateTransition>();
                    var zeroEqToPatch = new List<AnimatorStateTransition>();

                    foreach (var tr in st.transitions)
                    {
                        if (tr == null || tr.destinationState == null || tr.hasExitTime) continue;
                        string dn = tr.destinationState.name ?? string.Empty;
                        bool isOffDest =
                            dn == "Dissolve_OFF" || dn == "OFF" ||
                            (fbIsInt && dn.StartsWith("Play_0_", StringComparison.Ordinal));
                        if (!isOffDest) continue;

                        if (!fbIsInt)
                        {
                            bool isSingleInactive = tr.conditions != null && tr.conditions.Length == 1 &&
                                tr.conditions[0].parameter == fbParam &&
                                ((fbParamType == AnimatorControllerParameterType.Bool && tr.conditions[0].mode == AnimatorConditionMode.IfNot) ||
                                 (fbParamType == AnimatorControllerParameterType.Float && tr.conditions[0].mode == AnimatorConditionMode.Less));
                            if (isSingleInactive)
                                zeroEqToPatch.Add(tr);
                        }
                        else if (tr.conditions != null && tr.conditions.Length > 0)
                        {
                            bool hasEqZero = tr.conditions.Any(c =>
                                c.parameter == fbParam &&
                                c.mode == AnimatorConditionMode.Equals &&
                                Mathf.RoundToInt(c.threshold) == 0);
                            bool hasSibCond = siblingConds != null && siblingConds.Any(sc =>
                                tr.conditions.Any(c => c.parameter == sc.paramName));
                            if (hasEqZero && !hasSibCond)
                            {
                                zeroEqToPatch.Add(tr);
                                continue;
                            }

                            bool hasNotEqTarget = tr.conditions.Any(c =>
                                c.parameter == fbParam &&
                                c.mode == AnimatorConditionMode.NotEqual &&
                                Mathf.RoundToInt(c.threshold) == fbTargetVal);
                            bool hasNotEqZero = tr.conditions.Any(c =>
                                c.parameter == fbParam &&
                                c.mode == AnimatorConditionMode.NotEqual &&
                                Mathf.RoundToInt(c.threshold) == 0);
                            if (hasNotEqTarget && !hasNotEqZero)
                            {
                                notEqToPatch.Add(tr);
                            }
                        }
                    }

                    void AddSiblingTriggeredZeroTransitions(AnimatorStateTransition srcTr, AnimatorState dest)
                    {
                        if (siblingConds == null || siblingConds.Count == 0) return;
                        foreach (var sib in siblingConds)
                        {
                            var nt = st.AddTransition(dest);
                            nt.hasExitTime = false;
                            nt.duration = 0f;
                            AddParamInactiveCondition(nt, fbParam, fbParamType);
                            AddParamActiveCondition(nt, sib.paramName, sib.paramType);
                        }
                    }

                    foreach (var oldTr in zeroEqToPatch)
                    {
                        var dest = oldTr.destinationState;
                        st.RemoveTransition(oldTr);
                        AddSiblingTriggeredZeroTransitions(oldTr, dest);
                    }

                    foreach (var oldTr in notEqToPatch)
                    {
                        var dest = oldTr.destinationState;
                        var origConds = oldTr.conditions;
                        st.RemoveTransition(oldTr);

                        var nonZeroTr = st.AddTransition(dest);
                        nonZeroTr.hasExitTime = false;
                        nonZeroTr.duration = 0f;
                        if (origConds != null)
                        {
                            foreach (var c in origConds)
                                nonZeroTr.AddCondition(c.mode, c.threshold, c.parameter);
                        }
                        nonZeroTr.AddCondition(AnimatorConditionMode.NotEqual, 0f, fbParam);

                        AddSiblingTriggeredZeroTransitions(oldTr, dest);
                    }
                }
            }
        }

        private static void AddHideOthersOverrideLayer(AnimatorController ctrl, string paramName, bool defaultOn, AnimationClip hideClip, AnimationClip emptyClip, bool isFloatParam = false)
        {
            var sm = new AnimatorStateMachine { name = $"RadialHideOthers_{paramName}" };
            AddLayerToController(ctrl, 1, sm.name, sm);

            var stPass = sm.AddState("Passthrough_RestorePrevious", new Vector3(240, 60, 0));
            stPass.motion = emptyClip; stPass.writeDefaultValues = false;
            var stHide = sm.AddState("Hide_Conflicting", new Vector3(240, 160, 0));
            stHide.motion = hideClip; stHide.writeDefaultValues = false;
            sm.defaultState = defaultOn ? stHide : stPass;

            var pt = isFloatParam ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool;
            var t1 = stPass.AddTransition(stHide); t1.hasExitTime = false; t1.duration = 0f; AddParamActiveCondition(t1, paramName, pt);
            var t2 = stHide.AddTransition(stPass); t2.hasExitTime = false; t2.duration = 0f; AddParamInactiveCondition(t2, paramName, pt);
        }

        private static void AddEnableOthersOverrideLayer(
            AnimatorController ctrl,
            string paramName,
            AnimatorControllerParameterType paramType,
            int matchIntVal,
            bool defaultOn,
            AnimationClip enableClip,
            AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(paramName) || enableClip == null) return;
            if (!ctrl.parameters.Any(p => p.name == paramName))
                ctrl.AddParameter(new AnimatorControllerParameter { name = paramName, type = paramType });

            string layerName = (paramType == AnimatorControllerParameterType.Int && matchIntVal > 0)
                ? $"RadialEnableOthers_{paramName}_{matchIntVal}"
                : $"RadialEnableOthers_{paramName}";
            var sm = new AnimatorStateMachine { name = layerName };
            AddLayerToController(ctrl, 1, sm.name, sm);

            var stPass = sm.AddState("Passthrough_RestorePrevious", new Vector3(240, 60, 0));
            stPass.motion = emptyClip; stPass.writeDefaultValues = false;
            var stEnable = sm.AddState("Enable_Linked", new Vector3(240, 160, 0));
            stEnable.motion = enableClip; stEnable.writeDefaultValues = false;
            sm.defaultState = defaultOn ? stEnable : stPass;

            var t1 = stPass.AddTransition(stEnable); t1.hasExitTime = false; t1.duration = 0f;
            var t2 = stEnable.AddTransition(stPass); t2.hasExitTime = false; t2.duration = 0f;
            if (paramType == AnimatorControllerParameterType.Int && matchIntVal > 0)
            {
                t1.AddCondition(AnimatorConditionMode.Equals, matchIntVal, paramName);
                t2.AddCondition(AnimatorConditionMode.NotEqual, matchIntVal, paramName);
            }
            else
            {
                AddParamActiveCondition(t1, paramName, paramType);
                AddParamInactiveCondition(t2, paramName, paramType);
            }
        }

        private static void AddEnableWithParamLayer(
            AnimatorController ctrl,
            string srcParam,
            AnimatorControllerParameterType srcType,
            int srcMatchIntVal,
            string dstParam,
            AnimatorControllerParameterType dstType,
            float dstOnVal,
            AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(srcParam) || string.IsNullOrEmpty(dstParam)) return;
            if (string.Equals(srcParam, dstParam, StringComparison.Ordinal)) return;

            if (!ctrl.parameters.Any(p => p.name == srcParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = srcParam, type = srcType });
            if (!ctrl.parameters.Any(p => p.name == dstParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = dstParam, type = dstType });

            string srcSafe = RadialRichTextUtility.SanitizeFileName(srcParam);
            string dstSafe = RadialRichTextUtility.SanitizeFileName(dstParam);
            string layerName = (srcType == AnimatorControllerParameterType.Int && srcMatchIntVal > 0)
                ? $"RadialEnableWith_{srcSafe}_{srcMatchIntVal}_{dstSafe}"
                : $"RadialEnableWith_{srcSafe}_{dstSafe}";

            var sm = new AnimatorStateMachine { name = layerName };
            AddLayerToController(ctrl, 1, sm.name, sm);

            // Always start in Idle_SrcOff so if src spawns active, Idle -> Enable fires OnStateEnter Driver on Frame 0!
            var stIdle = sm.AddState("Idle_SrcOff", new Vector3(240, 40, 0));
            stIdle.motion = emptyClip; stIdle.writeDefaultValues = false;
            var stEnable = sm.AddState("Enable_BySrc", new Vector3(120, 170, 0));
            stEnable.motion = emptyClip; stEnable.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stEnable, dstParam, dstOnVal);
            var stDisable = sm.AddState("Disable_BySrc", new Vector3(120, 290, 0));
            stDisable.motion = emptyClip; stDisable.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stDisable, dstParam, 0f);
            var stHold = sm.AddState("Hold_WasAlreadyOn", new Vector3(380, 170, 0));
            stHold.motion = emptyClip; stHold.writeDefaultValues = false;
            var stReEnable = sm.AddState("ReEnable_BySrc", new Vector3(-120, 170, 0));
            stReEnable.motion = emptyClip; stReEnable.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stReEnable, dstParam, dstOnVal);

            sm.defaultState = stIdle;

            void AddSrcActive(AnimatorStateTransition tr)
            {
                if (srcType == AnimatorControllerParameterType.Int && srcMatchIntVal > 0)
                    tr.AddCondition(AnimatorConditionMode.Equals, srcMatchIntVal, srcParam);
                else
                    AddParamActiveCondition(tr, srcParam, srcType);
            }

            void AddSrcInactive(AnimatorStateTransition tr)
            {
                if (srcType == AnimatorControllerParameterType.Int && srcMatchIntVal > 0)
                    tr.AddCondition(AnimatorConditionMode.NotEqual, srcMatchIntVal, srcParam);
                else
                    AddParamInactiveCondition(tr, srcParam, srcType);
            }

            void AddDstActive(AnimatorStateTransition tr)
            {
                int dstInt = Mathf.RoundToInt(dstOnVal);
                if (dstType == AnimatorControllerParameterType.Int && dstInt > 0)
                    tr.AddCondition(AnimatorConditionMode.Equals, dstInt, dstParam);
                else
                    AddParamActiveCondition(tr, dstParam, dstType);
            }

            void AddDstInactive(AnimatorStateTransition tr)
            {
                int dstInt = Mathf.RoundToInt(dstOnVal);
                if (dstType == AnimatorControllerParameterType.Int && dstInt > 0)
                    tr.AddCondition(AnimatorConditionMode.NotEqual, dstInt, dstParam);
                else
                    AddParamInactiveCondition(tr, dstParam, dstType);
            }

            var tIdleToEn = stIdle.AddTransition(stEnable); tIdleToEn.hasExitTime = false; tIdleToEn.duration = 0f;
            AddSrcActive(tIdleToEn);
            AddDstInactive(tIdleToEn);

            var tIdleToHold = stIdle.AddTransition(stHold); tIdleToHold.hasExitTime = false; tIdleToHold.duration = 0f;
            AddSrcActive(tIdleToHold);
            AddDstActive(tIdleToHold);

            var tEnToDis = stEnable.AddTransition(stDisable); tEnToDis.hasExitTime = false; tEnToDis.duration = 0f;
            AddSrcInactive(tEnToDis);
            AddDstActive(tEnToDis);

            var tEnToIdle = stEnable.AddTransition(stIdle); tEnToIdle.hasExitTime = false; tEnToIdle.duration = 0f;
            AddSrcInactive(tEnToIdle);
            AddDstInactive(tEnToIdle);

            // Пока src активен (например, gigatec_hand ON), нельзя сбросить dst (gigatec) в 0 — возвращаем на первый наряд!
            var tEnToReEn = stEnable.AddTransition(stReEnable); tEnToReEn.hasExitTime = false; tEnToReEn.duration = 0f;
            AddSrcActive(tEnToReEn);
            AddDstInactive(tEnToReEn);

            var tReEnToEnFast = stReEnable.AddTransition(stEnable); tReEnToEnFast.hasExitTime = false; tReEnToEnFast.duration = 0f;
            AddSrcActive(tReEnToEnFast);
            AddDstActive(tReEnToEnFast);

            var tReEnToEnSafe = stReEnable.AddTransition(stEnable); tReEnToEnSafe.hasExitTime = true; tReEnToEnSafe.exitTime = 0.05f; tReEnToEnSafe.duration = 0f;
            AddSrcActive(tReEnToEnSafe);

            var tReEnToDis = stReEnable.AddTransition(stDisable); tReEnToDis.hasExitTime = false; tReEnToDis.duration = 0f;
            AddSrcInactive(tReEnToDis);
            AddDstActive(tReEnToDis);

            var tReEnToIdle = stReEnable.AddTransition(stIdle); tReEnToIdle.hasExitTime = false; tReEnToIdle.duration = 0f;
            AddSrcInactive(tReEnToIdle);
            AddDstInactive(tReEnToIdle);

            var tDisToIdleFast = stDisable.AddTransition(stIdle); tDisToIdleFast.hasExitTime = false; tDisToIdleFast.duration = 0f;
            AddSrcInactive(tDisToIdleFast);
            AddDstInactive(tDisToIdleFast);

            var tDisToIdleSafe = stDisable.AddTransition(stIdle); tDisToIdleSafe.hasExitTime = true; tDisToIdleSafe.exitTime = 0.1f; tDisToIdleSafe.duration = 0f;

            var tHoldToIdle = stHold.AddTransition(stIdle); tHoldToIdle.hasExitTime = false; tHoldToIdle.duration = 0f;
            AddSrcInactive(tHoldToIdle);
        }

        private static void AddPhysBoneTriggerLayer(AnimatorController ctrl, string targetBoolParam, string stretchParam, AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(targetBoolParam) || string.IsNullOrEmpty(stretchParam)) return;
            if (!ctrl.parameters.Any(p => p.name == targetBoolParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = targetBoolParam, type = AnimatorControllerParameterType.Bool });
            if (!ctrl.parameters.Any(p => p.name == stretchParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = stretchParam, type = AnimatorControllerParameterType.Float });

            var sm = new AnimatorStateMachine { name = $"RadialPB_{targetBoolParam}" };
            AddLayerToController(ctrl, ctrl.layers.Length, sm.name, sm);

            var stWait = sm.AddState("Wait", new Vector3(240, 60, 0));
            stWait.motion = emptyClip; stWait.writeDefaultValues = false;
            var stOn = sm.AddState("Toggle_ON", new Vector3(120, 180, 0));
            stOn.motion = emptyClip; stOn.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stOn, targetBoolParam, 1f);
            var stOff = sm.AddState("Toggle_OFF", new Vector3(360, 180, 0));
            stOff.motion = emptyClip; stOff.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stOff, targetBoolParam, 0f);
            sm.defaultState = stWait;

            var tOn = stWait.AddTransition(stOn); tOn.hasExitTime = false; tOn.duration = 0f;
            tOn.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
            tOn.AddCondition(AnimatorConditionMode.IfNot, 0f, targetBoolParam);

            var tOff = stWait.AddTransition(stOff); tOff.hasExitTime = false; tOff.duration = 0f;
            tOff.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
            tOff.AddCondition(AnimatorConditionMode.If, 0f, targetBoolParam);

            var tBackOn = stOn.AddTransition(stWait); tBackOn.hasExitTime = false; tBackOn.duration = 0f;
            tBackOn.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);

            var tBackOff = stOff.AddTransition(stWait); tBackOff.hasExitTime = false; tBackOff.duration = 0f;
            tBackOff.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);
        }

        private static void AddPhysBoneIntTriggerLayer(
            AnimatorController ctrl,
            string intParamName,
            int targetVal,
            string stretchParam,
            AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(intParamName) || targetVal <= 0 || string.IsNullOrEmpty(stretchParam)) return;
            if (!ctrl.parameters.Any(p => p.name == intParamName))
                ctrl.AddParameter(new AnimatorControllerParameter { name = intParamName, type = AnimatorControllerParameterType.Int });
            if (!ctrl.parameters.Any(p => p.name == stretchParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = stretchParam, type = AnimatorControllerParameterType.Float });

            var sm = new AnimatorStateMachine { name = $"RadialPB_{intParamName}_{targetVal}" };
            AddLayerToController(ctrl, ctrl.layers.Length, sm.name, sm);

            var stWait = sm.AddState("Wait", new Vector3(240, 60, 0));
            stWait.motion = emptyClip; stWait.writeDefaultValues = false;
            var stOn = sm.AddState("Toggle_ON", new Vector3(120, 180, 0));
            stOn.motion = emptyClip; stOn.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stOn, intParamName, targetVal);
            var stOff = sm.AddState("Toggle_OFF", new Vector3(360, 180, 0));
            stOff.motion = emptyClip; stOff.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stOff, intParamName, 0f);
            sm.defaultState = stWait;

            var tOn = stWait.AddTransition(stOn); tOn.hasExitTime = false; tOn.duration = 0f;
            tOn.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
            tOn.AddCondition(AnimatorConditionMode.NotEqual, targetVal, intParamName);

            var tOff = stWait.AddTransition(stOff); tOff.hasExitTime = false; tOff.duration = 0f;
            tOff.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
            tOff.AddCondition(AnimatorConditionMode.Equals, targetVal, intParamName);

            var tBackOn = stOn.AddTransition(stWait); tBackOn.hasExitTime = false; tBackOn.duration = 0f;
            tBackOn.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);

            var tBackOff = stOff.AddTransition(stWait); tBackOff.hasExitTime = false; tBackOff.duration = 0f;
            tBackOff.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);
        }

        private static void AddPhysBoneRadialCycleLayer(
            AnimatorController ctrl,
            string floatParam,
            string stretchParam,
            int colorCount,
            bool isFallback,
            string lastValParam,
            AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(floatParam) || string.IsNullOrEmpty(stretchParam)) return;
            if (!ctrl.parameters.Any(p => p.name == floatParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = floatParam, type = AnimatorControllerParameterType.Float });
            if (!ctrl.parameters.Any(p => p.name == stretchParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = stretchParam, type = AnimatorControllerParameterType.Float });
            if (isFallback && !string.IsNullOrEmpty(lastValParam) && !ctrl.parameters.Any(p => p.name == lastValParam))
            {
                ctrl.AddParameter(new AnimatorControllerParameter
                {
                    name = lastValParam,
                    type = AnimatorControllerParameterType.Float,
                    defaultFloat = ComputeRadialColorDefaultOnFloat(colorCount)
                });
            }

            int n = Mathf.Max(2, colorCount);
            float t0 = RadialMatSwapActiveThreshold;
            float step = (1f - t0) / n;

            var sm = new AnimatorStateMachine { name = $"RadialPB_{floatParam}" };
            AddLayerToController(ctrl, ctrl.layers.Length, sm.name, sm);

            var stWait = sm.AddState("Wait", new Vector3(260, 40, 0));
            stWait.motion = emptyClip; stWait.writeDefaultValues = false;
            sm.defaultState = stWait;

            // OFF (< 0.005) -> Сектор #0 (Базовый)
            var stTo0 = sm.AddState("Step_To_0", new Vector3(80, 180, 0));
            stTo0.motion = emptyClip; stTo0.writeDefaultValues = false;
            TryAttachVrcParameterDriverSet(stTo0, floatParam, ComputeRadialColorSectorMidpoint(n, 0));
            var tr0 = stWait.AddTransition(stTo0); tr0.hasExitTime = false; tr0.duration = 0f;
            tr0.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
            tr0.AddCondition(AnimatorConditionMode.Less, t0, floatParam);
            var tr0Back = stTo0.AddTransition(stWait); tr0Back.hasExitTime = false; tr0Back.duration = 0f;
            tr0Back.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);

            // Сектор #i -> Сектор #(i+1)
            for (int i = 0; i < n - 1; i++)
            {
                float lo = t0 + i * step;
                float hi = t0 + (i + 1) * step;
                var stNext = sm.AddState($"Step_To_{i + 1}", new Vector3(260 + (i + 1) * 160, 180, 0));
                stNext.motion = emptyClip; stNext.writeDefaultValues = false;
                TryAttachVrcParameterDriverSet(stNext, floatParam, ComputeRadialColorSectorMidpoint(n, i + 1));

                var trNext = stWait.AddTransition(stNext); trNext.hasExitTime = false; trNext.duration = 0f;
                trNext.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
                trNext.AddCondition(AnimatorConditionMode.Greater, lo, floatParam);
                trNext.AddCondition(AnimatorConditionMode.Less, hi, floatParam);

                var trNextBack = stNext.AddTransition(stWait); trNextBack.hasExitTime = false; trNextBack.duration = 0f;
                trNextBack.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);
            }

            // Последний сектор #(n-1) -> 0% (ВЫКЛ; если на слоте "По умолчанию", сбрасываем LastVal на сектор #0 перед установкой 0f)
            float lastLo = t0 + (n - 1) * step;
            var stToOff = sm.AddState("Step_To_Off", new Vector3(260 + n * 160, 180, 0));
            stToOff.motion = emptyClip; stToOff.writeDefaultValues = false;
            if (isFallback && !string.IsNullOrEmpty(lastValParam))
                TryAttachVrcParameterDriverSetPair(stToOff, lastValParam, ComputeRadialColorSectorMidpoint(n, 0), floatParam, 0f);
            else
                TryAttachVrcParameterDriverSet(stToOff, floatParam, 0f);

            var trOff = stWait.AddTransition(stToOff); trOff.hasExitTime = false; trOff.duration = 0f;
            trOff.AddCondition(AnimatorConditionMode.Greater, 0.6f, stretchParam);
            trOff.AddCondition(AnimatorConditionMode.Greater, lastLo, floatParam);

            var trOffBack = stToOff.AddTransition(stWait); trOffBack.hasExitTime = false; trOffBack.duration = 0f;
            trOffBack.AddCondition(AnimatorConditionMode.Less, 0.25f, stretchParam);
        }

        private static void AddRadialPuppetLayer(AnimatorController ctrl, int layerIdx, string floatParam, float default01, AnimationClip clip)
        {
            if (!ctrl.parameters.Any(p => p.name == floatParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = floatParam, type = AnimatorControllerParameterType.Float, defaultFloat = Mathf.Clamp01(default01) });

            var sm = new AnimatorStateMachine { name = $"RadialBS_{floatParam}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var st = sm.AddState("BlendShape_Radial", new Vector3(240, 80, 0));
            st.motion = clip; st.writeDefaultValues = false;
            st.timeParameterActive = true; st.timeParameter = floatParam;
            sm.defaultState = st;
        }

        private static void AddRadialFloatTurnOffDriverLayer(
            AnimatorController ctrl,
            int layerIdx,
            string floatParam,
            List<(string paramName, AnimatorControllerParameterType paramType)> targets,
            AnimationClip emptyClip)
        {
            if (ctrl == null || string.IsNullOrEmpty(floatParam) || targets == null || targets.Count == 0) return;
            if (!ctrl.parameters.Any(p => p.name == floatParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = floatParam, type = AnimatorControllerParameterType.Float });

            EnsureTypedResetParamsExist(ctrl, targets);
            var targetNames = targets
                .Where(t => !string.IsNullOrEmpty(t.paramName))
                .Select(t => t.paramName)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (targetNames.Count == 0) return;

            var sm = new AnimatorStateMachine { name = $"RadialTurnOff_{floatParam}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stIdle = sm.AddState("Idle", new Vector3(240, 60, 0));
            stIdle.motion = emptyClip; stIdle.writeDefaultValues = false;
            var stTrig = sm.AddState("Triggered", new Vector3(240, 160, 0));
            stTrig.motion = emptyClip; stTrig.writeDefaultValues = false;
            sm.defaultState = stIdle;

            TryAttachVrcParameterDriverReset(stTrig, targetNames);

            var tToTrig = stIdle.AddTransition(stTrig);
            tToTrig.hasExitTime = false; tToTrig.duration = 0f;
            tToTrig.AddCondition(AnimatorConditionMode.Greater, 0.01f, floatParam);

            var tToIdle = stTrig.AddTransition(stIdle);
            tToIdle.hasExitTime = false; tToIdle.duration = 0f;
            tToIdle.AddCondition(AnimatorConditionMode.Less, 0.01f, floatParam);
        }

        private static void AddExistingParamOverrideLayer(AnimatorController ctrl, int layerIdx, string paramName, string pTypeStr, float matchVal, AnimationClip onClip, AnimationClip offClip, string layerPrefix = "RadialEdit_")
        {
            var pt = pTypeStr == "Int" ? AnimatorControllerParameterType.Int
                : (pTypeStr == "Float" ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool);
            if (!ctrl.parameters.Any(p => p.name == paramName))
                ctrl.AddParameter(new AnimatorControllerParameter { name = paramName, type = pt });

            var sm = new AnimatorStateMachine { name = $"{layerPrefix}{RadialRichTextUtility.SanitizeFileName(paramName)}_{Mathf.RoundToInt(matchVal)}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            var stOff = sm.AddState("OFF", new Vector3(240, 60, 0));
            stOff.motion = offClip; stOff.writeDefaultValues = false;
            var stOn = sm.AddState("ON", new Vector3(240, 160, 0));
            stOn.motion = onClip; stOn.writeDefaultValues = false;
            sm.defaultState = stOff;

            var tOn = stOff.AddTransition(stOn); tOn.hasExitTime = false; tOn.duration = 0f;
            var tOff = stOn.AddTransition(stOff); tOff.hasExitTime = false; tOff.duration = 0f;

            if (pt == AnimatorControllerParameterType.Int)
            {
                int iv = Mathf.RoundToInt(matchVal);
                tOn.AddCondition(AnimatorConditionMode.Equals, iv, paramName);
                tOff.AddCondition(AnimatorConditionMode.NotEqual, iv, paramName);
            }
            else if (pt == AnimatorControllerParameterType.Float)
            {
                tOn.AddCondition(AnimatorConditionMode.Greater, 0.5f, paramName);
                tOff.AddCondition(AnimatorConditionMode.Less, 0.5f, paramName);
            }
            else
            {
                tOn.AddCondition(AnimatorConditionMode.If, 0f, paramName);
                tOff.AddCondition(AnimatorConditionMode.IfNot, 0f, paramName);
            }
        }
    }
}
#endif

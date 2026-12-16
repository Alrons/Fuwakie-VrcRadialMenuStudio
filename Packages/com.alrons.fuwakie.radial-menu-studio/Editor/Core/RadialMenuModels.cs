#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VrcRadialMenuStudio
{
    public enum RadialUiLanguage
    {
        English = 0,
        Russian = 1,
        Japanese = 2
    }

    public static class RadialLoc
    {
        public const string LangPrefsKey = "VrcRadialMenuStudio_Lang_v1";

        private static int cachedLangVal = -1;
        public static RadialUiLanguage CurrentLang
        {
            get
            {
                if (cachedLangVal < 0)
                    cachedLangVal = EditorPrefs.GetInt(LangPrefsKey, (int)RadialUiLanguage.Japanese);
                return (RadialUiLanguage)cachedLangVal;
            }
            set
            {
                cachedLangVal = (int)value;
                EditorPrefs.SetInt(LangPrefsKey, cachedLangVal);
            }
        }

        public static string Pick(string en, string ru, string jp)
        {
            switch (CurrentLang)
            {
                case RadialUiLanguage.Russian: return ru;
                case RadialUiLanguage.Japanese: return jp;
                default: return en;
            }
        }

        public static void Log(string en, string ru, string jp) =>
            Debug.Log("[Fuwakie Radial Menu] " + Pick(en, ru, jp));

        public static void LogWarning(string en, string ru, string jp) =>
            Debug.LogWarning("[Fuwakie Radial Menu] " + Pick(en, ru, jp));

        public static void LogError(string en, string ru, string jp) =>
            Debug.LogError("[Fuwakie Radial Menu] " + Pick(en, ru, jp));
    }

    public enum RadialSlotKind
    {
        Empty = 0,
        ItemOrOutfit = 1,
        BlendShapeSlider = 2,
        SubMenu = 3,
        ExistingVrcControl = 4
    }

    public enum RadialFolderMode
    {
        Clothing = 0,
        Outfits = 1
    }

    public enum RadialTransitionMode
    {
        Instant = 0,
        Dissolve = 1,
        CustomClips = 2
    }

    public enum RadialDissolveTier
    {
        Auto = 0,
        Lite = 1,
        Full = 2
    }

    public enum RadialBlendShapeControlMode
    {
        RadialSlider = 0, // Круговой ползунок 0–100% (Float, 8 бит)
        ToggleButton = 1  // Кнопка ВКЛ/ВЫКЛ (Bool, 1 бит)
    }

    [Serializable]
    public class RadialBlendShapeRule
    {
        public SkinnedMeshRenderer targetRenderer;
        public string targetRendererPath = string.Empty;
        public string blendShapeName = string.Empty;
        public float valueWhenOn = 100f;
        public float valueWhenOff = 0f;

        public SkinnedMeshRenderer ResolveRenderer(GameObject avatarRoot)
        {
            if (targetRenderer != null) return targetRenderer;
            if (avatarRoot != null && !string.IsNullOrEmpty(targetRendererPath))
            {
                Transform tr = avatarRoot.transform.Find(targetRendererPath);
                if (tr != null)
                {
                    targetRenderer = tr.GetComponent<SkinnedMeshRenderer>();
                    return targetRenderer;
                }
            }
            return null;
        }

        public RadialBlendShapeRule Clone()
        {
            return new RadialBlendShapeRule
            {
                targetRenderer = targetRenderer,
                targetRendererPath = targetRendererPath,
                blendShapeName = blendShapeName,
                valueWhenOn = valueWhenOn,
                valueWhenOff = valueWhenOff
            };
        }
    }

    [Serializable]
    public class RadialMaterialSlotEntry
    {
        public string rendererPath = string.Empty;
        public string rendererTypeName = "SkinnedMeshRenderer"; // "SkinnedMeshRenderer" or "MeshRenderer"
        public int slotIndex = 0;
        [NonSerialized] public Material material;
        public string materialGuid = string.Empty;
    }

    [Serializable]
    public class RadialMaterialVariant
    {
        public string name = "Variant";
        public List<RadialMaterialSlotEntry> entries = new List<RadialMaterialSlotEntry>();
    }

    public class RadialPhysBoneBindingInfo
    {
        public GameObject physBoneObject;
        public string parameterName;
        public string relation; // "Toggle" or "Trigger"
    }

    public class RadialParamDebugInfo
    {
        public string name;
        public string valueType; // "Bool", "Int", "Float"
        public float defaultValue;
        public bool saved;
        public bool synced;
        public string source;
        public int BitCost => !synced ? 0 : (valueType == "Bool" ? 1 : 8);
    }

    [Serializable]
    public class RadialMenuNode
    {
        public string title = "Empty";
        public RadialSlotKind slotKind = RadialSlotKind.Empty;
        public Texture2D customIcon;

        // Существующий пункт VRChat (из VRCExpressionsMenu / MA / VRCFury)
        public bool isExistingVrc = false;
        public ScriptableObject nativeSourceMenuAsset;
        public int nativeControlIndex = -1;
        public int nativeControlType = 102; // 101=Button, 102=Toggle, 103=SubMenu, 201=2Axis, 202=4Axis, 203=Radial
        public string nativeParamName = string.Empty;
        public string nativeSubParamName = string.Empty;
        public float nativeControlValue = 1f;
        public ScriptableObject nativeSubMenuAsset;
        public string nativeSourceTag = "VRChat";

        // Новый слот: Вещь / Наряд (выключен при спавне по умолчанию!)
        public List<GameObject> targetObjects = new List<GameObject>();
        public List<bool> targetObjectStates = new List<bool>();
        public bool inverseCondition = false;
        public bool defaultActiveAtSpawn = false;
        public bool isDefaultFallbackInFolder = false;

        // Режим переключения: Instant (ON/OFF), Dissolve (Basic Lite / Full Fuwakie), CustomClips
        public RadialTransitionMode transitionMode = RadialTransitionMode.Instant;
        public RadialDissolveTier dissolveTier = RadialDissolveTier.Auto;
        public string dissolvePresetId = "builtin:fire_ash";
        public bool dissolveEnableParticles = true;
        public bool dissolveEnableLaser = false;
        public float dissolveSeamOffset = 0.021f;

        // Кастомные клипы анимации (опционально: если не указаны — чистый мгновенный ON/OFF)
        public AnimationClip customOnClip;
        public AnimationClip customOffClip;

        // BlendShapes (для новых вещей/нарядов И для существующих кнопок VRChat!)
        public List<RadialBlendShapeRule> blendShapeRules = new List<RadialBlendShapeRule>();
        public bool existingMetaScanned = false;
        public bool isSaved = false;
        public List<RadialPhysBoneBindingInfo> linkedPhysBones = new List<RadialPhysBoneBindingInfo>();
        public List<GameObject> nativeLinkedObjects = new List<GameObject>();
        public List<GameObject> disabledNativeObjects = new List<GameObject>();
        public List<GameObject> bodyGuardHiddenObjects = new List<GameObject>();

        // Скрывать другие вещи или целые папки пока надето (при снятии возвращается только то, что было надето до этого!)
        public List<RadialMenuNode> hideWhileActiveMenuNodes = new List<RadialMenuNode>();
        public List<GameObject> hideWhileActiveExtraObjects = new List<GameObject>();

        // Включать другие кнопки / папки / объекты вместе с этой вещью (при снятии возвращает их обратно!)
        [NonSerialized] public List<RadialMenuNode> enableWhileActiveMenuNodes = new List<RadialMenuNode>();
        public List<string> enableWhileActiveNodeKeys = new List<string>();
        public List<GameObject> enableWhileActiveExtraObjects = new List<GameObject>();

        // Игнорировать кнопки / папки / объекты для «По умолчанию» (Default срабатывает, даже если они включены!)
        [NonSerialized] public List<RadialMenuNode> defaultIgnoreMenuNodes = new List<RadialMenuNode>();
        public List<string> defaultIgnoreNodeKeys = new List<string>();
        public List<GameObject> defaultIgnoreExtraObjects = new List<GameObject>();

        // Варианты материалов / расцветок (Кругляшок RadialPuppet, Float 0..1, +8 бит)
        public string materialSwapMenuName = string.Empty;
        public List<RadialMaterialSlotEntry> baseMaterialSnapshot = new List<RadialMaterialSlotEntry>();
        public List<RadialMaterialVariant> materialVariants = new List<RadialMaterialVariant>();
        public bool HasMaterialVariants => slotKind == RadialSlotKind.ItemOrOutfit && materialVariants != null && materialVariants.Count > 0;

        // Отдельный VRChat RadialPuppet-слайдер или Кнопка BlendShape
        public RadialBlendShapeControlMode radialControlMode = RadialBlendShapeControlMode.RadialSlider;
        public SkinnedMeshRenderer radialBlendShapeRenderer;
        public string radialBlendShapeName = string.Empty;
        public float radialMinValue = 0f;
        public float radialMaxValue = 100f;
        public float radialDefault01 = 0f;

        // Выключать другие кнопки / папки при нажатии этой кнопки (VRCAvatarParameterDriver -> 0)
        [NonSerialized] public List<RadialMenuNode> turnOffWhenActiveMenuNodes = new List<RadialMenuNode>();
        public List<string> turnOffWhenActiveNodeKeys = new List<string>();

        // Опциональный PhysBone-триггер (Drag & Drop объекта с VRCPhysBone)
        public bool enablePhysBoneTrigger = false;
        public GameObject physBoneTargetObject;
        public string physBoneParameter = string.Empty;

        // Единый список дочерних слотов (одна чистая страница, без деления на Page 1/2!)
        public List<RadialMenuNode> children = new List<RadialMenuNode>();

        // Тип папки: Меню одежды (независимые тумблеры) или Меню нарядов (авто-смена по 1 Int-параметру)
        public RadialFolderMode folderMode = RadialFolderMode.Clothing;
        public string outfitGroupParamName = string.Empty;
        public int outfitGroupValue = 0;

        // Уникальное разрешение коллизии параметров (присваивается в BuildAll / восстанавливается из меню)
        [NonSerialized] public string resolvedParamName = string.Empty;

        // Родительский ассет меню (если эта папка соответствует конкретному VRCExpressionsMenu)
        public ScriptableObject folderMenuAsset;

        public bool IsFolder =>
            slotKind == RadialSlotKind.SubMenu ||
            (slotKind == RadialSlotKind.ExistingVrcControl && nativeControlType == 103);

        public void EnsureChildren()
        {
            if (children == null)
                children = new List<RadialMenuNode>();
        }

        public void SyncTargetObjectStatesLength()
        {
            if (targetObjects == null) targetObjects = new List<GameObject>();
            if (targetObjectStates == null) targetObjectStates = new List<bool>();
            while (targetObjectStates.Count < targetObjects.Count) targetObjectStates.Add(true);
            if (targetObjectStates.Count > targetObjects.Count)
                targetObjectStates.RemoveRange(targetObjects.Count, targetObjectStates.Count - targetObjects.Count);
        }

        public bool GetEffectiveTargetStateWhenOn(int index)
        {
            bool baseState = (targetObjectStates != null && index >= 0 && index < targetObjectStates.Count)
                ? targetObjectStates[index]
                : true;
            return inverseCondition ? !baseState : baseState;
        }

        public bool HasAnyInvertedTargetObjects()
        {
            if (inverseCondition) return true;
            if (targetObjects == null) return false;
            for (int i = 0; i < targetObjects.Count; i++)
            {
                if (targetObjects[i] != null && !GetEffectiveTargetStateWhenOn(i))
                    return true;
            }
            return false;
        }

        public string ActiveParameterName
        {
            get
            {
                if (slotKind == RadialSlotKind.ExistingVrcControl)
                    return !string.IsNullOrEmpty(nativeSubParamName) ? nativeSubParamName : nativeParamName;
                if (!string.IsNullOrEmpty(outfitGroupParamName))
                    return outfitGroupParamName;
                if (!string.IsNullOrEmpty(resolvedParamName))
                    return resolvedParamName;
                if (slotKind == RadialSlotKind.BlendShapeSlider)
                    return "RadialBS_" + RadialRichTextUtility.SanitizeFileName(string.IsNullOrWhiteSpace(title) ? radialBlendShapeName : title);
                return "RadialItem_" + RadialRichTextUtility.SanitizeFileName(title);
            }
        }

        public string NativeTypeBadge
        {
            get
            {
                switch (nativeControlType)
                {
                    case 100:
                    case 101: return "Button";
                    case 102: return "Toggle";
                    case 103: return "SubMenu";
                    case 201: return "2-Axis";
                    case 202: return "4-Axis";
                    case 203: return "Radial";
                    default: return "Toggle";
                }
            }
        }
    }


    [Serializable]
    public class RadialSavedBsRule
    {
        public string rendererPath = string.Empty;
        public string blendShapeName = string.Empty;
        public float valueWhenOn = 100f;
        public float valueWhenOff = 0f;
    }

    [Serializable]
    public class RadialSavedFolderRecord
    {
        public string menuAssetGuid = string.Empty;
        public string title = string.Empty;
        public int folderMode = 0; // 0=Clothing, 1=Outfits
        public int transitionMode = 0;
        public int dissolveTier = 0; // 0=Auto, 1=Lite, 2=Full
        public string dissolvePresetId = "builtin:fire_ash";
        public bool dissolveEnableParticles = true;
        public bool dissolveEnableLaser = false;
        public float dissolveSeamOffset = 0.021f;
    }

    [Serializable]
    public class RadialSavedItemRecord
    {
        public string parentMenuAssetGuid = string.Empty;
        public string paramName = string.Empty;
        public float controlValue = 1f;
        public int slotKind = 1; // 1=ItemOrOutfit, 2=BlendShapeSlider
        public string title = string.Empty;
        public bool defaultActiveAtSpawn = false;
        public bool isDefaultFallbackInFolder = false;
        public int transitionMode = 0;
        public int dissolveTier = 0; // 0=Auto, 1=Lite, 2=Full
        public string dissolvePresetId = "builtin:fire_ash";
        public bool dissolveEnableParticles = true;
        public bool dissolveEnableLaser = false;
        public float dissolveSeamOffset = 0.021f;
        public List<string> targetObjectPaths = new List<string>();
        public List<bool> targetObjectStates = new List<bool>();
        public bool inverseCondition = false;
        public string customOnClipGuid = string.Empty;
        public string customOffClipGuid = string.Empty;
        public List<string> hideWhileActiveObjectPaths = new List<string>();
        public List<string> enableWhileActiveNodeKeys = new List<string>();
        public List<string> enableWhileActiveObjectPaths = new List<string>();
        public List<string> defaultIgnoreNodeKeys = new List<string>();
        public List<string> defaultIgnoreObjectPaths = new List<string>();
        public List<string> disabledNativeObjectPaths = new List<string>();
        public List<string> bodyGuardHiddenObjectPaths = new List<string>();
        public List<RadialSavedBsRule> blendShapeRules = new List<RadialSavedBsRule>();
        public int radialControlMode = 0; // 0=RadialSlider, 1=ToggleButton
        public string radialRendererPath = string.Empty;
        public string radialBlendShapeName = string.Empty;
        public float radialMinValue = 0f;
        public float radialMaxValue = 100f;
        public float radialDefault01 = 0f;
        public List<string> turnOffWhenActiveNodeKeys = new List<string>();
        public bool enablePhysBoneTrigger = false;
        public string physBoneObjectPath = string.Empty;
        public string physBoneParameter = string.Empty;
        public string outfitGroupParamName = string.Empty;
        public int outfitGroupValue = 0;
        public string materialSwapMenuName = string.Empty;
        public List<RadialMaterialSlotEntry> baseMaterialSnapshot = new List<RadialMaterialSlotEntry>();
        public List<RadialMaterialVariant> materialVariants = new List<RadialMaterialVariant>();
    }

    [Serializable]
    public class RadialTextureQualityException
    {
        public string ownerSlotKey = string.Empty;
        public string targetObjectPath = string.Empty;
        public string targetAssetGuid = string.Empty;
        public string displayName = string.Empty;
        public int maxSize = 2048;
        public bool useCrunch = false;
    }

    [Serializable]
    public class RadialSlotTexturePreset
    {
        public string slotKey = string.Empty;
        public int maxSize = 1024;
        public bool useCrunch = true;
    }

    [Serializable]
    public class RadialStudioProjectManifest
    {
        public int version = 1;
        public int builderRevision = 0;
        public List<RadialSavedFolderRecord> folders = new List<RadialSavedFolderRecord>();
        public List<RadialSavedItemRecord> items = new List<RadialSavedItemRecord>();
        public List<RadialTextureQualityException> textureQualityExceptions = new List<RadialTextureQualityException>();
        public List<RadialSlotTexturePreset> slotTexturePresets = new List<RadialSlotTexturePreset>();
    }

    public static class RadialRichTextUtility
    {
        private static readonly Regex RichTagRegex = new Regex("<.*?>", RegexOptions.Compiled);
        private static readonly Regex ImguiAllowedTagRegex = new Regex(@"^<(/?(b|i|color)|color=#[0-9a-fA-F]{3,8}|color=[a-zA-Z]+)>$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex InvalidFileCharsRegex = new Regex(@"[^a-zA-Z0-9_\-]+", RegexOptions.Compiled);

        public static string StripRichText(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return RichTagRegex.Replace(s, string.Empty).Trim();
        }

        public static string SanitizeForImguiRichText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string cleaned = RichTagRegex.Replace(raw, m => ImguiAllowedTagRegex.IsMatch(m.Value) ? m.Value : string.Empty);
            cleaned = cleaned.Replace("\n", " ").Replace("\r", "").Trim();

            int openColor = Regex.Matches(cleaned, @"<color=", RegexOptions.IgnoreCase).Count;
            int closeColor = Regex.Matches(cleaned, @"</color>", RegexOptions.IgnoreCase).Count;
            if (openColor != closeColor) return StripRichText(raw);

            int openB = Regex.Matches(cleaned, @"<b>", RegexOptions.IgnoreCase).Count;
            int closeB = Regex.Matches(cleaned, @"</b>", RegexOptions.IgnoreCase).Count;
            if (openB > closeB) cleaned += string.Concat(Enumerable.Repeat("</b>", openB - closeB));
            else if (closeB > openB) return StripRichText(raw);

            int openI = Regex.Matches(cleaned, @"<i>", RegexOptions.IgnoreCase).Count;
            int closeI = Regex.Matches(cleaned, @"</i>", RegexOptions.IgnoreCase).Count;
            if (openI > closeI) cleaned += string.Concat(Enumerable.Repeat("</i>", openI - closeI));
            else if (closeI > openI) return StripRichText(raw);

            return cleaned;
        }

        public static string Shorten(string s, int maxLen)
        {
            string plain = StripRichText(s);
            if (string.IsNullOrEmpty(plain)) return string.Empty;
            return plain.Length <= maxLen ? plain : plain.Substring(0, Math.Max(1, maxLen - 1)) + "…";
        }

        public static string FormatRichDisplay(string raw, int maxPlainLen)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string plain = StripRichText(raw);
            if (plain.Length <= maxPlainLen)
                return SanitizeForImguiRichText(raw);
            return plain.Substring(0, Math.Max(1, maxPlainLen - 1)) + "…";
        }

        public static string ComputeStableHash8(string input)
        {
            if (string.IsNullOrEmpty(input)) return "00000000";
            byte[] bytes = Encoding.UTF8.GetBytes(input);
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < bytes.Length; i++)
                    hash = (hash ^ bytes[i]) * 16777619u;
                return hash.ToString("X8");
            }
        }

        public static string SanitizeFileName(string raw)
        {
            string plain = StripRichText(raw);
            if (string.IsNullOrWhiteSpace(plain)) return "Item";
            string safe = InvalidFileCharsRegex.Replace(plain, "_").Trim('_');
            bool hasNonAscii = false;
            for (int i = 0; i < plain.Length; i++)
            {
                if (plain[i] > 127) { hasNonAscii = true; break; }
            }
            if (string.IsNullOrEmpty(safe))
                return "Item_" + ComputeStableHash8(plain);
            if (hasNonAscii)
                return safe + "_" + ComputeStableHash8(plain);
            return safe;
        }
    }
}
#endif
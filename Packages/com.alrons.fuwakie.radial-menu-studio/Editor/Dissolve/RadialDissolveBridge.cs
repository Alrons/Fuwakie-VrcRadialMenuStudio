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
    public enum RadialShaderFamily
    {
        Unknown = 0,
        LilToon = 1,
        Poiyomi = 2
    }

    public struct RadialDissolveUsage
    {
        public int liteItemCount;
        public int liteOutfitFolderCount;
        public bool IsAtLimit => liteOutfitFolderCount >= 1 || liteItemCount >= 3;
    }

    /// <summary>
    /// Единый формат стиля растворения (JSON в Assets/Fuwakie/Presets/*.json + 4 встроенных пресета Fuwakie).
    /// Не требует ссылок компиляции между VrcRadialMenuStudio, FuwakiePoiyomi и FuwakieLiltoon.
    /// </summary>
    [Serializable]
    public class RadialDissolvePresetSpec
    {
        public string presetId = "builtin:lite_white";
        public string presetName = "Basic White (Lite)";
        public string shaderFamily = "Any"; // "Any", "Poiyomi", "LilToon"
        public float duration = 2.0f;
        public float borderWidth = 0.045f;
        public float noiseStrength = 0.035f;
        public float edgeEmission = 1.8f;
        public float softness = 0.03f;
        public Color edgeColor1 = Color.white;
        public Color edgeColor2 = Color.white;
        public Color edgeColor3 = Color.white;
        public bool useEdgeGradient = false;
        public bool edgeHueShift = false;
        public bool enableParticles = false;
        public string particleStyle = "Ash"; // "Ash", "Glitch", "Flame", "Snow"
        public bool enableLaser = false;
        public bool isBuiltIn = true;

        public RadialDissolvePresetSpec Clone()
        {
            return (RadialDissolvePresetSpec)MemberwiseClone();
        }
    }

    /// <summary>
    /// Автономный Reflection-мост к полным версиям Fuwakie (lilToon / Poiyomi) + точное ядро Basic Dissolve Lite (без VFX и частиц):
    /// - 0 жёстких зависимостей при компиляции (100% standalone, открытый C#, 0 DLL, 0 частиц/лазера).
    /// - Захардкоженный единый пресет: белый край, длительность 2.0 с, направление Сверху вниз, ЕДИНАЯ линия смены для пар A↔B и нарядов.
    /// - Полная поддержка lilToon и Poiyomi (8.x / 9.3 / 10.0 / 11.0) с точным определением индексов через ShaderUtil и пространством rootBone.
    /// - Лимит без полной версии: либо 1 папка «Меню нарядов», либо до 3 отдельных предметов на аватаре.
    /// </summary>
    public static partial class VrcRadialDissolveBridge
    {
        public const float LiteDurationSeconds = 2.0f;
        public const int LiteMaxItems = 3;
        public const int LiteMaxOutfitFolders = 1;
        public const string BoothFuwakieUrl = "https://alrons.booth.pm/items/9195927";
        public const string BoothPoiyomiUrl = BoothFuwakieUrl;
        public const string BoothLilToonUrl = BoothFuwakieUrl;
        public const string BoothShopUrl = "https://alrons.booth.pm/";
        public const string SharedPresetsAssetFolder = "Assets/Fuwakie/Presets";

        private static List<RadialDissolvePresetSpec> cachedCustomPresets;
        private static double lastCustomPresetScanTime = -100.0;

        public static RadialDissolvePresetSpec CreateLitePreset()
        {
            return new RadialDissolvePresetSpec
            {
                presetId = "builtin:lite_white",
                presetName = RadialLoc.Pick("Basic White (Lite)", "Базовый белый (Lite)", "基本ホワイト (Lite)"),
                shaderFamily = "Any",
                duration = LiteDurationSeconds,
                borderWidth = 0.045f,
                noiseStrength = 0.035f,
                edgeEmission = 1.8f,
                softness = 0.03f,
                edgeColor1 = Color.white,
                edgeColor2 = Color.white,
                edgeColor3 = Color.white,
                useEdgeGradient = false,
                edgeHueShift = false,
                enableParticles = false,
                particleStyle = "Ash",
                enableLaser = false,
                isBuiltIn = true
            };
        }

        public static List<RadialDissolvePresetSpec> GetBuiltInFullPresets()
        {
            return new List<RadialDissolvePresetSpec>
            {
                new RadialDissolvePresetSpec
                {
                    presetId = "builtin:fire_ash",
                    presetName = RadialLoc.Pick("🔥 Fire & Ash", "🔥 Огонь и Пепел", "🔥 炎と灰"),
                    shaderFamily = "Any",
                    duration = 2.0f,
                    borderWidth = 0.08f,
                    noiseStrength = 0.055f,
                    edgeEmission = 4.5f,
                    softness = 0.07f,
                    edgeColor1 = new Color(1.0f, 0.72f, 0.14f, 1f),
                    edgeColor2 = new Color(1.0f, 0.30f, 0.03f, 1f),
                    edgeColor3 = new Color(0.55f, 0.04f, 0.01f, 1f),
                    useEdgeGradient = true,
                    edgeHueShift = false,
                    enableParticles = true,
                    particleStyle = "Ash",
                    enableLaser = false,
                    isBuiltIn = true
                },
                new RadialDissolvePresetSpec
                {
                    presetId = "builtin:cyber_glitch",
                    presetName = RadialLoc.Pick("⚡ Cyber Glitch", "⚡ Кибер-Глитч", "⚡ サイバーグリッチ"),
                    shaderFamily = "Any",
                    duration = 1.6f,
                    borderWidth = 0.055f,
                    noiseStrength = 0.045f,
                    edgeEmission = 5.0f,
                    softness = 0.03f,
                    edgeColor1 = new Color(0.0f, 0.94f, 1.0f, 1f),
                    edgeColor2 = new Color(0.32f, 0.48f, 1.0f, 1f),
                    edgeColor3 = new Color(1.0f, 0.12f, 0.88f, 1f),
                    useEdgeGradient = true,
                    edgeHueShift = false,
                    enableParticles = true,
                    particleStyle = "Glitch",
                    enableLaser = true,
                    isBuiltIn = true
                },
                new RadialDissolvePresetSpec
                {
                    presetId = "builtin:abyss_flame",
                    presetName = RadialLoc.Pick("💜 Abyssal Flame", "💜 Пламя Бездны", "💜 深淵の炎"),
                    shaderFamily = "Any",
                    duration = 2.2f,
                    borderWidth = 0.085f,
                    noiseStrength = 0.06f,
                    edgeEmission = 4.8f,
                    softness = 0.08f,
                    edgeColor1 = new Color(0.75f, 0.32f, 1.0f, 1f),
                    edgeColor2 = new Color(0.42f, 0.08f, 0.85f, 1f),
                    edgeColor3 = new Color(0.14f, 0.02f, 0.35f, 1f),
                    useEdgeGradient = true,
                    edgeHueShift = false,
                    enableParticles = true,
                    particleStyle = "Flame",
                    enableLaser = false,
                    isBuiltIn = true
                },
                new RadialDissolvePresetSpec
                {
                    presetId = "builtin:snow_veil",
                    presetName = RadialLoc.Pick("❄ Snow / Veil", "❄ Снег / Завеса", "❄ 雪・ベール"),
                    shaderFamily = "Any",
                    duration = 2.0f,
                    borderWidth = 0.06f,
                    noiseStrength = 0.04f,
                    edgeEmission = 2.6f,
                    softness = 0.09f,
                    edgeColor1 = new Color(0.88f, 0.97f, 1.0f, 1f),
                    edgeColor2 = new Color(0.45f, 0.80f, 1.0f, 1f),
                    edgeColor3 = new Color(0.20f, 0.52f, 0.92f, 1f),
                    useEdgeGradient = true,
                    edgeHueShift = false,
                    enableParticles = true,
                    particleStyle = "Snow",
                    enableLaser = false,
                    isBuiltIn = true
                },
                new RadialDissolvePresetSpec
                {
                    presetId = "builtin:lava_rose",
                    presetName = RadialLoc.Pick("🌹 Lava Rose (3D Petals)", "🌹 Лавовая роза (3D лепестки)", "🌹 ラヴァローズ (3D花弁)"),
                    shaderFamily = "Poiyomi",
                    duration = 2.4f,
                    borderWidth = 0.135f,
                    noiseStrength = 0.14f,
                    edgeEmission = 5.5f,
                    softness = 0.24f,
                    edgeColor1 = new Color(1.0f, 0.72f, 0.14f, 1f),
                    edgeColor2 = new Color(1.0f, 0.30f, 0.03f, 1f),
                    edgeColor3 = new Color(0.55f, 0.04f, 0.01f, 1f),
                    useEdgeGradient = true,
                    edgeHueShift = false,
                    enableParticles = false,
                    particleStyle = "LavaRose",
                    enableLaser = false,
                    isBuiltIn = true
                }
            };
        }

        public static void InvalidatePresetCache()
        {
            cachedCustomPresets = null;
            lastCustomPresetScanTime = -100.0;
        }

        public static List<RadialDissolvePresetSpec> LoadCustomPresetsFromDisk(bool forceRefresh = false)
        {
            double now = EditorApplication.timeSinceStartup;
            if (!forceRefresh && cachedCustomPresets != null && (now - lastCustomPresetScanTime) < 2.5)
                return cachedCustomPresets;

            var list = new List<RadialDissolvePresetSpec>();
            try
            {
                string absDir = Path.GetFullPath(SharedPresetsAssetFolder);
                if (Directory.Exists(absDir))
                {
                    foreach (string file in Directory.GetFiles(absDir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            string json = File.ReadAllText(file);
                            var spec = JsonUtility.FromJson<RadialDissolvePresetSpec>(json);
                            if (spec == null) continue;
                            string fname = Path.GetFileNameWithoutExtension(file);
                            spec.presetId = "custom:" + fname;
                            if (string.IsNullOrWhiteSpace(spec.presetName)) spec.presetName = fname;
                            spec.isBuiltIn = false;
                            list.Add(spec);
                        }
                        catch { }
                    }
                }
            }
            catch { }

            cachedCustomPresets = list;
            lastCustomPresetScanTime = now;
            return list;
        }

        private static bool MatchesPresetShaderFamily(string specFamily, RadialShaderFamily family)
        {
            return string.IsNullOrEmpty(specFamily) ||
                   string.Equals(specFamily, "Any", StringComparison.OrdinalIgnoreCase) ||
                   family == RadialShaderFamily.Unknown ||
                   (family == RadialShaderFamily.Poiyomi && string.Equals(specFamily, "Poiyomi", StringComparison.OrdinalIgnoreCase)) ||
                   (family == RadialShaderFamily.LilToon && string.Equals(specFamily, "LilToon", StringComparison.OrdinalIgnoreCase));
        }

        public static List<RadialDissolvePresetSpec> GetAvailablePresets(RadialShaderFamily family, bool fullInstalled, bool forceRefresh = false)
        {
            if (!fullInstalled)
                return new List<RadialDissolvePresetSpec> { CreateLitePreset() };

            var result = GetBuiltInFullPresets()
                .Where(p => p != null && MatchesPresetShaderFamily(p.shaderFamily, family))
                .ToList();
            var customs = LoadCustomPresetsFromDisk(forceRefresh);
            foreach (var c in customs)
            {
                if (c == null) continue;
                if (MatchesPresetShaderFamily(c.shaderFamily, family))
                {
                    var clone = c.Clone();
                    clone.presetName = "★ " + c.presetName;
                    result.Add(clone);
                }
            }
            return result;
        }

        public static RadialDissolvePresetSpec ResolvePreset(string presetId, RadialShaderFamily family, bool fullInstalled, bool enableParticles, bool enableLaser)
        {
            if (!fullInstalled)
                return CreateLitePreset();

            var all = GetAvailablePresets(family, true);
            RadialDissolvePresetSpec found = null;
            if (!string.IsNullOrEmpty(presetId))
                found = all.FirstOrDefault(p => string.Equals(p.presetId, presetId, StringComparison.OrdinalIgnoreCase));
            if (found == null)
                found = all.FirstOrDefault() ?? CreateLitePreset();

            var resolved = found.Clone();
            resolved.duration = Mathf.Clamp(resolved.duration > 0.1f ? resolved.duration : LiteDurationSeconds, 0.4f, 6.0f);
            resolved.enableParticles = string.Equals(resolved.particleStyle, "LavaRose", StringComparison.OrdinalIgnoreCase)
                ? false
                : enableParticles;
            resolved.enableLaser = enableLaser;
            return resolved;
        }

        private static bool detectionCached = false;
        private static bool hasFullLilToon = false;
        private static bool hasFullPoiyomi = false;

        public static bool HasFullLilToonInstalled
        {
            get { EnsureDetection(); return hasFullLilToon; }
        }

        public static bool HasFullPoiyomiInstalled
        {
            get { EnsureDetection(); return hasFullPoiyomi; }
        }

        public static void RefreshDetection()
        {
            detectionCached = false;
            EnsureDetection();
        }

        private static void EnsureDetection()
        {
            if (detectionCached) return;
            detectionCached = true;
            hasFullLilToon = false;
            hasFullPoiyomi = false;

            string poiNsToken = "Poiyomi" + "DissolveSystem";
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (!hasFullLilToon && asm.GetType("AvatarDissolve.ItemDissolveWindow") != null)
                        hasFullLilToon = true;
                    if (!hasFullPoiyomi && asm.GetType(poiNsToken + ".PoiyomiItemDissolveWindow") != null)
                        hasFullPoiyomi = true;
                    if (hasFullLilToon && hasFullPoiyomi) break;
                }
                catch { }
            }
        }

        public static bool IsFullInstalledFor(RadialShaderFamily family)
        {
            if (family == RadialShaderFamily.LilToon) return HasFullLilToonInstalled;
            if (family == RadialShaderFamily.Poiyomi) return HasFullPoiyomiInstalled;
            return HasFullLilToonInstalled || HasFullPoiyomiInstalled;
        }

        public static void OpenFullStudioOrBooth(RadialShaderFamily family, GameObject avatarRoot = null, List<GameObject> targetObjects = null)
        {
            if (family == RadialShaderFamily.LilToon && HasFullLilToonInstalled)
            {
                if (avatarRoot != null && TryInvokeStaticMethodWithArgs("AvatarDissolve.ItemDissolveWindow", "OpenWindowForTargets", new object[] { avatarRoot, targetObjects }))
                    return;
                if (!TryInvokeStaticMethod("AvatarDissolve.ItemDissolveWindow", "OpenWindow"))
                    EditorApplication.ExecuteMenuItem("Tools/Fuwakie lilToon Dissolve/2. Item & Outfit Dissolve (Target Object)");
                return;
            }
            if (family == RadialShaderFamily.Poiyomi && HasFullPoiyomiInstalled)
            {
                string poiNs = "Poiyomi" + "DissolveSystem";
                if (avatarRoot != null && TryInvokeStaticMethodWithArgs(poiNs + ".PoiyomiItemDissolveWindow", "OpenWindowForTargets", new object[] { avatarRoot, targetObjects }))
                    return;
                if (!TryInvokeStaticMethod(poiNs + ".PoiyomiItemDissolveWindow", "OpenWindow"))
                    EditorApplication.ExecuteMenuItem("Tools/Fuwakie Poiyomi Dissolve/2. Item & Outfit Dissolve (Target Object)");
                return;
            }
            if (family == RadialShaderFamily.Unknown)
            {
                if (HasFullPoiyomiInstalled) { OpenFullStudioOrBooth(RadialShaderFamily.Poiyomi, avatarRoot, targetObjects); return; }
                if (HasFullLilToonInstalled) { OpenFullStudioOrBooth(RadialShaderFamily.LilToon, avatarRoot, targetObjects); return; }
            }
            if (family == RadialShaderFamily.LilToon)
                Application.OpenURL(BoothLilToonUrl);
            else if (family == RadialShaderFamily.Poiyomi)
                Application.OpenURL(BoothPoiyomiUrl);
            else
                Application.OpenURL(BoothFuwakieUrl);
        }

        private static bool TryInvokeStaticMethodWithArgs(string typeFullName, string methodName, object[] args)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(typeFullName);
                    if (t == null) continue;
                    foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
                    {
                        if (m.Name != methodName) continue;
                        if (m.GetParameters().Length != (args != null ? args.Length : 0)) continue;
                        m.Invoke(null, args);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    RadialLoc.LogWarning(
                        $"Reflection invoke {typeFullName}.{methodName} note: {ex.Message}",
                        $"Примечание Reflection-вызова {typeFullName}.{methodName}: {ex.Message}",
                        $"リフレクション呼び出し {typeFullName}.{methodName} の注記: {ex.Message}");
                }
            }
            return false;
        }

        private static bool TryInvokeStaticBoolMethodWithArgs(string typeFullName, string methodName, object[] args)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(typeFullName);
                    if (t == null) continue;
                    foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
                    {
                        if (m.Name != methodName) continue;
                        if (m.GetParameters().Length != (args != null ? args.Length : 0)) continue;
                        object res = m.Invoke(null, args);
                        return res is bool b && b;
                    }
                }
                catch (Exception ex)
                {
                    RadialLoc.LogWarning(
                        $"Reflection invoke {typeFullName}.{methodName} note: {ex.Message}",
                        $"Примечание Reflection-вызова {typeFullName}.{methodName}: {ex.Message}",
                        $"リフレクション呼び出し {typeFullName}.{methodName} の注記: {ex.Message}");
                }
            }
            return false;
        }

        public static bool TryBuildFullFuwakieOutfitDissolve(
            GameObject avatarRoot,
            AnimatorController targetFxCtrl,
            string clipsFolder,
            string materialsBaseFolder,
            string intParamName,
            int defaultVal,
            RadialShaderFamily family,
            RadialDissolvePresetSpec preset,
            List<int> slotValues,
            List<string> slotNames,
            List<List<GameObject>> slotObjects)
        {
            if (avatarRoot == null || targetFxCtrl == null || string.IsNullOrEmpty(intParamName) ||
                slotValues == null || slotObjects == null || slotValues.Count == 0 || slotObjects.Count != slotValues.Count)
                return false;

            if (!IsFullInstalledFor(family))
                return false;

            RadialDissolvePresetSpec p = preset ?? CreateLitePreset();
            object[] args =
            {
                avatarRoot,
                targetFxCtrl,
                clipsFolder,
                materialsBaseFolder,
                intParamName,
                defaultVal,
                slotValues,
                slotNames ?? new List<string>(),
                slotObjects,
                Mathf.Clamp(p.duration > 0.1f ? p.duration : LiteDurationSeconds, 0.4f, 6.0f),
                p.borderWidth,
                p.noiseStrength,
                p.edgeEmission,
                p.softness,
                p.edgeColor1,
                p.edgeColor2,
                p.edgeColor3,
                p.useEdgeGradient,
                p.edgeHueShift,
                p.enableParticles,
                string.IsNullOrEmpty(p.particleStyle) ? "Ash" : p.particleStyle,
                p.enableLaser
            };

            string poiNs = "Poiyomi" + "DissolveSystem";
            if (family == RadialShaderFamily.Poiyomi && HasFullPoiyomiInstalled)
            {
                return TryInvokeStaticBoolMethodWithArgs(poiNs + ".Poiyomi" + "DissolveAnimatorBuilder", "BuildExternalRadialOutfitDissolve", args);
            }
            if (family == RadialShaderFamily.LilToon && HasFullLilToonInstalled)
            {
                return TryInvokeStaticBoolMethodWithArgs("AvatarDissolve.AvatarDissolveAnimatorBuilder", "BuildExternalRadialOutfitDissolve", args);
            }
            return false;
        }

        public static bool TryRebuildExternalFullAvatarDissolve(
            GameObject avatarRoot,
            RadialShaderFamily family,
            List<GameObject> excludedObjects,
            RadialDissolvePresetSpec preset)
        {
            if (avatarRoot == null) return false;
            if (family == RadialShaderFamily.Unknown)
                family = DetectShaderFamily(new[] { avatarRoot });
            if (!IsFullInstalledFor(family))
            {
                if (HasFullPoiyomiInstalled) family = RadialShaderFamily.Poiyomi;
                else if (HasFullLilToonInstalled) family = RadialShaderFamily.LilToon;
                else return false;
            }

            RadialDissolvePresetSpec p = preset ?? CreateLitePreset();
            object[] args =
            {
                avatarRoot,
                excludedObjects ?? new List<GameObject>(),
                Mathf.Clamp(p.duration > 0.1f ? p.duration : 3.0f, 0.4f, 8.0f),
                p.borderWidth,
                p.noiseStrength,
                p.edgeEmission,
                p.softness,
                p.edgeColor1,
                p.edgeColor2,
                p.edgeColor3,
                p.useEdgeGradient,
                p.edgeHueShift,
                p.enableParticles,
                string.IsNullOrEmpty(p.particleStyle) ? "Ash" : p.particleStyle,
                p.enableLaser
            };

            string poiNs = "Poiyomi" + "DissolveSystem";
            if (family == RadialShaderFamily.Poiyomi && HasFullPoiyomiInstalled)
                return TryInvokeStaticBoolMethodWithArgs(poiNs + ".Poiyomi" + "DissolveAnimatorBuilder", "RebuildExternalFullAvatarDissolve", args);
            if (family == RadialShaderFamily.LilToon && HasFullLilToonInstalled)
                return TryInvokeStaticBoolMethodWithArgs("AvatarDissolve.AvatarDissolveAnimatorBuilder", "RebuildExternalFullAvatarDissolve", args);
            return false;
        }

        public static void OpenFullAvatarDissolveWindow(RadialShaderFamily family)
        {
            string poiNs = "Poiyomi" + "DissolveSystem";
            if ((family == RadialShaderFamily.Poiyomi || !HasFullLilToonInstalled) && HasFullPoiyomiInstalled)
            {
                if (!TryInvokeStaticMethod(poiNs + ".Poiyomi" + "DissolveWindow", "OpenWindow"))
                    EditorApplication.ExecuteMenuItem("Tools/Fuwakie Poiyomi Dissolve/1. Avatar Dissolve (Full Avatar)");
                return;
            }
            if (HasFullLilToonInstalled)
            {
                if (!TryInvokeStaticMethod("AvatarDissolve.AvatarDissolveWindow", "OpenWindow"))
                    EditorApplication.ExecuteMenuItem("Tools/Fuwakie lilToon Dissolve/1. Avatar Dissolve (Full Avatar)");
            }
        }

        public static bool TryBuildFullFuwakieItemDissolve(
            GameObject avatarRoot,
            AnimatorController targetFxCtrl,
            string clipsFolder,
            string materialsBaseFolder,
            string boolParamName,
            bool defaultOn,
            RadialShaderFamily family,
            RadialDissolvePresetSpec preset,
            List<GameObject> targetObjects,
            List<string> mutualResetParams)
        {
            if (avatarRoot == null || targetFxCtrl == null || string.IsNullOrEmpty(boolParamName) ||
                targetObjects == null || targetObjects.Count == 0)
                return false;

            if (!IsFullInstalledFor(family))
                return false;

            RadialDissolvePresetSpec p = preset ?? CreateLitePreset();
            object[] args =
            {
                avatarRoot,
                targetFxCtrl,
                clipsFolder,
                materialsBaseFolder,
                boolParamName,
                defaultOn,
                targetObjects,
                mutualResetParams ?? new List<string>(),
                Mathf.Clamp(p.duration > 0.1f ? p.duration : LiteDurationSeconds, 0.4f, 6.0f),
                p.borderWidth,
                p.noiseStrength,
                p.edgeEmission,
                p.softness,
                p.edgeColor1,
                p.edgeColor2,
                p.edgeColor3,
                p.useEdgeGradient,
                p.edgeHueShift,
                p.enableParticles,
                string.IsNullOrEmpty(p.particleStyle) ? "Ash" : p.particleStyle,
                p.enableLaser
            };

            string poiNs = "Poiyomi" + "DissolveSystem";
            if (family == RadialShaderFamily.Poiyomi && HasFullPoiyomiInstalled)
            {
                return TryInvokeStaticBoolMethodWithArgs(poiNs + ".Poiyomi" + "DissolveAnimatorBuilder", "BuildExternalRadialItemDissolve", args);
            }
            if (family == RadialShaderFamily.LilToon && HasFullLilToonInstalled)
            {
                return TryInvokeStaticBoolMethodWithArgs("AvatarDissolve.AvatarDissolveAnimatorBuilder", "BuildExternalRadialItemDissolve", args);
            }
            return false;
        }

        private static HashSet<string> NormalizeVfxParamKeys(string rawParam)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(rawParam)) return keys;
            string s1 = RadialRichTextUtility.SanitizeFileName(rawParam);
            if (!string.IsNullOrEmpty(s1)) keys.Add(s1);
            string s2 = System.Text.RegularExpressions.Regex.Replace(rawParam, "[^a-zA-Z0-9_]+", "_").Trim('_');
            if (!string.IsNullOrEmpty(s2)) keys.Add(s2);
            return keys;
        }

        public static void RemoveExternalFullRadialVfx(GameObject avatarRoot, string vfxId)
        {
            if (avatarRoot == null || string.IsNullOrEmpty(vfxId)) return;
            var idKeys = NormalizeVfxParamKeys(vfxId);
            if (idKeys.Count == 0) return;

            bool IsGroupMatch(string objName, string groupPrefix) =>
                objName.StartsWith(groupPrefix, StringComparison.Ordinal) &&
                objName.Length > groupPrefix.Length &&
                objName.Substring(groupPrefix.Length).All(char.IsDigit);

            var toDestroy = new List<GameObject>();
            foreach (Transform ch in avatarRoot.transform)
            {
                if (ch == null) continue;
                string cn = ch.name;
                bool matched = false;
                foreach (var safeId in idKeys)
                {
                    string poiExact = $"PoiDissolveVFX_Rad_{safeId}";
                    string lilExact = $"DissolveVFX_Rad_{safeId}";
                    string lilLegacyExact = $"AvatarDissolveVFX_Rad_{safeId}";
                    if (string.Equals(cn, poiExact, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, lilExact, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, lilLegacyExact, StringComparison.OrdinalIgnoreCase) ||
                        IsGroupMatch(cn, poiExact + "_G") ||
                        IsGroupMatch(cn, lilExact + "_G") ||
                        IsGroupMatch(cn, lilLegacyExact + "_G"))
                    {
                        matched = true;
                        break;
                    }
                }
                if (matched)
                    toDestroy.Add(ch.gameObject);
            }
            foreach (var go in toDestroy)
            {
                if (go != null) Undo.DestroyObjectImmediate(go);
            }
        }

        public static void CleanupOrphanedRadialVfxOnAvatar(
            GameObject avatarRoot,
            HashSet<string> activeLiteRawParams,
            HashSet<string> activeFullRawParams)
        {
            if (avatarRoot == null) return;
            var liteKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (activeLiteRawParams != null)
            {
                foreach (var p in activeLiteRawParams)
                    foreach (var k in NormalizeVfxParamKeys(p))
                        liteKeys.Add(k);
            }
            var fullKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (activeFullRawParams != null)
            {
                foreach (var p in activeFullRawParams)
                    foreach (var k in NormalizeVfxParamKeys(p))
                        fullKeys.Add(k);
            }

            string[] fullPrefixes = { "DissolveVFX_Rad_", "AvatarDissolveVFX_Rad_", "PoiDissolveVFX_Rad_" };
            var toDestroy = new List<GameObject>();
            foreach (Transform ch in avatarRoot.transform)
            {
                if (ch == null) continue;
                string cn = ch.name;
                if (cn.StartsWith("FuwakieRadialVfx_", StringComparison.Ordinal))
                {
                    string rest = cn.Substring("FuwakieRadialVfx_".Length);
                    if (!liteKeys.Contains(rest))
                        toDestroy.Add(ch.gameObject);
                    continue;
                }

                foreach (var prefix in fullPrefixes)
                {
                    if (!cn.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string rest = cn.Substring(prefix.Length);
                    bool keep = fullKeys.Contains(rest);
                    if (!keep)
                    {
                        int gIdx = rest.LastIndexOf("_G", StringComparison.Ordinal);
                        if (gIdx > 0 && gIdx + 2 < rest.Length && rest.Substring(gIdx + 2).All(char.IsDigit))
                        {
                            string baseKey = rest.Substring(0, gIdx);
                            keep = fullKeys.Contains(baseKey);
                        }
                    }
                    if (!keep)
                        toDestroy.Add(ch.gameObject);
                    break;
                }
            }

            foreach (var go in toDestroy)
            {
                if (go != null) Undo.DestroyObjectImmediate(go);
            }
        }

        public static void AttachFullFuwakieVfxIfInstalled(
            GameObject avatarRoot,
            string vfxId,
            RadialShaderFamily family,
            List<GameObject> targetObjects,
            float sharedTopY,
            float sharedBottomY,
            RadialDissolvePresetSpec preset,
            AnimationClip[] transitionClips,
            AnimationClip[] staticClips)
        {
            if (avatarRoot == null || string.IsNullOrEmpty(vfxId)) return;
            bool fullInstalled = IsFullInstalledFor(family);
            bool wantVfx = fullInstalled && preset != null && (preset.enableParticles || preset.enableLaser);

            if (!wantVfx)
            {
                RemoveRadialVfxObject(avatarRoot, vfxId);
                return;
            }

            object[] args =
            {
                avatarRoot,
                vfxId,
                targetObjects ?? new List<GameObject>(),
                sharedTopY,
                sharedBottomY,
                Mathf.Clamp(preset.duration > 0.1f ? preset.duration : LiteDurationSeconds, 0.4f, 6.0f),
                preset.edgeColor1,
                string.IsNullOrEmpty(preset.particleStyle) ? "Ash" : preset.particleStyle,
                preset.enableParticles,
                preset.enableLaser,
                transitionClips ?? Array.Empty<AnimationClip>(),
                staticClips ?? Array.Empty<AnimationClip>()
            };

            string poiNs = "Poiyomi" + "DissolveSystem";
            if (family == RadialShaderFamily.Poiyomi && HasFullPoiyomiInstalled)
            {
                TryInvokeStaticMethodWithArgs(poiNs + ".Poiyomi" + "DissolveVfxBuilder", "AttachExternalRadialVfx", args);
                return;
            }
            if (family == RadialShaderFamily.LilToon && HasFullLilToonInstalled)
            {
                TryInvokeStaticMethodWithArgs("AvatarDissolve.AvatarDissolveVfxBuilder", "AttachExternalRadialVfx", args);
                return;
            }
            if (HasFullPoiyomiInstalled)
                TryInvokeStaticMethodWithArgs(poiNs + ".Poiyomi" + "DissolveVfxBuilder", "AttachExternalRadialVfx", args);
            else if (HasFullLilToonInstalled)
                TryInvokeStaticMethodWithArgs("AvatarDissolve.AvatarDissolveVfxBuilder", "AttachExternalRadialVfx", args);
        }

        [Serializable]
        private class ExternalFuwakieManifestDto
        {
            public string effectName;
            public string parameterName;
            public bool isItemMode;
            public bool isOutfitSwap;
            public bool isMultiOutfit;
            public List<string> multiOutfitNames = new List<string>();
            public List<string> multiOutfitSlotPaths = new List<string>();
            public List<string> targetObjectPaths = new List<string>();
            public List<string> swapObjectBPaths = new List<string>();
            [NonSerialized] public string folderPath;
            [NonSerialized] public bool isPoiyomi;
        }

        public class ExternalFuwakieConflictInfo
        {
            public string effectName;
            public string folderPath;
            public bool isPoiyomi;
            public List<string> overlappingObjectNames = new List<string>();
        }

        private static List<ExternalFuwakieManifestDto> ScanActiveFuwakieItemManifests(GameObject avatarRoot)
        {
            var results = new List<ExternalFuwakieManifestDto>();
            if (avatarRoot == null) return results;

            bool hasPoiInstaller = false;
            bool hasLilInstaller = false;
            foreach (Transform ch in avatarRoot.transform)
            {
                if (ch == null) continue;
                string n = ch.name;
                if (string.Equals(n, "PoiDissolve_MA_Installer", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "PoiDissolve_VRCFury_Installer", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("PoiDissolve_MA_", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("PoiDissolve_VRCFury", StringComparison.OrdinalIgnoreCase) ||
                    (n.StartsWith("PoiDissolveVFX_", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("PoiDissolveVFX_Rad_", StringComparison.OrdinalIgnoreCase)))
                    hasPoiInstaller = true;

                if (string.Equals(n, "Dissolve_MA_Installer", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "Dissolve_VRCFury_Installer", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Dissolve_MA_", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("Dissolve_VRCFury", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("AvatarDissolve_VRCFury", StringComparison.OrdinalIgnoreCase) ||
                    (n.StartsWith("DissolveVFX_", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("DissolveVFX_Rad_", StringComparison.OrdinalIgnoreCase)) ||
                    (n.StartsWith("AvatarDissolveVFX_", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("AvatarDissolveVFX_Rad_", StringComparison.OrdinalIgnoreCase)))
                    hasLilInstaller = true;
            }
            if (!hasPoiInstaller && !hasLilInstaller) return results;

            string safeAv = RadialRichTextUtility.SanitizeFileName(avatarRoot.name);
            string altAv = System.Text.RegularExpressions.Regex.Replace(avatarRoot.name ?? string.Empty, @"[^a-zA-Z0-9_\-]+", "_").Trim('_');
            var candidateRoots = new List<(string absDir, string baseRel, bool isPoi)>();

            void AddAvatarHubItemsCandidates(string baseRel, bool isPoi)
            {
                if (!string.IsNullOrEmpty(safeAv))
                    candidateRoots.Add((Path.GetFullPath($"{baseRel}/{safeAv}/Items"), baseRel, isPoi));
                if (!string.IsNullOrEmpty(altAv) && !string.Equals(altAv, safeAv, StringComparison.OrdinalIgnoreCase))
                    candidateRoots.Add((Path.GetFullPath($"{baseRel}/{altAv}/Items"), baseRel, isPoi));
            }

            if (hasPoiInstaller) AddAvatarHubItemsCandidates("Assets/FuwakiePoiyomi", true);
            if (hasLilInstaller) AddAvatarHubItemsCandidates("Assets/AvatarDissolve", false);

            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string projectRoot = Path.GetFullPath(".").Replace('\\', '/').TrimEnd('/');
            foreach (var cand in candidateRoots)
            {
                if (!Directory.Exists(cand.absDir)) continue;
                try
                {
                    foreach (string jf in Directory.GetFiles(cand.absDir, "EffectManifest.json", SearchOption.AllDirectories))
                    {
                        if (!seenFiles.Add(jf)) continue;
                        try
                        {
                            var dto = JsonUtility.FromJson<ExternalFuwakieManifestDto>(File.ReadAllText(jf));
                            if (dto != null && dto.isItemMode && !string.IsNullOrEmpty(dto.parameterName))
                            {
                                string fullDir = (Path.GetDirectoryName(jf) ?? string.Empty).Replace('\\', '/');
                                string relDir = fullDir.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase)
                                    ? fullDir.Substring(projectRoot.Length + 1)
                                    : fullDir;
                                dto.folderPath = relDir;
                                dto.isPoiyomi = cand.isPoi;
                                results.Add(dto);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return results;
        }

        public static List<ExternalFuwakieConflictInfo> FindConflictingStandaloneFuwakieItemEffects(
            GameObject avatarRoot,
            IEnumerable<GameObject> studioManagedObjects)
        {
            var conflicts = new List<ExternalFuwakieConflictInfo>();
            if (avatarRoot == null || studioManagedObjects == null) return conflicts;

            var studioPathToName = new List<(string path, string name)>();
            var seenStudioPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Transform avTr = avatarRoot.transform;
            foreach (var g in studioManagedObjects)
            {
                if (g == null || g == avatarRoot || !g.transform.IsChildOf(avTr)) continue;
                string rp = AnimationUtility.CalculateTransformPath(g.transform, avTr).Replace('\\', '/');
                if (!string.IsNullOrEmpty(rp) && seenStudioPaths.Add(rp))
                    studioPathToName.Add((rp, g.name));
            }
            if (studioPathToName.Count == 0) return conflicts;

            var manifests = ScanActiveFuwakieItemManifests(avatarRoot);
            foreach (var m in manifests)
            {
                if (m == null || !m.isItemMode) continue;
                var extPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (m.targetObjectPaths != null)
                    foreach (var p in m.targetObjectPaths) if (!string.IsNullOrEmpty(p)) extPaths.Add(p.Replace('\\', '/'));
                if (m.swapObjectBPaths != null)
                    foreach (var p in m.swapObjectBPaths) if (!string.IsNullOrEmpty(p)) extPaths.Add(p.Replace('\\', '/'));
                if (m.multiOutfitSlotPaths != null)
                {
                    foreach (var raw in m.multiOutfitSlotPaths)
                    {
                        if (string.IsNullOrEmpty(raw)) continue;
                        foreach (var p in raw.Split('|'))
                            if (!string.IsNullOrEmpty(p)) extPaths.Add(p.Replace('\\', '/'));
                    }
                }
                if (extPaths.Count == 0) continue;

                var overlapNames = new List<string>();
                foreach (var sp in studioPathToName)
                {
                    bool overlaps = extPaths.Any(ep =>
                        string.Equals(sp.path, ep, StringComparison.OrdinalIgnoreCase) ||
                        sp.path.StartsWith(ep + "/", StringComparison.OrdinalIgnoreCase) ||
                        ep.StartsWith(sp.path + "/", StringComparison.OrdinalIgnoreCase));
                    if (overlaps && !overlapNames.Contains(sp.name))
                        overlapNames.Add(sp.name);
                }

                if (overlapNames.Count > 0)
                {
                    conflicts.Add(new ExternalFuwakieConflictInfo
                    {
                        effectName = !string.IsNullOrEmpty(m.effectName) ? m.effectName : m.parameterName,
                        folderPath = m.folderPath ?? string.Empty,
                        isPoiyomi = m.isPoiyomi,
                        overlappingObjectNames = overlapNames
                    });
                }
            }
            return conflicts;
        }

        public static bool TryDeleteStandaloneFuwakieEffect(GameObject avatarRoot, ExternalFuwakieConflictInfo conflict)
        {
            if (avatarRoot == null || conflict == null) return false;
            string typeFullName = conflict.isPoiyomi
                ? "PoiyomiDissolveSystem.PoiyomiDissolveAnimatorBuilder"
                : "AvatarDissolve.AvatarDissolveAnimatorBuilder";
            string baseOut = conflict.isPoiyomi ? "Assets/FuwakiePoiyomi" : "Assets/AvatarDissolve";

            Type builderType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    builderType = asm.GetType(typeFullName);
                    if (builderType != null) break;
                }
                catch { }
            }
            if (builderType == null) return false;

            try
            {
                string safeAv = RadialRichTextUtility.SanitizeFileName(avatarRoot.name);
                string hubDir = $"{baseOut}/{safeAv}";
                if (!string.IsNullOrEmpty(conflict.folderPath))
                {
                    int idxItems = conflict.folderPath.IndexOf("/Items/", StringComparison.OrdinalIgnoreCase);
                    if (idxItems > 0)
                        hubDir = conflict.folderPath.Substring(0, idxItems);
                }

                var loadMi = builderType.GetMethod("LoadAllAvatarEffectManifests", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                var delMi = builderType.GetMethod("DeleteSavedItemEffectByManifest", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (loadMi == null || delMi == null) return false;

                var listObj = loadMi.Invoke(null, new object[] { hubDir }) as System.Collections.IEnumerable;
                if (listObj == null) return false;

                object matchedManifest = null;
                foreach (var item in listObj)
                {
                    if (item == null) continue;
                    var it = item.GetType();
                    string fPath = it.GetField("folderPath")?.GetValue(item) as string ?? string.Empty;
                    string eName = it.GetField("effectName")?.GetValue(item) as string ?? string.Empty;
                    if ((!string.IsNullOrEmpty(conflict.folderPath) && string.Equals(fPath.Replace('\\', '/'), conflict.folderPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(conflict.effectName) && string.Equals(eName, conflict.effectName, StringComparison.OrdinalIgnoreCase)))
                    {
                        matchedManifest = item;
                        break;
                    }
                }
                if (matchedManifest == null) return false;

                delMi.Invoke(null, new object[] { avatarRoot, matchedManifest, baseOut });
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VrcRadialMenuStudio] Failed to remove conflicting Fuwakie effect '{conflict.effectName}': {ex.Message}");
                return false;
            }
        }

        private static HashSet<string> GetRelPathSet(GameObject avatarRoot, IEnumerable<GameObject> objs)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (avatarRoot == null || objs == null) return set;
            foreach (var g in objs)
            {
                if (g == null || g == avatarRoot || !g.transform.IsChildOf(avatarRoot.transform)) continue;
                string rp = AnimationUtility.CalculateTransformPath(g.transform, avatarRoot.transform);
                if (!string.IsNullOrEmpty(rp)) set.Add(rp);
            }
            return set;
        }

        private static bool PathSetsMatch(HashSet<string> a, IEnumerable<string> b)
        {
            if (a == null || a.Count == 0 || b == null) return false;
            var bSet = new HashSet<string>(b.Where(s => !string.IsNullOrEmpty(s)), StringComparer.Ordinal);
            return bSet.Count == a.Count && a.SetEquals(bSet);
        }

        public static bool TryFindExistingFuwakieOutfitBinding(
            GameObject avatarRoot,
            List<RadialMenuNode> outfits,
            out string existingParamName,
            out List<float> slotControlValues)
        {
            existingParamName = string.Empty;
            slotControlValues = null;
            if (avatarRoot == null || outfits == null || outfits.Count == 0) return false;

            var manifests = ScanActiveFuwakieItemManifests(avatarRoot);
            foreach (var m in manifests)
            {
                if (!m.isMultiOutfit || m.multiOutfitSlotPaths == null || m.multiOutfitSlotPaths.Count < outfits.Count)
                    continue;

                var mappedVals = new List<float>();
                bool allMatched = true;
                for (int i = 0; i < outfits.Count; i++)
                {
                    var nodePaths = GetRelPathSet(avatarRoot, outfits[i]?.targetObjects);
                    int foundSlot = -1;
                    for (int k = 0; k < m.multiOutfitSlotPaths.Count; k++)
                    {
                        var slotPaths = (m.multiOutfitSlotPaths[k] ?? string.Empty).Split('|');
                        if (PathSetsMatch(nodePaths, slotPaths))
                        {
                            foundSlot = k;
                            break;
                        }
                    }
                    if (foundSlot < 0) { allMatched = false; break; }
                    mappedVals.Add((float)foundSlot);
                }

                if (allMatched)
                {
                    existingParamName = m.parameterName;
                    slotControlValues = mappedVals;
                    return true;
                }
            }
            return false;
        }

        public static bool TryFindExistingFuwakieItemBinding(
            GameObject avatarRoot,
            List<GameObject> targetObjects,
            out string existingParamName)
        {
            existingParamName = string.Empty;
            var nodePaths = GetRelPathSet(avatarRoot, targetObjects);
            if (nodePaths.Count == 0) return false;

            var manifests = ScanActiveFuwakieItemManifests(avatarRoot);
            foreach (var m in manifests)
            {
                if (m.isMultiOutfit || m.isOutfitSwap) continue;
                if (PathSetsMatch(nodePaths, m.targetObjectPaths))
                {
                    existingParamName = m.parameterName;
                    return true;
                }
            }
            return false;
        }

        public static void RemoveRadialVfxObject(GameObject avatarRoot, string vfxId)
        {
            if (avatarRoot == null || string.IsNullOrEmpty(vfxId)) return;
            string expectedName = "FuwakieRadialVfx_" + RadialRichTextUtility.SanitizeFileName(vfxId);
            foreach (var t in avatarRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t != avatarRoot.transform && t.name == expectedName)
                {
                    Undo.DestroyObjectImmediate(t.gameObject);
                    break;
                }
            }
        }

        private static bool TryInvokeStaticMethod(string typeFullName, string methodName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(typeFullName);
                    if (t == null) continue;
                    var m = t.GetMethod(methodName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    if (m != null && m.GetParameters().Length == 0)
                    {
                        m.Invoke(null, null);
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static RadialShaderFamily DetectShaderFamily(IEnumerable<GameObject> objects)
        {
            if (objects == null) return RadialShaderFamily.Unknown;
            int lilHits = 0;
            int poiHits = 0;

            foreach (var go in objects)
            {
                if (go == null) continue;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null) continue;
                        string sn = m.shader.name.ToLowerInvariant();
                        if (sn.Contains("liltoon") || sn.Contains("_lil/") || (m.HasProperty("_DissolveParams") && m.HasProperty("_DissolvePos")))
                            lilHits++;
                        else if (sn.Contains("poiyomi") || m.HasProperty("_DissolveAlpha") || m.HasProperty("_DissolveP2PWorldLocal") || m.HasProperty("_EnableDissolve") || m.HasProperty("_ShaderOptimizerEnabled"))
                            poiHits++;
                    }
                }
            }

            if (lilHits > 0 && lilHits >= poiHits) return RadialShaderFamily.LilToon;
            if (poiHits > 0) return RadialShaderFamily.Poiyomi;
            return RadialShaderFamily.Unknown;
        }

        public static RadialShaderFamily DetectFolderShaderFamily(RadialMenuNode folder)
        {
            if (folder == null || folder.children == null) return RadialShaderFamily.Unknown;
            var allObjs = folder.children
                .Where(c => c != null && c.slotKind == RadialSlotKind.ItemOrOutfit && c.targetObjects != null)
                .SelectMany(c => c.targetObjects);
            return DetectShaderFamily(allObjs);
        }

        public static RadialDissolveUsage CountLiteUsage(RadialMenuNode rootMenu, RadialMenuNode excludeNode = null)
        {
            var usage = new RadialDissolveUsage();
            if (rootMenu == null) return usage;

            void Walk(RadialMenuNode folder)
            {
                if (folder == null || folder.children == null) return;
                if (folder != rootMenu && folder != excludeNode &&
                    folder.folderMode == RadialFolderMode.Outfits &&
                    folder.transitionMode == RadialTransitionMode.Dissolve)
                {
                    var fam = DetectFolderShaderFamily(folder);
                    if (!IsFullInstalledFor(fam))
                        usage.liteOutfitFolderCount++;
                }

                foreach (var c in folder.children)
                {
                    if (c == null || c.slotKind == RadialSlotKind.Empty) continue;
                    if (c.IsFolder)
                    {
                        Walk(c);
                    }
                    else if (c != excludeNode &&
                             folder.folderMode != RadialFolderMode.Outfits &&
                             c.slotKind == RadialSlotKind.ItemOrOutfit &&
                             c.transitionMode == RadialTransitionMode.Dissolve)
                    {
                        var fam = DetectShaderFamily(c.targetObjects);
                        if (!IsFullInstalledFor(fam))
                            usage.liteItemCount++;
                    }
                }
            }

            Walk(rootMenu);
            return usage;
        }

        public static bool CanEnableDissolveOnNode(RadialMenuNode rootMenu, RadialMenuNode node, bool isOutfitFolder, RadialShaderFamily family, out string limitReasonRu, out string limitReasonEn)
        {
            limitReasonRu = string.Empty;
            limitReasonEn = string.Empty;
            // Бесплатная версия не ограничивает количество вещей/папок — ограничение только на 1 базовый стиль растворения.
            return true;
        }

        // ==========================================================================================
        // ЕДИНАЯ ЛИНИЯ СМЕНЫ (ТОЧНЫЙ РАСЧЁТ МИРОВЫХ ГРАНИЦ ПО ВЕРШИНАМ ДЛЯ ВСЕХ ОБЪЕКТОВ ГРУППЫ!)
        private static void MeasureDeepestChainLength(Transform tf, float accumulatedLen, Vector3 endpointLocal, out float maxLen, out Vector3 deepestTipWorld)
        {
            if (tf == null)
            {
                maxLen = accumulatedLen;
                deepestTipWorld = Vector3.zero;
                return;
            }

            if (tf.childCount == 0)
            {
                Vector3 endWorld = endpointLocal.sqrMagnitude > 1e-6f ? tf.TransformPoint(endpointLocal) : tf.position;
                maxLen = accumulatedLen + Vector3.Distance(tf.position, endWorld);
                deepestTipWorld = endWorld;
                return;
            }

            maxLen = accumulatedLen;
            deepestTipWorld = tf.position;
            for (int i = 0; i < tf.childCount; i++)
            {
                Transform ch = tf.GetChild(i);
                if (ch == null) continue;
                float seg = Vector3.Distance(tf.position, ch.position);
                MeasureDeepestChainLength(ch, accumulatedLen + seg, endpointLocal, out float chLen, out Vector3 chTip);
                if (chLen > maxLen)
                {
                    maxLen = chLen;
                    deepestTipWorld = chTip;
                }
            }
        }

        private static float EstimatePhysBoneGravityExtraDrop(GameObject go)
        {
            if (go == null) return 0f;
            float maxDrop = 0f;
            try
            {
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    string tn = mb.GetType().Name;
                    bool isPb = tn.IndexOf("VRCPhysBone", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isDb = !isPb && tn.IndexOf("DynamicBone", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isPb && !isDb) continue;

                    var so = new SerializedObject(mb);
                    if (isPb)
                    {
                        var gravProp = so.FindProperty("gravity");
                        float gravity = gravProp != null ? gravProp.floatValue : 0f;
                        if (gravity <= 0.01f) continue;

                        var rootProp = so.FindProperty("rootTransform");
                        Transform rootTf = (rootProp != null ? rootProp.objectReferenceValue as Transform : null) ?? mb.transform;
                        var endProp = so.FindProperty("endpointPosition");
                        Vector3 endLocal = endProp != null ? endProp.vector3Value : Vector3.zero;

                        MeasureDeepestChainLength(rootTf, 0f, endLocal, out float chainLen, out Vector3 tipWorld);
                        float currentDrop = rootTf.position.y - tipWorld.y;
                        float possibleDrop = Mathf.Max(0f, chainLen - Mathf.Max(0f, currentDrop));
                        float est = Mathf.Clamp(possibleDrop * Mathf.Clamp01(gravity * 2.0f), 0f, 0.25f);
                        if (est > maxDrop) maxDrop = est;
                    }
                    else
                    {
                        var gravProp = so.FindProperty("m_Gravity");
                        Vector3 gVec = gravProp != null ? gravProp.vector3Value : Vector3.zero;
                        if (gVec.y >= -0.001f) continue;

                        var rootProp = so.FindProperty("m_Root");
                        Transform rootTf = (rootProp != null ? rootProp.objectReferenceValue as Transform : null) ?? mb.transform;
                        MeasureDeepestChainLength(rootTf, 0f, Vector3.zero, out float chainLen, out Vector3 tipWorld);
                        float currentDrop = rootTf.position.y - tipWorld.y;
                        float possibleDrop = Mathf.Max(0f, chainLen - Mathf.Max(0f, currentDrop));
                        float est = Mathf.Clamp(possibleDrop * Mathf.Clamp01((-gVec.y) * 20f), 0f, 0.25f);
                        if (est > maxDrop) maxDrop = est;
                    }
                }
            }
            catch { }
            return maxDrop;
        }

        // ==========================================================================================
        public static void ComputeUnifiedWorldYBounds(IEnumerable<GameObject> groupObjects, out float sharedTopY, out float sharedBottomY)
        {
            sharedTopY = 1.2f;
            sharedBottomY = 0.2f;
            if (groupObjects == null) return;

            float minY = float.MaxValue;
            float maxY = float.MinValue;
            float maxGravityDrop = 0f;
            int samples = 0;
            var tempMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };

            try
            {
                foreach (var go in groupObjects.Where(g => g != null).Distinct())
                {
                    var tempActivated = new List<GameObject>();
                    try
                    {
                        var ancestorsToActivate = new List<GameObject>();
                        Transform cur = go.transform;
                        while (cur != null && cur.parent != null && !cur.gameObject.activeInHierarchy)
                        {
                            if (!cur.gameObject.activeSelf)
                                ancestorsToActivate.Add(cur.gameObject);
                            cur = cur.parent;
                        }
                        for (int idx = ancestorsToActivate.Count - 1; idx >= 0; idx--)
                        {
                            ancestorsToActivate[idx].SetActive(true);
                            tempActivated.Add(ancestorsToActivate[idx]);
                        }

                        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r == null) continue;
                            if (!r.gameObject.activeInHierarchy && !r.gameObject.activeSelf)
                            {
                                r.gameObject.SetActive(true);
                                tempActivated.Add(r.gameObject);
                            }

                            if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                            {
                                smr.BakeMesh(tempMesh, true);
                                var verts = tempMesh.vertices;
                                if (verts != null && verts.Length > 0)
                                {
                                    // Unity BakeMesh(..., useScale: true) делит вершины на smr.transform.lossyScale, чтобы результат
                                    // совпадал с локальным пространством smr.transform — поэтому перевод в мировые координаты
                                    // ОБЯЗАН использовать smr.transform.localToWorldMatrix (иначе меши со scale=0.01 раздуваются в 100x!).
                                    Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                                    int step = Math.Max(1, verts.Length / 800);
                                    for (int i = 0; i < verts.Length; i += step)
                                    {
                                        float y = l2w.MultiplyPoint3x4(verts[i]).y;
                                        if (float.IsNaN(y) || float.IsInfinity(y)) continue;
                                        if (y < minY) minY = y;
                                        if (y > maxY) maxY = y;
                                        samples++;
                                    }
                                }
                                else if (smr.bounds.size.sqrMagnitude > 1e-6f)
                                {
                                    if (smr.bounds.min.y < minY) minY = smr.bounds.min.y;
                                    if (smr.bounds.max.y > maxY) maxY = smr.bounds.max.y;
                                    samples += 2;
                                }
                                tempMesh.Clear();
                            }
                            else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf != null && mf.sharedMesh != null)
                            {
                                var verts = mf.sharedMesh.vertices;
                                if (verts != null && verts.Length > 0)
                                {
                                    Matrix4x4 l2w = r.transform.localToWorldMatrix;
                                    int step = Math.Max(1, verts.Length / 800);
                                    for (int i = 0; i < verts.Length; i += step)
                                    {
                                        float y = l2w.MultiplyPoint3x4(verts[i]).y;
                                        if (y < minY) minY = y;
                                        if (y > maxY) maxY = y;
                                        samples++;
                                    }
                                }
                            }
                        }

                        float gravDrop = EstimatePhysBoneGravityExtraDrop(go);
                        if (gravDrop > maxGravityDrop) maxGravityDrop = gravDrop;
                    }
                    finally
                    {
                        for (int idx = tempActivated.Count - 1; idx >= 0; idx--)
                        {
                            if (tempActivated[idx] != null)
                                tempActivated[idx].SetActive(false);
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempMesh);
            }

            if (samples > 0 && maxY > minY + 1e-4f)
            {
                float spanY = maxY - minY;
                float pad = Mathf.Clamp(spanY * 0.06f, 0.004f, 0.025f);
                sharedTopY = maxY + pad;
                sharedBottomY = minY - pad - maxGravityDrop;
            }
        }

        // ==========================================================================================
        // АВТОНОМНЫЕ ХЕЛПЕРЫ ШЕЙДЕРОВ POIYOMI (ShaderUtil) И ПРОСТРАНСТВА MODULAR AVATAR / rootBone
        // ==========================================================================================
        internal static string ResolvePoiyomiVectorProp(Material mat, string[] exactCandidates, string fuzzyKeyword, string[] fuzzyExclude)
        {
            if (mat == null || mat.shader == null) return null;
            Shader s = mat.shader;
            int count = ShaderUtil.GetPropertyCount(s);

            if (exactCandidates != null)
            {
                foreach (string cand in exactCandidates)
                {
                    if (string.IsNullOrEmpty(cand)) continue;
                    for (int i = 0; i < count; i++)
                    {
                        if (ShaderUtil.GetPropertyName(s, i) == cand &&
                            ShaderUtil.GetPropertyType(s, i) == ShaderUtil.ShaderPropertyType.Vector)
                        {
                            return cand;
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(fuzzyKeyword))
            {
                for (int i = 0; i < count; i++)
                {
                    if (ShaderUtil.GetPropertyType(s, i) != ShaderUtil.ShaderPropertyType.Vector) continue;
                    string pname = ShaderUtil.GetPropertyName(s, i) ?? string.Empty;
                    string pdesc = ShaderUtil.GetPropertyDescription(s, i) ?? string.Empty;
                    string lowName = pname.ToLowerInvariant();
                    string lowDesc = pdesc.ToLowerInvariant();
                    if (!lowName.Contains("dissolve") && !lowDesc.Contains("dissolve")) continue;
                    if (!lowName.Contains(fuzzyKeyword) && !lowDesc.Contains(fuzzyKeyword)) continue;

                    bool excluded = false;
                    if (fuzzyExclude != null)
                    {
                        foreach (string ex in fuzzyExclude)
                        {
                            if (!string.IsNullOrEmpty(ex) && lowName.Contains(ex)) { excluded = true; break; }
                        }
                    }
                    if (!excluded) return pname;
                }
            }
            return null;
        }

        internal static string ResolvePoiyomiStartPointProp(Material mat)
        {
            return ResolvePoiyomiVectorProp(
                mat,
                new[] { "_DissolveP2PStartPoint", "_DissolveStartPoint", "_DissolvePointToPointStartPoint", "_DissolveP2PStart" },
                "start",
                new[] { "uv", "tile" });
        }

        internal static string ResolvePoiyomiEndPointProp(Material mat)
        {
            return ResolvePoiyomiVectorProp(
                mat,
                new[] { "_DissolveP2PEndPoint", "_DissolveEndPoint", "_DissolvePointToPointEndPoint", "_DissolveP2PEnd" },
                "end",
                new[] { "uv", "tile", "blend" });
        }

        internal static string ResolvePoiyomiScalarProp(Material mat, string[] exactCandidates)
        {
            if (mat == null || mat.shader == null || exactCandidates == null) return null;
            Shader s = mat.shader;
            int count = ShaderUtil.GetPropertyCount(s);
            foreach (string cand in exactCandidates)
            {
                if (string.IsNullOrEmpty(cand)) continue;
                for (int i = 0; i < count; i++)
                {
                    if (ShaderUtil.GetPropertyName(s, i) != cand) continue;
                    var pt = ShaderUtil.GetPropertyType(s, i);
                    if (pt == ShaderUtil.ShaderPropertyType.Float || pt == ShaderUtil.ShaderPropertyType.Range)
                        return cand;
                }
            }
            return null;
        }

        private static Shader FindUnlockedPoiyomiFallbackShader(string origNameHint, string shaderNameHint)
        {
            string low = ((origNameHint ?? string.Empty) + " " + (shaderNameHint ?? string.Empty)).ToLowerInvariant();
            bool isPro = low.Contains("pro");
            string[] candidates = isPro
                ? new[] { ".poiyomi/Poiyomi Pro", "poiyomi/Poiyomi Pro", ".poiyomi/Poiyomi Toon", "poiyomi/Poiyomi Toon", "Hidden/poiyomi/Poiyomi Toon" }
                : new[] { ".poiyomi/Poiyomi Toon", "poiyomi/Poiyomi Toon", ".poiyomi/Poiyomi Pro", "poiyomi/Poiyomi Pro", "Hidden/poiyomi/Poiyomi Toon" };
            foreach (string c in candidates)
            {
                Shader s = Shader.Find(c);
                if (s != null) return s;
            }
            return null;
        }

        internal static List<string> GetRenamedAnimatedProperties(Material mat)
        {
            var list = new List<string>();
            if (mat == null) return list;
            try
            {
                var so = new SerializedObject(mat);
                var tagMap = so.FindProperty("stringTagMap");
                if (tagMap != null && tagMap.isArray)
                {
                    for (int i = 0; i < tagMap.arraySize; i++)
                    {
                        var el = tagMap.GetArrayElementAtIndex(i);
                        string key = el.FindPropertyRelative("first")?.stringValue;
                        string val = el.FindPropertyRelative("second")?.stringValue;
                        if (val == "2" && !string.IsNullOrEmpty(key) && key.EndsWith("Animated", StringComparison.Ordinal) && key.Length > "Animated".Length)
                            list.Add(key.Substring(0, key.Length - "Animated".Length));
                    }
                }
            }
            catch { }
            return list;
        }

        internal static bool HasRenamedAnimatedProperties(Material mat) => mat != null && GetRenamedAnimatedProperties(mat).Count > 0;

        internal static string GetRenamedPropertySuffix(Material mat)
        {
            if (mat == null) return string.Empty;
            string raw = mat.GetTag("thry_rename_suffix", false);
            if (string.IsNullOrEmpty(raw))
                raw = mat.GetTag("thry_locked_rename_suffix", false);
            if (string.IsNullOrEmpty(raw))
                raw = mat.name ?? string.Empty;
            return System.Text.RegularExpressions.Regex.Replace(raw, @"[^a-zA-Z0-9]", string.Empty);
        }

        internal static void SyncRenamedUdimDiscardValuesToBase(Material targetMat, Material sourceMat = null)
        {
            if (targetMat == null) return;
            Material src = sourceMat != null ? sourceMat : targetMat;
            try
            {
                var so = new SerializedObject(src);
                var floatsProp = so.FindProperty("m_SavedProperties.m_Floats");
                if (floatsProp == null || !floatsProp.isArray) return;

                bool udimEnabled = src.IsKeywordEnabled("POI_UDIMDISCARD") ||
                                   (src.HasProperty("_EnableUDIMDiscardOptions") && src.GetFloat("_EnableUDIMDiscardOptions") > 0.5f);
                if (!udimEnabled)
                {
                    for (int i = 0; i < floatsProp.arraySize; i++)
                    {
                        var el = floatsProp.GetArrayElementAtIndex(i);
                        string key = el.FindPropertyRelative("first")?.stringValue;
                        if (string.Equals(key, "_EnableUDIMDiscardOptions", StringComparison.Ordinal) &&
                            el.FindPropertyRelative("second").floatValue > 0.5f)
                        {
                            udimEnabled = true;
                            break;
                        }
                    }
                }
                if (!udimEnabled) return;

                string ownSuffix = GetRenamedPropertySuffix(src);
                var renamedBaseProps = new HashSet<string>(GetRenamedAnimatedProperties(src), StringComparer.Ordinal);
                var ownByBase = new Dictionary<string, float>(StringComparer.Ordinal);
                var fallbackByBase = new Dictionary<string, float>(StringComparer.Ordinal);

                for (int i = 0; i < floatsProp.arraySize; i++)
                {
                    var el = floatsProp.GetArrayElementAtIndex(i);
                    string key = el.FindPropertyRelative("first")?.stringValue;
                    if (string.IsNullOrEmpty(key) || !key.StartsWith("_UDIMDiscardRow", StringComparison.Ordinal))
                        continue;

                    var m = System.Text.RegularExpressions.Regex.Match(key, @"^(_UDIMDiscardRow\d+_\d+)_(.+)$");
                    if (!m.Success) continue;

                    string baseProp = m.Groups[1].Value;
                    string propSuffix = m.Groups[2].Value;
                    float val = el.FindPropertyRelative("second").floatValue;
                    if (!string.IsNullOrEmpty(ownSuffix) && string.Equals(propSuffix, ownSuffix, StringComparison.Ordinal))
                    {
                        if (renamedBaseProps.Count == 0 || renamedBaseProps.Contains(baseProp))
                            ownByBase[baseProp] = val;
                    }
                    else if (renamedBaseProps.Contains(baseProp) && val > 0.001f)
                    {
                        fallbackByBase[baseProp] = val;
                    }
                }

                var toApply = ownByBase.Count > 0 ? ownByBase : fallbackByBase;
                bool changed = false;
                foreach (var kv in toApply)
                {
                    if (targetMat.HasProperty(kv.Key) && Mathf.Abs(targetMat.GetFloat(kv.Key) - kv.Value) > 0.001f)
                    {
                        targetMat.SetFloat(kv.Key, kv.Value);
                        changed = true;
                    }
                }
                if (changed)
                    EditorUtility.SetDirty(targetMat);
            }
            catch { }
        }

        private static readonly List<Material> PendingDeferredLiteLockQueue = new List<Material>();
        private static bool DeferredLiteLockScheduled;

        internal static bool IsPoiyomiLockedMaterial(Material m)
        {
            if (m == null || m.shader == null) return false;
            string sname = m.shader.name ?? string.Empty;
            return sname.StartsWith("Hidden/Locked/", StringComparison.OrdinalIgnoreCase) ||
                   sname.IndexOf("/Locked/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsPoiyomiLiteMaterial(Material m)
        {
            if (m == null || m.shader == null) return false;
            string sn = (m.shader.name ?? string.Empty).ToLowerInvariant();
            if (sn.Contains("liltoon") || sn.Contains("_lil/")) return false;
            return sn.Contains("poiyomi") || m.HasProperty("_DissolveAlpha") || m.HasProperty("_DissolveP2PWorldLocal") || m.HasProperty("_ShaderOptimizerEnabled");
        }

        internal static void ScheduleSafeDeferredLiteLock(IEnumerable<Material> materials)
        {
            if (materials == null) return;
            foreach (var m in materials)
            {
                if (m == null || IsPoiyomiLockedMaterial(m) || !IsPoiyomiLiteMaterial(m)) continue;
                if (!PendingDeferredLiteLockQueue.Contains(m))
                    PendingDeferredLiteLockQueue.Add(m);
            }
            if (PendingDeferredLiteLockQueue.Count == 0 || DeferredLiteLockScheduled) return;

            DeferredLiteLockScheduled = true;
            EditorApplication.delayCall += ProcessNextLiteLockBatch;
        }

        private static void ProcessNextLiteLockBatch()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += ProcessNextLiteLockBatch;
                return;
            }

            PendingDeferredLiteLockQueue.RemoveAll(m => m == null || IsPoiyomiLockedMaterial(m));
            if (PendingDeferredLiteLockQueue.Count == 0)
            {
                DeferredLiteLockScheduled = false;
                AssetDatabase.SaveAssets();
                SceneView.RepaintAll();
                return;
            }

            const int batchSize = 4;
            int count = Mathf.Min(batchSize, PendingDeferredLiteLockQueue.Count);
            var batch = PendingDeferredLiteLockQueue.GetRange(0, count);
            PendingDeferredLiteLockQueue.RemoveRange(0, count);

            TryInvokeThryLockMaterials(batch);

            if (PendingDeferredLiteLockQueue.Count > 0)
            {
                EditorApplication.delayCall += ProcessNextLiteLockBatch;
            }
            else
            {
                DeferredLiteLockScheduled = false;
                AssetDatabase.SaveAssets();
                SceneView.RepaintAll();
            }
        }

        private static void TryInvokeThryLockMaterials(List<Material> batch)
        {
            var list = batch?.Where(m => m != null && !IsPoiyomiLockedMaterial(m) && IsPoiyomiLiteMaterial(m)).Distinct().ToList();
            if (list == null || list.Count == 0) return;

            Type optType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                optType = asm.GetType("Thry.ShaderOptimizer") ?? asm.GetType("Thry.ThryEditor.ShaderOptimizer");
                if (optType != null) break;
            }
            if (optType == null) return;

            try
            {
                foreach (var mi in optType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (mi.Name != "LockMaterials") continue;
                    var ps = mi.GetParameters();
                    if (ps.Length == 0) continue;
                    if (!typeof(IEnumerable<Material>).IsAssignableFrom(ps[0].ParameterType) &&
                        ps[0].ParameterType != typeof(Material[]))
                        continue;

                    object firstArg = ps[0].ParameterType == typeof(Material[]) ? (object)list.ToArray() : list;
                    var args = new object[ps.Length];
                    args[0] = firstArg;
                    for (int i = 1; i < ps.Length; i++)
                    {
                        if (ps[i].HasDefaultValue) args[i] = ps[i].DefaultValue;
                        else args[i] = ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
                    }
                    mi.Invoke(null, args);
                    return;
                }
            }
            catch { }
        }

        internal static void TryUnlockPoiyomiShader(Material mat)
        {
            if (mat == null || mat.shader == null) return;
            string sname = mat.shader.name;
            bool isLocked = sname.StartsWith("Hidden/Locked/", StringComparison.OrdinalIgnoreCase) ||
                            sname.IndexOf("/Locked/", StringComparison.OrdinalIgnoreCase) >= 0;

            mat.SetOverrideTag("AllLockedGUIDS", string.Empty);
            if (!isLocked)
            {
                if (mat.HasProperty("_ShaderOptimizerEnabled"))
                    mat.SetFloat("_ShaderOptimizerEnabled", 0f);
                return;
            }

            // Никогда не вызываем Thry.ShaderOptimizer.UnlockMaterials — она удаляет OptimizedShaders/
            // и портит исходные материалы аватара. Разблокируем только сам клон локально!
            Shader foundOrig = null;
            string origTag = mat.GetTag("OriginalShader", false);
            if (!string.IsNullOrEmpty(origTag))
                foundOrig = Shader.Find(origTag);

            if (foundOrig == null && sname.StartsWith("Hidden/Locked/", StringComparison.OrdinalIgnoreCase))
            {
                string sub = sname.Substring("Hidden/Locked/".Length);
                int lastSlash = sub.LastIndexOf('/');
                if (lastSlash > 0)
                    foundOrig = Shader.Find(sub.Substring(0, lastSlash));
            }

            if (foundOrig == null)
                foundOrig = FindUnlockedPoiyomiFallbackShader(origTag, sname);

            if (foundOrig != null)
            {
                int savedQueue = mat.renderQueue;
                string savedRenderType = mat.GetTag("RenderType", false);
                string savedVrcFallback = mat.GetTag("VRCFallback", false);
                string savedOrigKeywords = mat.GetTag("OriginalKeywords", false);

                var strippedTexGuids = new List<(string texProp, string guid)>();
                try
                {
                    foreach (string texName in mat.GetTexturePropertyNames())
                    {
                        string guid = mat.GetTag("_stripped_tex_" + texName, false);
                        if (!string.IsNullOrWhiteSpace(guid))
                            strippedTexGuids.Add((texName, guid));
                    }
                }
                catch { }

                mat.shader = foundOrig;
                if (savedQueue > 0) mat.renderQueue = savedQueue;
                if (!string.IsNullOrEmpty(savedRenderType)) mat.SetOverrideTag("RenderType", savedRenderType);
                if (!string.IsNullOrEmpty(savedVrcFallback)) mat.SetOverrideTag("VRCFallback", savedVrcFallback);
                if (!string.IsNullOrEmpty(savedOrigKeywords))
                    mat.shaderKeywords = savedOrigKeywords.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                foreach (var st in strippedTexGuids)
                {
                    mat.SetOverrideTag("_stripped_tex_" + st.texProp, string.Empty);
                    string tp = AssetDatabase.GUIDToAssetPath(st.guid);
                    if (!string.IsNullOrEmpty(tp) && mat.HasProperty(st.texProp))
                        mat.SetTexture(st.texProp, AssetDatabase.LoadAssetAtPath<Texture>(tp));
                }
            }

            mat.SetOverrideTag("AllLockedGUIDS", string.Empty);
            mat.SetOverrideTag("thry_locked_rename_suffix", string.Empty);
            if (mat.HasProperty("_ShaderOptimizerEnabled"))
                mat.SetFloat("_ShaderOptimizerEnabled", 0f);
        }

        private static Transform ResolveAvatarObjRef(SerializedProperty objRefProp, Transform rootTf)
        {
            if (objRefProp == null) return null;
            if (objRefProp.propertyType == SerializedPropertyType.ObjectReference && objRefProp.objectReferenceValue != null)
            {
                if (objRefProp.objectReferenceValue is GameObject go) return go.transform;
                if (objRefProp.objectReferenceValue is Transform tr) return tr;
                if (objRefProp.objectReferenceValue is Component comp) return comp.transform;
            }
            var targetObjProp = objRefProp.FindPropertyRelative("targetObject");
            if (targetObjProp != null && targetObjProp.objectReferenceValue != null)
            {
                if (targetObjProp.objectReferenceValue is GameObject tgo) return tgo.transform;
                if (targetObjProp.objectReferenceValue is Transform ttr) return ttr;
                if (targetObjProp.objectReferenceValue is Component tcomp) return tcomp.transform;
            }
            var refPathProp = objRefProp.FindPropertyRelative("referencePath");
            if (refPathProp != null && !string.IsNullOrEmpty(refPathProp.stringValue) && rootTf != null)
            {
                Transform found = rootTf.Find(refPathProp.stringValue);
                if (found != null) return found;
            }
            return null;
        }

        private static Transform TryResolveMaRootBoneOverride(Renderer r, Transform rootTf)
        {
            if (r == null) return null;
            Transform cur = r.transform;
            Transform fallbackSetOrInherit = null;
            while (cur != null)
            {
                foreach (var comp in cur.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    if (comp.GetType().Name.IndexOf("ModularAvatarMeshSettings", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var so = new SerializedObject(comp);
                    var inheritProp = so.FindProperty("InheritBounds")
                                   ?? so.FindProperty("inheritBounds")
                                   ?? so.FindProperty("InheritMode")
                                   ?? so.FindProperty("inheritMode");
                    // ModularAvatarMeshSettings.InheritMode: 0 = Inherit, 1 = Set, 2 = DontSet, 3 = SetOrInherit
                    int mode = (inheritProp != null && inheritProp.propertyType == SerializedPropertyType.Enum)
                        ? inheritProp.enumValueIndex
                        : 1;
                    if (mode == 0) continue; // Inherit: defer to parent ModularAvatarMeshSettings
                    if (mode == 2) return null; // DontSet: explicitly keep renderer's own rootBone
                    var rbProp = so.FindProperty("RootBone") ?? so.FindProperty("rootBone") ?? so.FindProperty("m_rootBone");
                    Transform resolved = ResolveAvatarObjRef(rbProp, rootTf);
                    if (mode == 1) // Set: authoritative override
                    {
                        if (resolved != null) return resolved;
                    }
                    else if (mode == 3) // SetOrInherit: use if no ancestor overrides with Set / DontSet
                    {
                        if (fallbackSetOrInherit == null && resolved != null)
                            fallbackSetOrInherit = resolved;
                    }
                }
                if (cur == rootTf) break;
                cur = cur.parent;
            }
            return fallbackSetOrInherit;
        }

        private static Transform TryResolveMaMergedBone(Transform bone, Transform rootTf)
        {
            if (bone == null) return null;
            Transform cur = bone;
            while (cur != null)
            {
                foreach (var comp in cur.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    if (comp.GetType().Name.IndexOf("ModularAvatarMergeArmature", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var so = new SerializedObject(comp);
                    var mergeTargetProp = so.FindProperty("mergeTarget") ?? so.FindProperty("MergeTarget");
                    Transform targetArmature = ResolveAvatarObjRef(mergeTargetProp, rootTf);
                    if (targetArmature == null) continue;
                    if (bone == cur) return targetArmature;

                    string prefix = so.FindProperty("prefix")?.stringValue ?? string.Empty;
                    string suffix = so.FindProperty("suffix")?.stringValue ?? string.Empty;
                    var chain = new List<string>();
                    Transform walk = bone;
                    while (walk != null && walk != cur)
                    {
                        string seg = walk.name;
                        if (!string.IsNullOrEmpty(prefix) && seg.StartsWith(prefix, StringComparison.Ordinal))
                            seg = seg.Substring(prefix.Length);
                        if (!string.IsNullOrEmpty(suffix) && seg.EndsWith(suffix, StringComparison.Ordinal))
                            seg = seg.Substring(0, seg.Length - suffix.Length);
                        chain.Add(seg);
                        walk = walk.parent;
                    }
                    chain.Reverse();

                    Transform mapped = targetArmature;
                    foreach (string seg in chain)
                    {
                        Transform next = mapped.Find(seg);
                        if (next == null)
                        {
                            foreach (Transform ch in mapped)
                            {
                                if (string.Equals(ch.name, seg, StringComparison.OrdinalIgnoreCase))
                                {
                                    next = ch;
                                    break;
                                }
                            }
                        }
                        if (next == null) { mapped = null; break; }
                        mapped = next;
                    }
                    if (mapped != null) return mapped;
                }
                if (cur == rootTf) break;
                cur = cur.parent;
            }
            return null;
        }

        private static bool HasMaOutfitNearby(Renderer r, Transform rootTf)
        {
            if (r == null) return false;
            Transform cur = r.transform;
            while (cur != null)
            {
                foreach (var comp in cur.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    string tn = comp.GetType().Name;
                    if (tn.IndexOf("ModularAvatarMeshSettings", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tn.IndexOf("ModularAvatarMergeArmature", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                if (cur == rootTf) break;
                cur = cur.parent;
            }
            return false;
        }

        private static Transform ResolveShaderSpaceTransform(Renderer r, GameObject avatarRoot)
        {
            if (r == null) return null;
            Transform rootTf = avatarRoot != null ? avatarRoot.transform : r.transform.root;
            if (r is SkinnedMeshRenderer smr)
            {
                Transform maRoot = TryResolveMaRootBoneOverride(r, rootTf);
                if (maRoot != null) return maRoot;

                if (smr.rootBone != null)
                {
                    Transform merged = TryResolveMaMergedBone(smr.rootBone, rootTf);
                    if (merged != null) return merged;
                    return smr.rootBone;
                }

                if (HasMaOutfitNearby(r, rootTf))
                {
                    var anim = rootTf.GetComponent<Animator>() ?? rootTf.GetComponentInChildren<Animator>(true);
                    if (anim != null && anim.isHuman)
                    {
                        Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                        if (hips != null) return hips;
                    }
                }
            }
            return r.transform;
        }

    }
}
#endif

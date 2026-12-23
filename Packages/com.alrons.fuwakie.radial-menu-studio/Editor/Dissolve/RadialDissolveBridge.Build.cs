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
    public static partial class VrcRadialDissolveBridge
    {
        // ==========================================================================================
        // ПОДГОТОВКА МАТЕРИАЛОВ (LILTOON + POIYOMI 8.x/9.3/10.0/11.0, БЕЗ VFX И ЧАСТИЦ)
        // ==========================================================================================
        private static Material cachedLiteInvisibleClipMat;

        private const string SharedLiteAssetsFolder = "Assets/VrcRadialMenuStudio/Shared";

        private static void EnsureLiteNoiseTextureMipStreaming(string assetPath, Texture2D tex)
        {
            if (!string.IsNullOrEmpty(assetPath) && AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                bool needReimport =
                    ti.textureType != TextureImporterType.Default ||
                    ti.sRGBTexture ||
                    ti.wrapMode != TextureWrapMode.Repeat ||
                    ti.filterMode != FilterMode.Bilinear ||
                    !ti.mipmapEnabled ||
                    !ti.streamingMipmaps ||
                    ti.maxTextureSize != 256 ||
                    ti.textureCompression != TextureImporterCompression.Compressed ||
                    !ti.crunchedCompression ||
                    ti.compressionQuality != 80;
                if (needReimport)
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = false;
                    ti.wrapMode = TextureWrapMode.Repeat;
                    ti.filterMode = FilterMode.Bilinear;
                    ti.mipmapEnabled = true;
                    ti.streamingMipmaps = true;
                    ti.maxTextureSize = 256;
                    ti.textureCompression = TextureImporterCompression.Compressed;
                    ti.crunchedCompression = true;
                    ti.compressionQuality = 80;
                    ti.SaveAndReimport();
                }
                return;
            }

            if (tex != null)
            {
                try
                {
                    var so = new SerializedObject(tex);
                    var prop = so.FindProperty("m_StreamingMipmaps");
                    if (prop != null && prop.propertyType == SerializedPropertyType.Boolean && !prop.boolValue)
                    {
                        prop.boolValue = true;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(tex);
                    }
                }
                catch { }
            }
        }

        private static Texture2D GetOrCreateLiteNoiseTextureAsset(string liteMatFolder)
        {
            string sharedFolder = SharedLiteAssetsFolder;
            if (VrcRadialMenuBuilder.EnsureAssetFolder(sharedFolder) == null && !string.IsNullOrEmpty(liteMatFolder))
                sharedFolder = liteMatFolder;
            if (string.IsNullOrEmpty(sharedFolder)) return null;

            // Включаем Mip Streaming на старых LiteDissolveNoise.asset, если они ещё используются материалами
            string legacySharedAsset = $"{sharedFolder}/LiteDissolveNoise.asset";
            var legacySharedTex = AssetDatabase.LoadAssetAtPath<Texture2D>(legacySharedAsset);
            if (legacySharedTex != null)
                EnsureLiteNoiseTextureMipStreaming(legacySharedAsset, legacySharedTex);

            if (!string.IsNullOrEmpty(liteMatFolder))
            {
                string legacyLocalAsset = $"{liteMatFolder}/LiteDissolveNoise.asset";
                if (!string.Equals(legacyLocalAsset, legacySharedAsset, StringComparison.OrdinalIgnoreCase))
                {
                    var legacyLocalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(legacyLocalAsset);
                    if (legacyLocalTex != null)
                        EnsureLiteNoiseTextureMipStreaming(legacyLocalAsset, legacyLocalTex);
                }
            }

            string pngPath = $"{sharedFolder}/LiteDissolveNoise.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(pngPath);
            if (existing != null)
            {
                EnsureLiteNoiseTextureMipStreaming(pngPath, existing);
                return AssetDatabase.LoadAssetAtPath<Texture2D>(pngPath) ?? existing;
            }

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float nx = x / (float)size;
                    float v = Mathf.PerlinNoise(nx * 6f, ny * 6f) * 0.55f
                            + Mathf.PerlinNoise(nx * 14f + 7.3f, ny * 14f + 2.1f) * 0.30f
                            + Mathf.PerlinNoise(nx * 29f + 1.9f, ny * 29f + 11.7f) * 0.15f;
                    v = Mathf.Clamp01(v);
                    cols[y * size + x] = new Color(v, v, v, 1f);
                }
            }
            tex.SetPixels(cols);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            byte[] pngBytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);

            string relDir = Path.GetDirectoryName(pngPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(relDir))
                VrcRadialMenuBuilder.EnsureAssetFolder(relDir);
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), pngPath);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(fullPath, pngBytes);
            AssetDatabase.ImportAsset(pngPath, ImportAssetOptions.ForceUpdate);
            EnsureLiteNoiseTextureMipStreaming(pngPath, null);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(pngPath);
        }

        private static Material GetOrCreateLiteInvisibleClipMaterial(string liteMatFolder)
        {
            if (cachedLiteInvisibleClipMat != null) return cachedLiteInvisibleClipMat;
            string sharedFolder = VrcRadialMenuBuilder.EnsureAssetFolder(SharedLiteAssetsFolder) != null
                ? SharedLiteAssetsFolder
                : liteMatFolder;
            string matPath = string.IsNullOrEmpty(sharedFolder)
                ? "Assets/VrcRadialMenuStudio/LiteInvisibleClip.mat"
                : $"{sharedFolder}/LiteInvisibleClip.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (existing != null)
            {
                cachedLiteInvisibleClipMat = existing;
                return existing;
            }

            Shader s = Shader.Find("Hidden/Fuwakie/InvisibleClip")
                    ?? Shader.Find("Unlit/Transparent")
                    ?? Shader.Find("Sprites/Default");
            if (s == null) return null;

            string dir = Path.GetDirectoryName(matPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir))
                VrcRadialMenuBuilder.EnsureAssetFolder(dir);

            var inv = new Material(s) { name = "LiteInvisibleClip" };
            if (inv.HasProperty("_Color")) inv.SetColor("_Color", new Color(0f, 0f, 0f, 0f));
            inv.renderQueue = 2450;
            AssetDatabase.CreateAsset(inv, matPath);
            cachedLiteInvisibleClipMat = AssetDatabase.LoadAssetAtPath<Material>(matPath) ?? inv;
            return cachedLiteInvisibleClipMat;
        }

        private static string ResolveFolderForLiteInvisibleMaterial(Renderer r)
        {
            if (r != null && r.sharedMaterials != null)
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    string p = AssetDatabase.GetAssetPath(m);
                    if (!string.IsNullOrEmpty(p) && m.name.EndsWith("_RadialLiteDissolve", StringComparison.Ordinal))
                        return Path.GetDirectoryName(p)?.Replace('\\', '/');
                }
            }
            return null;
        }

        private static void FlattenMaterialVariantIfNeeded(Material mat, string safeCloneFolder = null)
        {
            if (mat == null || !mat.isVariant) return;
            if (!string.IsNullOrEmpty(safeCloneFolder))
            {
                string path = AssetDatabase.GetAssetPath(mat);
                if (!string.IsNullOrEmpty(path) && !path.Replace('\\', '/').StartsWith(safeCloneFolder.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    return;
            }
            mat.parent = null;
        }

        internal static Material CreateStandaloneMaterialCopy(Material src, string newName)
        {
            if (src == null) return null;
            var m = src.shader != null ? new Material(src.shader) : new Material(src);
            m.name = newName;
            if (m.isVariant) m.parent = null;
            m.CopyPropertiesFromMaterial(src);
            m.shaderKeywords = src.shaderKeywords;
            if (src.shader == null || src.renderQueue != src.shader.renderQueue)
                m.renderQueue = src.renderQueue;
            m.enableInstancing = src.enableInstancing;
            m.doubleSidedGI = src.doubleSidedGI;
            m.globalIlluminationFlags = src.globalIlluminationFlags;
            return m;
        }

        private static string StripAllGeneratedMaterialDecorations(string rawMatName, string rendererName, int slotIndex)
        {
            string res = string.IsNullOrEmpty(rawMatName) ? "Mat" : rawMatName;
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (string suf in new[] { "_RadialLiteDissolve", "_CutoutAnim", "_RadialLiteSwap", "_PoiDissolve", "_PoiSnap", "_Dissolve", "_Snap" })
                {
                    if (res.EndsWith(suf, StringComparison.OrdinalIgnoreCase) && res.Length > suf.Length)
                    {
                        res = res.Substring(0, res.Length - suf.Length);
                        changed = true;
                    }
                }
                if (res.EndsWith("_RLD", StringComparison.OrdinalIgnoreCase) && res.Length > 4)
                {
                    res = res.Substring(0, res.Length - 4);
                    // Strip trailing _HEXHASH8 left by previous bounded name
                    if (res.Length > 9 && res[res.Length - 9] == '_')
                    {
                        bool isHex8 = true;
                        for (int k = res.Length - 8; k < res.Length; k++)
                        {
                            char ch = res[k];
                            bool hex = (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'F') || (ch >= 'a' && ch <= 'f');
                            if (!hex) { isHex8 = false; break; }
                        }
                        if (isHex8)
                            res = res.Substring(0, res.Length - 9);
                    }
                    changed = true;
                }
            }

            foreach (string mid in new[] { "_Rad_", "_PoiDissolve_", "_Dissolve_" })
            {
                int idx = res.IndexOf(mid, StringComparison.OrdinalIgnoreCase);
                if (idx > 0) res = res.Substring(0, idx);
            }

            string rSan = RadialRichTextUtility.SanitizeFileName(rendererName);
            string slotPrefix = $"{rSan}_{slotIndex}_";
            while (res.StartsWith(slotPrefix, StringComparison.OrdinalIgnoreCase) && res.Length > slotPrefix.Length)
                res = res.Substring(slotPrefix.Length);

            if (!string.IsNullOrEmpty(rSan))
            {
                res = System.Text.RegularExpressions.Regex.Replace(
                    res,
                    @"^(?:" + System.Text.RegularExpressions.Regex.Escape(rSan) + @"_\d+_)+",
                    string.Empty,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }

            return string.IsNullOrWhiteSpace(res) ? "Mat" : res;
        }

        private static string BuildBoundedLiteMaterialName(GameObject avatarRoot, Renderer r, int slotIndex, Material src)
        {
            string cleanBase = StripAllGeneratedMaterialDecorations(src != null ? src.name : "Mat", r != null ? r.name : "Mesh", slotIndex);
            string safeBase = RadialRichTextUtility.SanitizeFileName(cleanBase);
            if (safeBase.Length > 32)
                safeBase = safeBase.Substring(0, 32).TrimEnd('_');
            if (string.IsNullOrEmpty(safeBase)) safeBase = "Mat";

            string relPath = (avatarRoot != null && r != null && (r.transform == avatarRoot.transform || r.transform.IsChildOf(avatarRoot.transform)))
                ? AnimationUtility.CalculateTransformPath(r.transform, avatarRoot.transform)
                : (r != null ? r.name : "Mesh");
            string hash8 = RadialRichTextUtility.ComputeStableHash8($"{relPath}|{slotIndex}|{cleanBase}");
            return $"{safeBase}_{hash8}_RLD";
        }

        public static Material PrepareSingleLiteDissolveMaterial(
            GameObject avatarRoot,
            Renderer r,
            int slotIndex,
            Material src,
            string liteMatFolder,
            float sharedTopY,
            float sharedBottomY,
            RadialDissolvePresetSpec preset = null,
            List<Material> renamedAnimatedClones = null)
        {
            src = VrcRadialMenuBuilder.ResolveValidMaterial(src, null);
            if (avatarRoot == null || r == null || src == null || src.shader == null || string.IsNullOrEmpty(liteMatFolder))
                return src;

            string sn = src.shader.name.ToLowerInvariant();
            bool isLil = sn.Contains("liltoon") || sn.Contains("_lil/") || (src.HasProperty("_DissolveParams") && src.HasProperty("_DissolvePos"));
            bool isPoi = !isLil && (sn.Contains("poiyomi") || src.HasProperty("_DissolveAlpha") || src.HasProperty("_DissolveP2PWorldLocal"));
            if (!isLil && !isPoi) return src;

            VrcRadialMenuBuilder.EnsureAssetFolder(liteMatFolder);
            bool srcHasRenamedProps = isPoi && HasRenamedAnimatedProperties(src);

            string cloneName = BuildBoundedLiteMaterialName(avatarRoot, r, slotIndex, src);
            string clonePath = $"{liteMatFolder}/{cloneName}.mat";

            Material existing = AssetDatabase.LoadAssetAtPath<Material>(clonePath);
            Material mat = existing;
            if (mat == null)
            {
                mat = CreateStandaloneMaterialCopy(src, cloneName);
                mat.SetOverrideTag("AllLockedGUIDS", string.Empty);
                if (srcHasRenamedProps)
                {
                    string origSuffix = GetRenamedPropertySuffix(src);
                    if (!string.IsNullOrEmpty(origSuffix))
                        mat.SetOverrideTag("thry_rename_suffix", origSuffix);
                }
                AssetDatabase.CreateAsset(mat, clonePath);
            }
            else if (mat != src)
            {
                FlattenMaterialVariantIfNeeded(mat);
                if (src.shader != null) mat.shader = src.shader;
                mat.CopyPropertiesFromMaterial(src);
                mat.shaderKeywords = src.shaderKeywords;
                if (src.shader == null || src.renderQueue != src.shader.renderQueue)
                    mat.renderQueue = src.renderQueue;
                mat.enableInstancing = src.enableInstancing;
                mat.doubleSidedGI = src.doubleSidedGI;
                mat.globalIlluminationFlags = src.globalIlluminationFlags;
                mat.name = cloneName;
                mat.SetOverrideTag("AllLockedGUIDS", string.Empty);
                if (srcHasRenamedProps)
                {
                    string origSuffix = GetRenamedPropertySuffix(src);
                    if (!string.IsNullOrEmpty(origSuffix))
                        mat.SetOverrideTag("thry_rename_suffix", origSuffix);
                }
            }
            else
            {
                FlattenMaterialVariantIfNeeded(mat, liteMatFolder);
            }

            var effPreset = preset ?? CreateLitePreset();
            if (isLil)
            {
                ConfigureLilToonLiteMaterial(mat, r, avatarRoot, effPreset, forceCutout: false, liteMatFolder: liteMatFolder);
                string matShaderName = mat.shader != null ? mat.shader.name : string.Empty;
                bool isStockLilFur = matShaderName.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0
                                  && matShaderName.IndexOf("Fuwakie", StringComparison.OrdinalIgnoreCase) < 0;
                bool isFurCutout = matShaderName.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0
                                && matShaderName.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;
                bool needsRefractionGemTwin =
                    matShaderName.IndexOf("Refraction", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    matShaderName.IndexOf("Gem", StringComparison.OrdinalIgnoreCase) >= 0;
                string twinPath = $"{liteMatFolder}/{cloneName}_CutoutAnim.mat";

                if (!isStockLilFur && !isFurCutout && needsRefractionGemTwin)
                {
                    Material twin = AssetDatabase.LoadAssetAtPath<Material>(twinPath);
                    if (twin == null)
                    {
                        twin = CreateStandaloneMaterialCopy(mat, cloneName + "_CutoutAnim");
                        AssetDatabase.CreateAsset(twin, twinPath);
                    }
                    else
                    {
                        FlattenMaterialVariantIfNeeded(twin);
                        if (mat.shader != null) twin.shader = mat.shader;
                        twin.CopyPropertiesFromMaterial(mat);
                        twin.name = cloneName + "_CutoutAnim";
                    }
                    ConfigureLilToonLiteMaterial(twin, r, avatarRoot, effPreset, forceCutout: true, liteMatFolder: liteMatFolder);
                    EditorUtility.SetDirty(twin);
                }
                else if (AssetDatabase.LoadAssetAtPath<Material>(twinPath) != null)
                {
                    AssetDatabase.DeleteAsset(twinPath);
                }
            }
            else
            {
                ConfigurePoiyomiLiteMaterial(mat, r, avatarRoot, sharedTopY, sharedBottomY, effPreset, liteMatFolder);
                SyncRenamedUdimDiscardValuesToBase(mat, src);
                if (renamedAnimatedClones != null && (srcHasRenamedProps || HasRenamedAnimatedProperties(mat)) && !renamedAnimatedClones.Contains(mat))
                    renamedAnimatedClones.Add(mat);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static void ScheduleSafeDeferredLiteLockPublic(List<Material> mats)
        {
            if (mats != null && mats.Count > 0)
                ScheduleSafeDeferredLiteLock(mats);
        }

        public static void PrepareLiteDissolveMaterials(GameObject avatarRoot, List<GameObject> targetObjects, string liteMatFolder, float sharedTopY, float sharedBottomY, RadialDissolvePresetSpec preset = null)
        {
            if (avatarRoot == null || targetObjects == null || targetObjects.Count == 0) return;
            VrcRadialMenuBuilder.EnsureAssetFolder(liteMatFolder);
            GetOrCreateLiteInvisibleClipMaterial(liteMatFolder);
            var renamedAnimatedClones = new List<Material>();

            foreach (var go in targetObjects.Where(g => g != null).Distinct())
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    var mats = r.sharedMaterials;
                    bool changed = false;

                    for (int i = 0; i < mats.Length; i++)
                    {
                        var src = mats[i];
                        var prepared = PrepareSingleLiteDissolveMaterial(
                            avatarRoot, r, i, src, liteMatFolder, sharedTopY, sharedBottomY, preset, renamedAnimatedClones);
                        if (prepared != null && mats[i] != prepared)
                        {
                            mats[i] = prepared;
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        Undo.RecordObject(r, "Assign Lite Dissolve Material");
                        r.sharedMaterials = mats;
                        EditorUtility.SetDirty(r);
                    }
                }
            }

            if (renamedAnimatedClones.Count > 0)
                ScheduleSafeDeferredLiteLock(renamedAnimatedClones);
        }

        private static Material TryGetLiteCutoutAnimTwin(Material slotMat)
        {
            if (slotMat == null) return null;
            string p = AssetDatabase.GetAssetPath(slotMat);
            if (string.IsNullOrEmpty(p) || !p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return null;
            string twinPath = p.Substring(0, p.Length - 4) + "_CutoutAnim.mat";
            return AssetDatabase.LoadAssetAtPath<Material>(twinPath);
        }

        private static Shader LoadCustomLilToonFurDissolveShader(string shaderName, string containerFileName)
        {
            Shader found = Shader.Find(shaderName);
            if (found != null) return found;

            string[] directPaths =
            {
                $"Assets/Fuwakie/FuwakieLiltoon/Shaders/FurDissolve/{containerFileName}",
                $"Assets/FuwakieLiltoon/Shaders/FurDissolve/{containerFileName}"
            };
            foreach (string p in directPaths)
            {
                var s = AssetDatabase.LoadAssetAtPath<Shader>(p);
                if (s != null) return s;
            }

            string stem = Path.GetFileNameWithoutExtension(containerFileName);
            foreach (string guid in AssetDatabase.FindAssets(stem))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.EndsWith(containerFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var s = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (s != null) return s;
            }
            return null;
        }

        private static Shader TryFindCustomLilToonFurDissolveShader(string origShaderName, bool forceCutout)
        {
            string sn = origShaderName ?? string.Empty;
            bool isFurOnly = sn.IndexOf("FurOnly", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isTwoPass = sn.IndexOf("TwoPass", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isCutout = forceCutout || sn.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;

            string primaryName, primaryFile;
            if (isFurOnly)
            {
                if (isTwoPass)
                {
                    primaryName = "Hidden/Fuwakie/lilToonFurOnlyTwoPassDissolve";
                    primaryFile = "Fuwakie_lilToonFurOnlyTwoPassDissolve.lilcontainer";
                }
                else if (isCutout)
                {
                    primaryName = "Hidden/Fuwakie/lilToonFurOnlyCutoutDissolve";
                    primaryFile = "Fuwakie_lilToonFurOnlyCutoutDissolve.lilcontainer";
                }
                else
                {
                    primaryName = "Hidden/Fuwakie/lilToonFurOnlyDissolve";
                    primaryFile = "Fuwakie_lilToonFurOnlyDissolve.lilcontainer";
                }
            }
            else if (isTwoPass)
            {
                primaryName = "Hidden/Fuwakie/lilToonFurTwoPassDissolve";
                primaryFile = "Fuwakie_lilToonFurTwoPassDissolve.lilcontainer";
            }
            else if (isCutout)
            {
                primaryName = "Hidden/Fuwakie/lilToonFurCutoutDissolve";
                primaryFile = "Fuwakie_lilToonFurCutoutDissolve.lilcontainer";
            }
            else
            {
                primaryName = "Hidden/Fuwakie/lilToonFurDissolve";
                primaryFile = "Fuwakie_lilToonFurDissolve.lilcontainer";
            }

            return LoadCustomLilToonFurDissolveShader(primaryName, primaryFile)
                ?? LoadCustomLilToonFurDissolveShader("Hidden/Fuwakie/lilToonFurCutoutDissolve", "Fuwakie_lilToonFurCutoutDissolve.lilcontainer")
                ?? LoadCustomLilToonFurDissolveShader("Hidden/Fuwakie/lilToonFurTwoPassDissolve", "Fuwakie_lilToonFurTwoPassDissolve.lilcontainer")
                ?? LoadCustomLilToonFurDissolveShader("Hidden/Fuwakie/lilToonFurDissolve", "Fuwakie_lilToonFurDissolve.lilcontainer");
        }

        private static void ConfigureLilToonLiteMaterial(Material mat, Renderer r, GameObject avatarRoot, RadialDissolvePresetSpec preset, bool forceCutout = false, string liteMatFolder = null)
        {
            string sn = mat.shader != null ? mat.shader.name : string.Empty;
            bool isFur = sn.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isLite = sn.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isAlreadyTransparent = sn.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isAlreadyCutout = sn.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isRefractionOrGem = sn.IndexOf("Refraction", StringComparison.OrdinalIgnoreCase) >= 0
                                  || sn.IndexOf("Gem", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isMulti = sn.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) >= 0;
            bool outline = sn.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           (mat.HasProperty("_UseOutline") && mat.GetFloat("_UseOutline") > 0.5f) ||
                           (mat.HasProperty("_OutlineWidth") && mat.GetFloat("_OutlineWidth") > 0.001f);

            if (isFur)
            {
                Shader furDissolve = TryFindCustomLilToonFurDissolveShader(sn, forceCutout);
                if (furDissolve != null)
                {
                    int savedQueue = mat.renderQueue;
                    string savedRenderType = mat.GetTag("RenderType", false);
                    FlattenMaterialVariantIfNeeded(mat);
                    mat.shader = furDissolve;
                    if (forceCutout)
                    {
                        if (mat.HasProperty("_TransparentMode")) mat.SetFloat("_TransparentMode", 1f);
                        mat.SetOverrideTag("RenderType", "TransparentCutout");
                        if (mat.renderQueue < 2450) mat.renderQueue = 2450;
                    }
                    else
                    {
                        if (savedQueue > 0) mat.renderQueue = savedQueue;
                        if (!string.IsNullOrEmpty(savedRenderType)) mat.SetOverrideTag("RenderType", savedRenderType);
                    }
                }
                else
                {
                    // Стоковый lilToonFur без кастомного шейдера не поддерживает Dissolve в pass меха —
                    // оставляем родной мех нетронутым, он чисто скроется по границам меша в NeedsLiteBoundsTimedFallback.
                    return;
                }
            }

            if (!isFur && isLite)
            {
                // lilToonLite вырезает весь код Dissolve на уровне компиляции (LIL_LITE) — обновляем до стандартного lilToon Cutout/Transparent.
                Shader upgraded = (!forceCutout && isAlreadyTransparent)
                    ? (outline
                        ? (Shader.Find("Hidden/lilToonTransparentOutline") ?? Shader.Find("_lil/lilToonTransparentOutline") ?? Shader.Find("Hidden/lilToonTransparent"))
                        : (Shader.Find("Hidden/lilToonTransparent") ?? Shader.Find("_lil/lilToonTransparent") ?? Shader.Find("Hidden/lilToonCutout")))
                    : (outline
                        ? (Shader.Find("Hidden/lilToonCutoutOutline") ?? Shader.Find("_lil/lilToonCutoutOutline") ?? Shader.Find("Hidden/lilToonCutout"))
                        : (Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("_lil/lilToonCutout") ?? Shader.Find("Hidden/lilToonCutoutOutline")));
                if (upgraded != null)
                {
                    FlattenMaterialVariantIfNeeded(mat);
                    mat.shader = upgraded;
                    sn = upgraded.name;
                    isLite = false;
                }
            }

            if (!isFur && !isLite && (forceCutout || (!isAlreadyTransparent && !isAlreadyCutout && !isRefractionOrGem)))
            {
                Shader cutout = outline
                    ? (Shader.Find("Hidden/lilToonCutoutOutline") ?? Shader.Find("_lil/lilToonCutoutOutline") ?? Shader.Find("Hidden/lilToonCutout"))
                    : (Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("_lil/lilToonCutout") ?? Shader.Find("Hidden/lilToonCutoutOutline"));
                if (cutout != null && (!isMulti || !cutout.name.Contains("Multi")))
                {
                    FlattenMaterialVariantIfNeeded(mat);
                    mat.shader = cutout;
                }
                else if (isMulti)
                    mat.EnableKeyword("GEOM_TYPE_BRANCH_DETAIL");

                if (mat.HasProperty("_AlphaToMask")) mat.SetFloat("_AlphaToMask", 1f);
                if (mat.HasProperty("_OutlineAlphaToMask")) mat.SetFloat("_OutlineAlphaToMask", 1f);
                if (mat.HasProperty("_TransparentMode")) mat.SetFloat("_TransparentMode", 1f);
                if (mat.HasProperty("_Cutoff"))
                {
                    float curCutoff = mat.GetFloat("_Cutoff");
                    if (curCutoff <= 0.01f || curCutoff >= 0.99f) mat.SetFloat("_Cutoff", 0.5f);
                }
                if (mat.HasProperty("_SubpassCutoff"))
                {
                    float curSub = mat.GetFloat("_SubpassCutoff");
                    if (curSub <= 0.01f || curSub >= 0.99f) mat.SetFloat("_SubpassCutoff", 0.5f);
                }
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", 1f);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", 0f);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", 1f);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", 10f);
                if (mat.HasProperty("_BlendOp")) mat.SetFloat("_BlendOp", 0f);
                if (mat.HasProperty("_BlendOpAlpha")) mat.SetFloat("_BlendOpAlpha", 0f);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                if (mat.renderQueue < 2450) mat.renderQueue = 2450;
            }
            else if (!isFur && isAlreadyTransparent && !forceCutout)
            {
                if (!isRefractionOrGem)
                {
                    if (mat.HasProperty("_Cutoff") && mat.GetFloat("_Cutoff") < 0.001f)
                        mat.SetFloat("_Cutoff", 0.001f);
                    if (mat.HasProperty("_PreCutoff") && mat.GetFloat("_PreCutoff") < 0.001f)
                        mat.SetFloat("_PreCutoff", 0.001f);
                }
            }

            float bw = preset != null ? Mathf.Clamp(preset.borderWidth, 0.01f, 0.25f) : 0.055f;
            float ns = preset != null ? Mathf.Clamp(preset.noiseStrength, 0f, 0.25f) : 0.035f;
            Color c = preset != null ? preset.edgeColor1 : Color.white;
            float emMul = preset != null ? Mathf.Clamp(preset.edgeEmission * 0.55f, 1.0f, 3.2f) : 1.6f;

            if (mat.HasProperty("_IDMaskControlsDissolve")) mat.SetFloat("_IDMaskControlsDissolve", 0f);
            if (mat.HasProperty("_DissolveMaskEnabled")) mat.SetFloat("_DissolveMaskEnabled", 0f);
            if (mat.HasProperty("_DissolveMask")) mat.SetTexture("_DissolveMask", null);
            if (mat.HasProperty("_DissolveNoiseMask") && mat.GetTexture("_DissolveNoiseMask") == null && !string.IsNullOrEmpty(liteMatFolder))
            {
                var noiseTex = GetOrCreateLiteNoiseTextureAsset(liteMatFolder);
                if (noiseTex != null)
                {
                    mat.SetTexture("_DissolveNoiseMask", noiseTex);
                    mat.SetTextureScale("_DissolveNoiseMask", new Vector2(3.5f, 3.5f));
                }
            }
            if (mat.HasProperty("_DissolveParams"))
                mat.SetVector("_DissolveParams", new Vector4(3f, 1f, -1000f, bw));
            if (mat.HasProperty("_DissolvePos"))
            {
                Transform spaceTf = ResolveShaderSpaceTransform(r, avatarRoot) ?? r.transform;
                Vector3 localDown = spaceTf != null ? spaceTf.InverseTransformDirection(Vector3.down) : Vector3.down;
                if (localDown.sqrMagnitude < 1e-6f) localDown = Vector3.down;
                else localDown.Normalize();
                mat.SetVector("_DissolvePos", new Vector4(localDown.x, localDown.y, localDown.z, 0f));
            }
            if (mat.HasProperty("_DissolveColor"))
                mat.SetColor("_DissolveColor", new Color(c.r * emMul, c.g * emMul, c.b * emMul, 1f));
            if (mat.HasProperty("_DissolveNoiseStrength"))
                mat.SetFloat("_DissolveNoiseStrength", ns);
        }

        private static float ResolvePoiyomiP2PTypeIndex(Shader shader, Material mat)
        {
            if (shader != null)
            {
                int propCount = ShaderUtil.GetPropertyCount(shader);
                for (int i = 0; i < propCount; i++)
                {
                    string pname = ShaderUtil.GetPropertyName(shader, i) ?? string.Empty;
                    string desc = ShaderUtil.GetPropertyDescription(shader, i) ?? string.Empty;
                    int eq = desc.IndexOf("_DissolveType==", StringComparison.Ordinal);
                    if (eq < 0) continue;

                    string lowName = pname.ToLowerInvariant();
                    string lowDesc = desc.ToLowerInvariant();
                    bool isP2P = pname == "_DissolveP2PStartPoint" || pname == "_DissolveStartPoint" ||
                                 pname == "_DissolvePointToPointStartPoint" || pname == "_DissolveP2PStart" ||
                                 lowName.Contains("pointtopoint") ||
                                 lowDesc.Contains("point to point") ||
                                 lowDesc.Contains("pointtopoint");
                    if (!isP2P) continue;

                    int start = eq + "_DissolveType==".Length;
                    int end = start;
                    while (end < desc.Length && char.IsDigit(desc[end])) end++;
                    if (end > start && int.TryParse(desc.Substring(start, end - start), out int parsed))
                        return parsed;
                }
            }

            return 2f;
        }

        private static void ConfigurePoiyomiLiteMaterial(Material mat, Renderer r, GameObject avatarRoot, float sharedTopY, float sharedBottomY, RadialDissolvePresetSpec preset, string liteMatFolder = null)
        {
            TryUnlockPoiyomiShader(mat);

            // КРИТИЧНО для Poiyomi: без _AlphaForceOpaque = 0 и _ALPHATEST_ON (для непрозрачных) пиксели не вырезаются,
            // но для изначально Transparent/Fade (_Mode >= 2) сохраняем прозрачность и _AlphaMod (сердечко/сетка Faye)!
            bool wasOriginallyOpaque = mat.HasProperty("_Mode") && Mathf.RoundToInt(mat.GetFloat("_Mode")) == 0;
            bool wasOpaque = !mat.HasProperty("_Mode") || mat.GetFloat("_Mode") < 1.5f;
            if (wasOpaque)
            {
                if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 1f);
                if (mat.HasProperty("_AlphaForceOpaque")) mat.SetFloat("_AlphaForceOpaque", 0f);
                if (mat.HasProperty("_AlphaDitherBias")) mat.SetFloat("_AlphaDitherBias", 0f);
                if (mat.HasProperty("_AlphaPremultiply")) mat.SetFloat("_AlphaPremultiply", 0f);
                if (mat.HasProperty("_AlphaToCoverage")) mat.SetFloat("_AlphaToCoverage", 0f);
                if (mat.HasProperty("_Cutoff"))
                {
                    if (wasOriginallyOpaque)
                        mat.SetFloat("_Cutoff", 0.01f);
                    else if (mat.GetFloat("_Cutoff") <= 0.01f)
                        mat.SetFloat("_Cutoff", 0.5f);
                }
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", 1f);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", 0f);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", 1f);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", 1f);
                if (mat.HasProperty("_BlendOp")) mat.SetFloat("_BlendOp", 0f);
                if (mat.HasProperty("_BlendOpAlpha")) mat.SetFloat("_BlendOpAlpha", 4f);
                if (mat.HasProperty("_AddSrcBlend")) mat.SetFloat("_AddSrcBlend", 1f);
                if (mat.HasProperty("_AddDstBlend")) mat.SetFloat("_AddDstBlend", 1f);
                if (mat.HasProperty("_AddSrcBlendAlpha")) mat.SetFloat("_AddSrcBlendAlpha", 0f);
                if (mat.HasProperty("_AddDstBlendAlpha")) mat.SetFloat("_AddDstBlendAlpha", 1f);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
                if (mat.HasProperty("_ZTest")) mat.SetFloat("_ZTest", 4f);
                if (mat.HasProperty("_OutlineSrcBlend")) mat.SetFloat("_OutlineSrcBlend", 1f);
                if (mat.HasProperty("_OutlineDstBlend")) mat.SetFloat("_OutlineDstBlend", 0f);
                if (mat.HasProperty("_OutlineSrcBlendAlpha")) mat.SetFloat("_OutlineSrcBlendAlpha", 1f);
                if (mat.HasProperty("_OutlineDstBlendAlpha")) mat.SetFloat("_OutlineDstBlendAlpha", 1f);
                if (mat.HasProperty("_OutlineBlendOp")) mat.SetFloat("_OutlineBlendOp", 0f);
                if (mat.HasProperty("_OutlineBlendOpAlpha")) mat.SetFloat("_OutlineBlendOpAlpha", 4f);
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                if (mat.renderQueue < 2450) mat.renderQueue = 2450;
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            }
            else
            {
                if (mat.HasProperty("_AlphaForceOpaque")) mat.SetFloat("_AlphaForceOpaque", 0f);
            }

            if (mat.HasProperty("_EnableDissolve")) mat.SetFloat("_EnableDissolve", 1f);
            if (mat.HasProperty("_DissolveEnabled")) mat.SetFloat("_DissolveEnabled", 1f);
            if (mat.HasProperty("m_start_dissolve")) mat.SetFloat("m_start_dissolve", 1f);
            if (mat.HasProperty("_ContinuousDissolveEnabled")) mat.SetFloat("_ContinuousDissolveEnabled", 0f);
            if (mat.HasProperty("_ContinuousDissolveSpeed")) mat.SetFloat("_ContinuousDissolveSpeed", 0f);
            if (mat.HasProperty("_ContinuousDissolve")) mat.SetFloat("_ContinuousDissolve", 0f);

            // Сбрасываем старые Poiyomi-флаги (защита от взрыва рогов/волос и чужих масок/волн!)
            if (mat.HasProperty("_DissolveVertexHeightEnabled")) mat.SetFloat("_DissolveVertexHeightEnabled", 0f);
            if (mat.HasProperty("_DissolveVertexHeight")) mat.SetFloat("_DissolveVertexHeight", 0f);
            if (mat.HasProperty("_DissolveVertexHeightOffset")) mat.SetFloat("_DissolveVertexHeightOffset", 0f);
            if (mat.HasProperty("_DissolveWaveMode")) mat.SetFloat("_DissolveWaveMode", 0f);
            if (mat.HasProperty("_UVTileDissolveEnabled")) mat.SetFloat("_UVTileDissolveEnabled", 0f);
            if (mat.HasProperty("_DissolveEdgeFlip")) mat.SetFloat("_DissolveEdgeFlip", 0f);
            if (mat.HasProperty("_DissolveDetailEdgeMask")) mat.SetFloat("_DissolveDetailEdgeMask", 0f);
            if (mat.HasProperty("_DissolveEdgeBorder1")) mat.SetFloat("_DissolveEdgeBorder1", 0.5f);
            if (mat.HasProperty("_DissolveEdgeBorder2")) mat.SetFloat("_DissolveEdgeBorder2", 1f);
            if (mat.HasProperty("_DissolveEdgeBlur1")) mat.SetFloat("_DissolveEdgeBlur1", 0.1f);
            if (mat.HasProperty("_DissolveEdgeBlur2")) mat.SetFloat("_DissolveEdgeBlur2", 0.1f);

            float p2pIdx = ResolvePoiyomiP2PTypeIndex(mat.shader, mat);
            if (mat.HasProperty("_DissolveType")) mat.SetFloat("_DissolveType", p2pIdx);

            // Прозрачное растворение (Dissolve To Alpha) для всех версий Poiyomi 8/9/10/11
            if (mat.HasProperty("_DissolveAlphaOnly")) mat.SetFloat("_DissolveAlphaOnly", 1f);
            if (mat.HasProperty("_DissolveAlphaOnlyRamp")) mat.SetVector("_DissolveAlphaOnlyRamp", new Vector4(1f, 0f, 0f, 1f));
            if (mat.HasProperty("_DissolveToAlpha")) mat.SetFloat("_DissolveToAlpha", 1f);
            if (mat.HasProperty("_DissolveTexture")) mat.SetTexture("_DissolveTexture", null);
            if (mat.HasProperty("_DissolveGradient")) mat.SetTexture("_DissolveGradient", null);
            if (mat.HasProperty("_DissolveMask")) mat.SetTexture("_DissolveMask", null);
            if (mat.shader != null)
            {
                int egIdx = mat.shader.FindPropertyIndex("_DissolveEdgeGradient");
                if (egIdx >= 0 && mat.shader.GetPropertyType(egIdx) == UnityEngine.Rendering.ShaderPropertyType.Texture)
                    mat.SetTexture("_DissolveEdgeGradient", null);
            }
            if (mat.HasProperty("_DissolveMaskInvert")) mat.SetFloat("_DissolveMaskInvert", 0f);
            if (mat.HasProperty("_DissolveInvertNoise")) mat.SetFloat("_DissolveInvertNoise", 0f);
            if (mat.HasProperty("_DissolveInvertDetailNoise")) mat.SetFloat("_DissolveInvertDetailNoise", 0f);
            if (mat.HasProperty("_DissolveInvertDotNoise")) mat.SetFloat("_DissolveInvertDotNoise", 0f);
            if (mat.HasProperty("_DissolveUseVertexColors")) mat.SetFloat("_DissolveUseVertexColors", 0f);
            if (mat.HasProperty("_DissolveMaskGlobalMask")) mat.SetFloat("_DissolveMaskGlobalMask", 0f);
            if (mat.shader != null)
            {
                int pc = ShaderUtil.GetPropertyCount(mat.shader);
                for (int i = 0; i < pc; i++)
                {
                    if (ShaderUtil.GetPropertyType(mat.shader, i) != ShaderUtil.ShaderPropertyType.Color) continue;
                    string pn = ShaderUtil.GetPropertyName(mat.shader, i);
                    string low = pn.ToLowerInvariant();
                    if (low.Contains("dissolve") && !low.Contains("edge") && (low.Contains("to") || low.Contains("texture")))
                        mat.SetColor(pn, new Color(0f, 0f, 0f, 0f));
                }
            }
            if (mat.HasProperty("_DissolveTextureColor")) mat.SetColor("_DissolveTextureColor", new Color(0f, 0f, 0f, 0f));
            if (mat.HasProperty("_DissolveToColor")) mat.SetColor("_DissolveToColor", new Color(0f, 0f, 0f, 0f));

            // Point-to-Point Local Space (0 при наличии _DissolveType) + расчёт масштаба пространства кости
            bool hasTypeDropdown = mat.HasProperty("_DissolveType");
            string p2pWorldLocalProp = ResolvePoiyomiScalarProp(mat, new[] { "_DissolveP2PWorldLocal", "_DissolvePointToPointSpace", "_DissolveP2PSpace", "_DissolveP2PMode" });
            if (!string.IsNullOrEmpty(p2pWorldLocalProp))
                mat.SetFloat(p2pWorldLocalProp, hasTypeDropdown ? 0f : 1f);

            string startProp = ResolvePoiyomiStartPointProp(mat);
            string endProp = ResolvePoiyomiEndPointProp(mat);

            ProjectWorldYToRendererSpace(r, avatarRoot, sharedTopY, sharedBottomY, out Vector3 localTop, out Vector3 localBottom);
            if (!string.IsNullOrEmpty(startProp))
                mat.SetVector(startProp, new Vector4(localTop.x, localTop.y, localTop.z, 0f));
            if (!string.IsNullOrEmpty(endProp))
                mat.SetVector(endProp, new Vector4(localBottom.x, localBottom.y, localBottom.z, 0f));

            float actualWorldSpan = Mathf.Max(0.015f, Mathf.Abs(sharedTopY - sharedBottomY));
            float worldSweepLen = Mathf.Max(0.25f, actualWorldSpan);
            float localDist = Vector3.Distance(localTop, localBottom);
            float localPerWorld = Mathf.Clamp(localDist / actualWorldSpan, 0.0001f, 10000f);

            Color c1 = preset != null ? preset.edgeColor1 : Color.white;
            Color c2 = preset != null ? preset.edgeColor2 : c1;
            Color c3 = preset != null ? preset.edgeColor3 : c2;
            float bw = preset != null ? Mathf.Clamp(preset.borderWidth, 0.005f, 0.25f) : 0.045f;
            float em = preset != null ? Mathf.Clamp(preset.edgeEmission, 0.5f, 8.0f) : 1.8f;
            float sf = preset != null ? Mathf.Clamp(preset.softness, 0.005f, 0.25f) : 0.03f;
            float ns = preset != null ? Mathf.Clamp01(preset.noiseStrength) : 0.035f;
            bool useGrad = preset != null && preset.useEdgeGradient;

            bool hasP2PEdgeLength = mat.HasProperty("_DissolveP2PEdgeLength");
            bool isPoi10Norm = !hasP2PEdgeLength && (
                mat.HasProperty("_DissolveAlphaOnly")
                || mat.HasProperty("_DissolveVertexHeightEnabled")
                || ResolvePoiyomiScalarProp(mat, new[] { "_DissolveEdgeGradient" }) != null);

            float effBw;
            float effSf;
            float effNs;
            float effEm = Mathf.Clamp(Mathf.Max(em * 1.9f, 3.5f), 2.5f, 8.0f);

            if (isPoi10Norm)
            {
                // В Poiyomi 10+ P2P градиент нормирован [0..1] на длину actualWorldSpan, а для мелких предметов кромка/шум пропорциональны высоте.
                float targetEdgeMeters = actualWorldSpan >= 0.45f
                    ? Mathf.Clamp(bw * 1.95f, 0.085f, 0.18f)
                    : Mathf.Clamp(Mathf.Min(bw * 1.95f, actualWorldSpan * 0.28f), 0.006f, 0.18f);
                effBw = Mathf.Clamp(targetEdgeMeters / actualWorldSpan, 0.045f, 0.28f);
                float targetSoftMeters = actualWorldSpan >= 0.45f
                    ? Mathf.Clamp(sf * 0.25f, 0.004f, 0.012f)
                    : Mathf.Clamp(Mathf.Min(sf * 0.25f, actualWorldSpan * 0.04f), 0.001f, 0.012f);
                effSf = Mathf.Clamp(targetSoftMeters / actualWorldSpan, 0.003f, 0.025f);
                float baseNoise = ns > 0.0001f ? ns * 1.8f : 0.045f;
                float targetNoiseMeters = actualWorldSpan >= 0.45f
                    ? Mathf.Clamp(baseNoise, 0.035f, 0.14f)
                    : Mathf.Clamp(Mathf.Min(baseNoise, actualWorldSpan * 0.14f), 0.003f, 0.14f);
                effNs = Mathf.Clamp(targetNoiseMeters / actualWorldSpan, 0.020f, 0.16f);
            }
            else
            {
                float cappedEdgeM = actualWorldSpan >= 0.45f
                    ? Mathf.Clamp(bw * 2.0f, 0.085f, 0.22f)
                    : Mathf.Clamp(Mathf.Min(bw * 2.0f, actualWorldSpan * 0.28f), 0.006f, 0.22f);
                if (hasP2PEdgeLength)
                    mat.SetFloat("_DissolveP2PEdgeLength", cappedEdgeM * localPerWorld);
                effBw = Mathf.Clamp(actualWorldSpan >= 0.45f ? Mathf.Clamp(bw * 1.85f, 0.065f, 0.20f) : Mathf.Clamp(cappedEdgeM / worldSweepLen, 0.015f, 0.20f), 0.015f, 0.20f);
                effSf = Mathf.Clamp(sf * 0.5f, 0.004f, 0.08f);
                float rawNs = ns > 0.0001f ? ns : 0.035f;
                float cappedNs = actualWorldSpan >= 0.45f ? rawNs : Mathf.Min(rawNs, actualWorldSpan * 0.14f);
                effNs = Mathf.Clamp(cappedNs * (hasP2PEdgeLength ? localPerWorld : 1f), 0.002f, 100f);
            }

            if (mat.HasProperty("_DissolveP2PClamp"))
                mat.SetFloat("_DissolveP2PClamp", 1f);

            if (mat.HasProperty("_DissolveEdgeEnabled")) mat.SetFloat("_DissolveEdgeEnabled", 1f);
            if (mat.HasProperty("_DissolveEdgeColor")) mat.SetColor("_DissolveEdgeColor", c1);
            if (mat.HasProperty("_DissolveEdgeColor1")) mat.SetColor("_DissolveEdgeColor1", c1);
            if (mat.HasProperty("_DissolveEdgeColor2")) mat.SetColor("_DissolveEdgeColor2", c2);
            if (mat.HasProperty("_DissolveEdgeColor3")) mat.SetColor("_DissolveEdgeColor3", c3);
            string edgeGradientToggleProp = ResolvePoiyomiScalarProp(mat, new[] { "_DissolveEdgeGradient", "_DissolveEdgeGradientEnabled", "_DissolveUseEdgeGradient" });
            if (!string.IsNullOrEmpty(edgeGradientToggleProp))
                mat.SetFloat(edgeGradientToggleProp, useGrad ? 1f : 0f);
            if (mat.HasProperty("_DissolveEdgeHueShiftEnabled")) mat.SetFloat("_DissolveEdgeHueShiftEnabled", (preset != null && preset.edgeHueShift) ? 1f : 0f);
            if (mat.HasProperty("_DissolveEdgeWidth")) mat.SetFloat("_DissolveEdgeWidth", effBw);
            if (mat.HasProperty("_DissolveEdgeEmission")) mat.SetFloat("_DissolveEdgeEmission", effEm);
            if (mat.HasProperty("_DissolveEdgeHardness")) mat.SetFloat("_DissolveEdgeHardness", 0.7f);
            if (mat.HasProperty("_DissolveSoftness")) mat.SetFloat("_DissolveSoftness", effSf);
            if (mat.HasProperty("_DissolveAlpha")) mat.SetFloat("_DissolveAlpha", 0f);

            string noiseEnProp = ResolvePoiyomiScalarProp(mat, new[] { "_DissolveDetailNoiseEnabled", "_DissolveNoiseEnabled" });
            if (!string.IsNullOrEmpty(noiseEnProp)) mat.SetFloat(noiseEnProp, effNs > 0.0001f ? 1f : 0f);
            string noiseStrProp = ResolvePoiyomiScalarProp(mat, new[] { "_DissolveDetailStrength", "_DissolveNoiseStrength" });
            if (!string.IsNullOrEmpty(noiseStrProp)) mat.SetFloat(noiseStrProp, effNs);

            if (mat.HasProperty("_DissolveDetailNoiseMode"))
            {
                // Poiyomi 10+: 3D Dot Noise не зависит от UV-швов и не требует внешней текстуры
                mat.SetFloat("_DissolveDetailNoiseMode", 1f);
                if (mat.HasProperty("_DissolveDotNoiseScale")) mat.SetVector("_DissolveDotNoiseScale", new Vector4(12f, 12f, 12f, 0f));
                if (mat.HasProperty("_DissolveDotNoiseSpeed")) mat.SetVector("_DissolveDotNoiseSpeed", Vector4.zero);
                if (mat.HasProperty("_DissolveNoiseTexture")) mat.SetTexture("_DissolveNoiseTexture", null);
            }
            else
            {
                // Poiyomi 8/9: гарантируем процедурную noise-текстуру вместо пустого/чёрного поля
                if (mat.HasProperty("_DissolveDetailNoise") && mat.GetTexture("_DissolveDetailNoise") == null)
                {
                    var noiseTex = GetOrCreateLiteNoiseTextureAsset(liteMatFolder);
                    if (noiseTex != null)
                    {
                        mat.SetTexture("_DissolveDetailNoise", noiseTex);
                        mat.SetTextureScale("_DissolveDetailNoise", new Vector2(3.5f, 3.5f));
                    }
                }
                if (mat.HasProperty("_DissolveNoiseTexture") && mat.GetTexture("_DissolveNoiseTexture") == null && !mat.HasProperty("_DissolveDetailNoise"))
                {
                    var noiseTex = GetOrCreateLiteNoiseTextureAsset(liteMatFolder);
                    if (noiseTex != null)
                    {
                        mat.SetTexture("_DissolveNoiseTexture", noiseTex);
                        mat.SetTextureScale("_DissolveNoiseTexture", new Vector2(3.5f, 3.5f));
                    }
                }
            }

            // КРИТИЧНО для Poiyomi 10.0+: _EnableDissolve помечен [ThryToggle(DISTORT)], вся функция applyDissolve в #ifdef DISTORT!
            mat.EnableKeyword("DISTORT");
            mat.EnableKeyword("POI_DISSOLVE");
            mat.EnableKeyword("_DISSOLVE_ON");
            MarkPoiyomiLiteDissolvePropertiesAnimated(mat, startProp, endProp);
        }

        internal static void MarkPoiyomiLiteDissolvePropertiesAnimated(Material mat, string startProp = null, string endProp = null)
        {
            if (mat == null) return;
            string sp = !string.IsNullOrEmpty(startProp) ? startProp : ResolvePoiyomiStartPointProp(mat);
            string ep = !string.IsNullOrEmpty(endProp) ? endProp : ResolvePoiyomiEndPointProp(mat);
            string edgeGradScalar = ResolvePoiyomiScalarProp(mat, new[] { "_DissolveEdgeGradient" });
            string[] props =
            {
                "_DissolveType",
                "_DissolveP2PWorldLocal",
                "_DissolvePointToPointSpace",
                "_DissolveP2PSpace",
                "_DissolveP2PMode",
                "_DissolveAlpha",
                "_DissolveSoftness",
                sp,
                ep,
                "_DissolveP2PEdgeLength",
                "_DissolveEdgeWidth",
                "_DissolveEdgeColor",
                "_DissolveEdgeColor1",
                "_DissolveEdgeColor2",
                "_DissolveEdgeColor3",
                edgeGradScalar,
                "_DissolveEdgeGradientEnabled",
                "_DissolveUseEdgeGradient",
                "_DissolveEdgeEmission",
                "_DissolveDetailStrength",
                "_DissolveNoiseStrength"
            };
            foreach (string prop in props)
            {
                if (!string.IsNullOrEmpty(prop) && mat.HasProperty(prop))
                    mat.SetOverrideTag(prop + "Animated", "1");
            }
        }

        private static void ProjectWorldYToRendererSpace(Renderer r, GameObject avatarRoot, float worldTopY, float worldBottomY, out Vector3 localTop, out Vector3 localBottom)
        {
            localTop = new Vector3(0f, 0.5f, 0f);
            localBottom = new Vector3(0f, -0.5f, 0f);
            if (r == null) return;

            Transform spaceTf = ResolveShaderSpaceTransform(r, avatarRoot) ?? r.transform;
            Vector3 refWorld = (r.gameObject.activeInHierarchy && r.bounds.size.sqrMagnitude > 1e-6f)
                ? r.bounds.center
                : spaceTf.position;
            Vector3 wTop = new Vector3(refWorld.x, worldTopY, refWorld.z);
            Vector3 wBot = new Vector3(refWorld.x, worldBottomY, refWorld.z);
            localTop = spaceTf.InverseTransformPoint(wTop);
            localBottom = spaceTf.InverseTransformPoint(wBot);
            if ((localBottom - localTop).sqrMagnitude < 1e-6f)
            {
                localTop = new Vector3(0f, 0.5f, 0f);
                localBottom = new Vector3(0f, -0.5f, 0f);
            }
        }

        private static void ProjectWorldYToLilToonRange(Renderer r, GameObject avatarRoot, float worldTopY, float worldBottomY, out float startZ, out float endZ)
        {
            ProjectWorldYToLilToonRange(r, avatarRoot, worldTopY, worldBottomY, out startZ, out endZ, out _);
        }

        private static void ProjectWorldYToLilToonRange(Renderer r, GameObject avatarRoot, float worldTopY, float worldBottomY, out float startZ, out float endZ, out Vector3 localDown)
        {
            startZ = -0.8f; endZ = 0.8f;
            localDown = Vector3.down;
            if (r == null) return;
            Transform spaceTf = ResolveShaderSpaceTransform(r, avatarRoot) ?? r.transform;
            Vector3 refW = (r.gameObject.activeInHierarchy && r.bounds.size.sqrMagnitude > 1e-6f)
                ? r.bounds.center
                : spaceTf.position;
            Vector3 localTop = spaceTf.InverseTransformPoint(new Vector3(refW.x, worldTopY, refW.z));
            Vector3 localBot = spaceTf.InverseTransformPoint(new Vector3(refW.x, worldBottomY, refW.z));
            Vector3 spanVec = localBot - localTop;
            if (spanVec.sqrMagnitude >= 1e-8f)
            {
                localDown = spanVec.normalized;
            }
            else
            {
                localDown = spaceTf.InverseTransformDirection(Vector3.down);
                if (localDown.sqrMagnitude < 1e-6f) localDown = Vector3.down;
                else localDown.Normalize();
            }
            float dTop = Vector3.Dot(localTop, localDown);
            float dBot = Vector3.Dot(localBot, localDown);
            startZ = Mathf.Min(dTop, dBot);
            endZ = Mathf.Max(dTop, dBot);
        }

        private static bool NeedsLiteBoundsTimedFallback(
            Material m,
            Renderer r,
            GameObject avatarRoot,
            float sharedTopY = float.NaN,
            float sharedBottomY = float.NaN)
        {
            if (m == null || m.shader == null) return true;
            bool isLil = m.HasProperty("_DissolveParams") && m.HasProperty("_DissolvePos");
            bool isPoi = !isLil && m.HasProperty("_DissolveAlpha");
            if (!isLil && !isPoi) return true;

            if (isLil)
            {
                string sn = m.shader.name ?? string.Empty;
                if (sn.IndexOf("Fur", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    sn.IndexOf("Fuwakie", StringComparison.OrdinalIgnoreCase) < 0)
                    return true;
                if (sn.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sn.IndexOf("FakeShadow", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            Transform spaceTf = ResolveShaderSpaceTransform(r, avatarRoot) ?? (r != null ? r.transform : null);
            if (spaceTf != null)
            {
                Vector3 ls = spaceTf.lossyScale;
                float absX = Mathf.Abs(ls.x);
                float absY = Mathf.Abs(ls.y);
                float absZ = Mathf.Abs(ls.z);
                if (absX < 1e-4f || absY < 1e-4f || absZ < 1e-4f ||
                    absX > 1e4f || absY > 1e4f || absZ > 1e4f)
                    return true;

                if (!float.IsNaN(sharedTopY) && !float.IsNaN(sharedBottomY))
                {
                    Vector3 refWorld = (r != null && r.gameObject.activeInHierarchy && r.bounds.size.sqrMagnitude > 1e-6f)
                        ? r.bounds.center
                        : spaceTf.position;
                    Vector3 wTop = new Vector3(refWorld.x, sharedTopY, refWorld.z);
                    Vector3 wBot = new Vector3(refWorld.x, sharedBottomY, refWorld.z);
                    float localLen = (spaceTf.InverseTransformPoint(wBot) - spaceTf.InverseTransformPoint(wTop)).magnitude;
                    if (float.IsNaN(localLen) || float.IsInfinity(localLen) || localLen < 1e-4f || localLen > 5e4f)
                        return true;
                }
            }

            if (isPoi)
            {
                string sp = ResolvePoiyomiStartPointProp(m);
                string ep = ResolvePoiyomiEndPointProp(m);
                if (string.IsNullOrEmpty(sp) || string.IsNullOrEmpty(ep))
                    return true;
            }

            return false;
        }

        private static void ComputeRendererWorldYBounds(Renderer r, out float minY, out float maxY, int subMeshIndex = -1)
        {
            minY = 0.5f;
            maxY = 1.0f;
            if (r == null) return;

            var tempActivated = new List<GameObject>();
            var tempMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var ancestorsToActivate = new List<GameObject>();
                Transform cur = r.transform;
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
                if (!r.gameObject.activeSelf)
                {
                    r.gameObject.SetActive(true);
                    tempActivated.Add(r.gameObject);
                }

                float lo = float.MaxValue, hi = float.MinValue;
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

                        if (subMeshIndex >= 0 && subMeshIndex < tempMesh.subMeshCount)
                        {
                            var tris = tempMesh.GetTriangles(subMeshIndex);
                            if (tris != null && tris.Length > 0)
                            {
                                int step = Math.Max(1, tris.Length / 900);
                                for (int i = 0; i < tris.Length; i += step)
                                {
                                    int vIdx = tris[i];
                                    if (vIdx < 0 || vIdx >= verts.Length) continue;
                                    float y = l2w.MultiplyPoint3x4(verts[vIdx]).y;
                                    if (float.IsNaN(y) || float.IsInfinity(y)) continue;
                                    if (y < lo) lo = y;
                                    if (y > hi) hi = y;
                                }
                            }
                        }

                        if (lo > hi)
                        {
                            int step = Math.Max(1, verts.Length / 600);
                            for (int i = 0; i < verts.Length; i += step)
                            {
                                float y = l2w.MultiplyPoint3x4(verts[i]).y;
                                if (float.IsNaN(y) || float.IsInfinity(y)) continue;
                                if (y < lo) lo = y;
                                if (y > hi) hi = y;
                            }
                        }
                    }
                }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf != null && mf.sharedMesh != null)
                {
                    var mesh = mf.sharedMesh;
                    var verts = mesh.vertices;
                    Matrix4x4 l2w = r.transform.localToWorldMatrix;
                    if (verts != null && verts.Length > 0)
                    {
                        if (subMeshIndex >= 0 && subMeshIndex < mesh.subMeshCount)
                        {
                            var tris = mesh.GetTriangles(subMeshIndex);
                            if (tris != null && tris.Length > 0)
                            {
                                int step = Math.Max(1, tris.Length / 900);
                                for (int i = 0; i < tris.Length; i += step)
                                {
                                    int vIdx = tris[i];
                                    if (vIdx < 0 || vIdx >= verts.Length) continue;
                                    float y = l2w.MultiplyPoint3x4(verts[vIdx]).y;
                                    if (y < lo) lo = y;
                                    if (y > hi) hi = y;
                                }
                            }
                        }

                        if (lo > hi)
                        {
                            int step = Math.Max(1, verts.Length / 600);
                            for (int i = 0; i < verts.Length; i += step)
                            {
                                float y = l2w.MultiplyPoint3x4(verts[i]).y;
                                if (y < lo) lo = y;
                                if (y > hi) hi = y;
                            }
                        }
                    }
                }

                if (lo < hi + 1e-4f && lo < float.MaxValue * 0.5f)
                {
                    minY = lo;
                    maxY = hi;
                }
                else if (r.bounds.size.sqrMagnitude > 1e-6f)
                {
                    minY = r.bounds.min.y;
                    maxY = r.bounds.max.y;
                }
                else
                {
                    minY = r.transform.position.y - 0.02f;
                    maxY = r.transform.position.y + 0.02f;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempMesh);
                for (int idx = tempActivated.Count - 1; idx >= 0; idx--)
                {
                    if (tempActivated[idx] != null)
                        tempActivated[idx].SetActive(false);
                }
            }
        }

        private static AnimationCurve BuildSteppedFloatCurve(params (float t, float v)[] pairs)
        {
            var keys = new Keyframe[pairs.Length];
            for (int i = 0; i < pairs.Length; i++)
                keys[i] = new Keyframe(pairs[i].t, pairs[i].v, float.PositiveInfinity, float.PositiveInfinity);
            var curve = new AnimationCurve(keys);
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Constant);
            }
            return curve;
        }

        private static HashSet<string> CollectNativeFxAnimatedEnabledPaths(GameObject avatarRoot)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (avatarRoot == null) return result;

            var visitedControllers = new HashSet<RuntimeAnimatorController>();
            var visitedClips = new HashSet<AnimationClip>();

            void ScanAnimatorController(RuntimeAnimatorController rac)
            {
                if (rac is AnimatorOverrideController aoc && aoc.runtimeAnimatorController != null)
                    rac = aoc.runtimeAnimatorController;
                if (rac == null || !visitedControllers.Add(rac)) return;

                var clips = rac.animationClips;
                if (clips == null) return;
                foreach (var clip in clips)
                {
                    if (clip == null || !visitedClips.Add(clip)) continue;
                    if (clip.name.IndexOf("Dissolve", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        clip.name.IndexOf("VrcRadial", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    var bindings = AnimationUtility.GetCurveBindings(clip);
                    if (bindings == null) continue;
                    foreach (var b in bindings)
                    {
                        if (string.IsNullOrEmpty(b.path)) continue;
                        if (b.propertyName == "m_Enabled" || b.propertyName == "m_IsActive")
                            result.Add(b.path);
                    }
                }
            }

            try
            {
                foreach (var comp in avatarRoot.GetComponentsInChildren<Component>(true))
                {
                    if (comp == null) continue;
                    string goName = comp.gameObject.name ?? string.Empty;
                    if (goName.StartsWith("PoiDissolve_", StringComparison.OrdinalIgnoreCase) ||
                        goName.StartsWith("Dissolve_MA_", StringComparison.OrdinalIgnoreCase) ||
                        goName.StartsWith("Dissolve_VRCFury_", StringComparison.OrdinalIgnoreCase) ||
                        goName.StartsWith("VrcRadialStudio_Installer", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string fullName = comp.GetType().FullName ?? comp.GetType().Name;
                    bool isFxSource =
                        fullName.IndexOf("VRCAvatarDescriptor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fullName.IndexOf("VRCFury", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fullName.IndexOf("ModularAvatarMergeAnimator", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isFxSource) continue;

                    var so = new SerializedObject(comp);
                    var it = so.GetIterator();
                    bool enterChildren = true;
                    while (it.Next(enterChildren))
                    {
                        enterChildren = true;
                        if (it.propertyType == SerializedPropertyType.ObjectReference &&
                            it.objectReferenceValue is RuntimeAnimatorController rac)
                        {
                            ScanAnimatorController(rac);
                        }
                    }
                }
            }
            catch { }

            return result;
        }

        // ==========================================================================================
        // ГЕНЕРАЦИЯ КЛИПОВ (ЕДИНАЯ ЛИНИЯ СМЕНЫ СВЕРХУ ВНИЗ, 2.0с, БЕЛЫЙ КРАЙ, БЕЗ VFX)
        // ==========================================================================================
        public static AnimationClip BuildLiteStaticStateClip(
            GameObject avatarRoot,
            string clipName,
            List<GameObject> targetObjects,
            List<RadialBlendShapeRule> bsRules,
            bool visible,
            bool preserveMaterialSwapSlots = false,
            HashSet<GameObject> invertedObjects = null)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            HashSet<string> nativeFxEnabledPaths = CollectNativeFxAnimatedEnabledPaths(avatarRoot);

            if (targetObjects != null)
            {
                foreach (var go in targetObjects.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
                {
                    bool effVis = (invertedObjects != null && invertedObjects.Contains(go)) ? !visible : visible;
                    float v = effVis ? 1f : 0f;
                    string goPath = AnimationUtility.CalculateTransformPath(go.transform, avatarRoot.transform);
                    bool safeActive = VrcRadialMenuBuilder.IsSafeToToggleGameObjectActive(go);
                    if (safeActive)
                    {
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(goPath, typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0f, v), new Keyframe(0.02f, v)));
                        foreach (var repGo in VrcRadialMenuBuilder.CollectReparentedMaChildObjects(go, avatarRoot))
                        {
                            string repPath = AnimationUtility.CalculateTransformPath(repGo.transform, avatarRoot.transform);
                            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(repPath, typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0f, v), new Keyframe(0.02f, v)));
                        }
                    }
                    else
                    {
                        if (!go.activeSelf)
                            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(goPath, typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.02f, 1f)));
                        foreach (var repGo in VrcRadialMenuBuilder.CollectReparentedMaChildObjects(go, avatarRoot))
                        {
                            if (!repGo.activeSelf)
                            {
                                string repPath = AnimationUtility.CalculateTransformPath(repGo.transform, avatarRoot.transform);
                                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(repPath, typeof(GameObject), "m_IsActive"), new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.02f, 1f)));
                            }
                        }
                    }

                    BindDelayedPhysBoneCurves(clip, avatarRoot, go, isStatic: true, turnOnOrVisible: effVis, dur: 0.02f);
                    BindLiteAuxiliaryEffectCurves(clip, avatarRoot, go, isStatic: true, turnOnOrVisible: effVis, dur: 0.02f, sharedTopY: 0f, sharedBottomY: 0f);

                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r == null || r.sharedMaterials == null) continue;
                        if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                        if (!VrcRadialMenuBuilder.IsValidVisualRenderer(r)) continue;
                        string rPath = AnimationUtility.CalculateTransformPath(r.transform, avatarRoot.transform);
                        Type rType = r.GetType();
                        bool isNativeFxControlled = nativeFxEnabledPaths.Contains(rPath);
                        Material lilMat = r.sharedMaterials.FirstOrDefault(m => m != null && m.HasProperty("_DissolveParams") && m.HasProperty("_DissolvePos"));
                        Material poiMat = r.sharedMaterials.FirstOrDefault(m => m != null && !(m.HasProperty("_DissolveParams") && m.HasProperty("_DissolvePos")) && m.HasProperty("_DissolveAlpha"));

                        // В видимом состоянии покоя (effVis == true) НЕ пишем кривую Dissolve,
                        // чтобы полное растворение всего аватара (Fuwakie lilToon / Poiyomi) могло свободно растворить эту вещь вместе с телом!
                        // Также не перебиваем родной FX-тоггл m_Enabled у аксессуаров с анимацией m_Enabled в FX!
                        if ((r.enabled || !effVis || !safeActive) && !isNativeFxControlled)
                        {
                            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "m_Enabled"), new AnimationCurve(new Keyframe(0f, v), new Keyframe(0.02f, v)));
                        }
                        var smats = r.sharedMaterials;
                        bool allFallback = smats.Length > 0 && smats.All(m => NeedsLiteBoundsTimedFallback(m, r, avatarRoot));
                        if (effVis && !preserveMaterialSwapSlots)
                        {
                            for (int mi = 0; mi < smats.Length; mi++)
                            {
                                Material slotMat = smats[mi];
                                if (slotMat == null) continue;
                                bool needsRestore = TryGetLiteCutoutAnimTwin(slotMat) != null
                                                 || ((!allFallback || isNativeFxControlled) && NeedsLiteBoundsTimedFallback(slotMat, r, avatarRoot));
                                if (!needsRestore) continue;
                                var mb = EditorCurveBinding.PPtrCurve(rPath, rType, $"m_Materials.Array.data[{mi}]");
                                AnimationUtility.SetObjectReferenceCurve(clip, mb, new[]
                                {
                                    new ObjectReferenceKeyframe { time = 0f, value = slotMat },
                                    new ObjectReferenceKeyframe { time = 0.02f, value = slotMat }
                                });
                            }
                        }
                        else if (!effVis && allFallback && isNativeFxControlled)
                        {
                            Material invMat = GetOrCreateLiteInvisibleClipMaterial(ResolveFolderForLiteInvisibleMaterial(r));
                            if (invMat != null)
                            {
                                for (int mi = 0; mi < smats.Length; mi++)
                                {
                                    if (smats[mi] == null) continue;
                                    var mb = EditorCurveBinding.PPtrCurve(rPath, rType, $"m_Materials.Array.data[{mi}]");
                                    AnimationUtility.SetObjectReferenceCurve(clip, mb, new[]
                                    {
                                        new ObjectReferenceKeyframe { time = 0f, value = invMat },
                                        new ObjectReferenceKeyframe { time = 0.02f, value = invMat }
                                    });
                                }
                            }
                        }
                        if (!effVis)
                        {
                            if (lilMat != null)
                                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveParams.z"), new AnimationCurve(new Keyframe(0f, 1000f), new Keyframe(0.02f, 1000f)));
                            if (poiMat != null)
                                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveAlpha"), new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.02f, 1f)));
                        }
                    }
                }
            }

            WriteConstantBlendShapes(clip, avatarRoot, bsRules, visible, 0.02f);
            return clip;
        }

        public static AnimationClip BuildLiteDissolveClip(
            GameObject avatarRoot,
            string clipName,
            List<GameObject> targetObjects,
            List<RadialBlendShapeRule> bsRules,
            bool turnOn,
            float sharedTopY,
            float sharedBottomY,
            float durationSeconds = LiteDurationSeconds,
            float borderWidth = 0.045f,
            bool enableSeamOverlap = false,
            float seamOffset = 0.021f,
            bool preserveMaterialSwapSlots = false,
            HashSet<GameObject> invertedObjects = null)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            float dur = Mathf.Clamp(durationSeconds > 0.1f ? durationSeconds : LiteDurationSeconds, 0.4f, 6.0f);
            HashSet<string> nativeFxEnabledPaths = CollectNativeFxAnimatedEnabledPaths(avatarRoot);

            if (targetObjects != null)
            {
                foreach (var go in targetObjects.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
                {
                    bool effTurnOn = (invertedObjects != null && invertedObjects.Contains(go)) ? !turnOn : turnOn;
                    BindObjectDissolveCurves(clip, avatarRoot, go, effTurnOn, dur, sharedTopY, sharedBottomY, borderWidth, enableSeamOverlap, seamOffset, nativeFxEnabledPaths, preserveMaterialSwapSlots);
                }
            }

            WriteConstantBlendShapes(clip, avatarRoot, bsRules, turnOn, dur);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }

        public static AnimationClip BuildLiteOutfitDissolveClip(
            GameObject avatarRoot,
            string clipName,
            List<GameObject> activeObjs,
            List<GameObject> allFolderObjs,
            List<RadialBlendShapeRule> activeBsRules,
            List<RadialBlendShapeRule> allFolderBsRules,
            float sharedTopY,
            float sharedBottomY,
            float durationSeconds = LiteDurationSeconds,
            float borderWidth = 0.045f,
            bool enableSeamOverlap = false)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            float dur = Mathf.Clamp(durationSeconds > 0.1f ? durationSeconds : LiteDurationSeconds, 0.4f, 6.0f);
            var activeSet = activeObjs != null ? new HashSet<GameObject>(activeObjs.Where(g => g != null)) : new HashSet<GameObject>();
            HashSet<string> nativeFxEnabledPaths = CollectNativeFxAnimatedEnabledPaths(avatarRoot);

            if (allFolderObjs != null)
            {
                foreach (var go in allFolderObjs.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct())
                {
                    bool turnOn = activeSet.Contains(go);
                    BindObjectDissolveCurves(clip, avatarRoot, go, turnOn, dur, sharedTopY, sharedBottomY, borderWidth, enableSeamOverlap, 0.021f, nativeFxEnabledPaths);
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
                    float w = activeBsMap.TryGetValue(key, out var act) ? act.val : rule.valueWhenOff;
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{rule.blendShapeName}"), new AnimationCurve(new Keyframe(0f, w), new Keyframe(dur, w)));
                }
            }

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }

        private static bool IsActiveRelativeToTarget(Transform tf, Transform targetRoot)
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

        private static void BindLiteAuxiliaryEffectCurves(
            AnimationClip clip,
            GameObject avatarRoot,
            GameObject go,
            bool isStatic,
            bool turnOnOrVisible,
            float dur,
            float sharedTopY,
            float sharedBottomY)
        {
            if (clip == null || avatarRoot == null || go == null) return;

            float EvalWorldYCrossTime(float worldY)
            {
                float span = sharedTopY - sharedBottomY;
                if (span < 0.05f) return Mathf.Clamp(0.5f * dur, 0.02f, Mathf.Max(0.04f, dur - 0.02f));
                float u = Mathf.Clamp01((sharedTopY - worldY) / span);
                return Mathf.Clamp(u * dur, 0.02f, Mathf.Max(0.04f, dur - 0.02f));
            }

            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null || !IsActiveRelativeToTarget(ps.transform, go.transform)) continue;
                string psPath = AnimationUtility.CalculateTransformPath(ps.transform, avatarRoot.transform);
                float tCross = isStatic ? 0f : EvalWorldYCrossTime(ps.transform.position.y);

                if (ps.emission.enabled)
                {
                    AnimationCurve emCurve;
                    if (isStatic)
                    {
                        float v = turnOnOrVisible ? 1f : 0f;
                        emCurve = new AnimationCurve(new Keyframe(0f, v), new Keyframe(dur, v));
                    }
                    else
                    {
                        emCurve = turnOnOrVisible
                            ? BuildSteppedFloatCurve((0f, 0f), (Mathf.Max(0.01f, tCross - 0.01f), 0f), (tCross, 1f), (dur, 1f))
                            : BuildSteppedFloatCurve((0f, 1f), (Mathf.Max(0.01f, tCross - 0.08f), 1f), (Mathf.Max(0.02f, tCross - 0.07f), 0f), (dur, 0f));
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(psPath, typeof(ParticleSystem), "EmissionModule.enabled"), emCurve);
                }

                if (ps.TryGetComponent<ParticleSystemRenderer>(out var psr) && psr != null && psr.enabled)
                {
                    AnimationCurve psrCurve;
                    if (isStatic)
                    {
                        float v = turnOnOrVisible ? 1f : 0f;
                        psrCurve = new AnimationCurve(new Keyframe(0f, v), new Keyframe(dur, v));
                    }
                    else
                    {
                        psrCurve = turnOnOrVisible
                            ? BuildSteppedFloatCurve((0f, 0f), (Mathf.Max(0.01f, tCross - 0.01f), 0f), (tCross, 1f), (dur, 1f))
                            : BuildSteppedFloatCurve((0f, 1f), (tCross, 1f), (Mathf.Min(dur, tCross + 0.01f), 0f), (dur, 0f));
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(psPath, typeof(ParticleSystemRenderer), "m_Enabled"), psrCurve);
                }
            }

            foreach (var comp in go.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || !IsActiveRelativeToTarget(comp.transform, go.transform)) continue;
                Type ct = null;
                if (comp is TrailRenderer tr && tr.enabled) ct = typeof(TrailRenderer);
                else if (comp is LineRenderer lr && lr.enabled) ct = typeof(LineRenderer);
                else if (comp is Light lt && lt.enabled) ct = typeof(Light);
                if (ct == null) continue;

                string cPath = AnimationUtility.CalculateTransformPath(comp.transform, avatarRoot.transform);
                AnimationCurve cCurve;
                if (isStatic)
                {
                    float v = turnOnOrVisible ? 1f : 0f;
                    cCurve = new AnimationCurve(new Keyframe(0f, v), new Keyframe(dur, v));
                }
                else
                {
                    float tCross = EvalWorldYCrossTime(comp.transform.position.y);
                    cCurve = turnOnOrVisible
                        ? BuildSteppedFloatCurve((0f, 0f), (Mathf.Max(0.01f, tCross - 0.01f), 0f), (tCross, 1f), (dur, 1f))
                        : BuildSteppedFloatCurve((0f, 1f), (tCross, 1f), (Mathf.Min(dur, tCross + 0.01f), 0f), (dur, 0f));
                }
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(cPath, ct, "m_Enabled"), cCurve);
            }
        }

        private static void BindDelayedPhysBoneCurves(
            AnimationClip clip,
            GameObject avatarRoot,
            GameObject go,
            bool isStatic,
            bool turnOnOrVisible,
            float dur)
        {
            if (clip == null || avatarRoot == null || go == null) return;
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || !mb.enabled) continue;
                string tn = mb.GetType().Name;
                if (tn.IndexOf("VRCPhysBone", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (tn.IndexOf("Collider", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                string pbPath = AnimationUtility.CalculateTransformPath(mb.transform, avatarRoot.transform);
                if (string.IsNullOrEmpty(pbPath) || !seenPaths.Add(pbPath)) continue;

                AnimationCurve curve;
                if (isStatic)
                {
                    float v = turnOnOrVisible ? 1f : 0f;
                    curve = new AnimationCurve(new Keyframe(0f, v), new Keyframe(dur, v));
                }
                else
                {
                    float holdEnd = Mathf.Max(0.01f, dur - 0.02f);
                    curve = turnOnOrVisible
                        ? BuildSteppedFloatCurve((0f, 0f), (holdEnd, 0f), (dur, 1f))
                        : BuildSteppedFloatCurve((0f, 1f), (holdEnd, 1f), (dur, 0f));
                }

                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(pbPath, mb.GetType(), "m_Enabled"), curve);
            }
        }

        private static void BindObjectDissolveCurves(
            AnimationClip clip,
            GameObject avatarRoot,
            GameObject go,
            bool turnOn,
            float dur,
            float sharedTopY,
            float sharedBottomY,
            float borderWidth = 0.045f,
            bool enableSeamOverlap = false,
            float seamOffset = 0.021f,
            HashSet<string> nativeFxEnabledPaths = null,
            bool preserveMaterialSwapSlots = false)
        {
            string goPath = AnimationUtility.CalculateTransformPath(go.transform, avatarRoot.transform);
            bool safeActive = VrcRadialMenuBuilder.IsSafeToToggleGameObjectActive(go);
            if (safeActive)
            {
                var activeCurve = turnOn
                    ? new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(dur, 1f))
                    : BuildSteppedFloatCurve((0f, 1f), (Mathf.Max(0.01f, dur - 0.02f), 1f), (dur, 0f));
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(goPath, typeof(GameObject), "m_IsActive"), activeCurve);
                foreach (var repGo in VrcRadialMenuBuilder.CollectReparentedMaChildObjects(go, avatarRoot))
                {
                    string repPath = AnimationUtility.CalculateTransformPath(repGo.transform, avatarRoot.transform);
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(repPath, typeof(GameObject), "m_IsActive"), activeCurve);
                }
            }
            else
            {
                var stayActiveCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(dur, 1f));
                if (!go.activeSelf)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(goPath, typeof(GameObject), "m_IsActive"), stayActiveCurve);
                foreach (var repGo in VrcRadialMenuBuilder.CollectReparentedMaChildObjects(go, avatarRoot))
                {
                    if (!repGo.activeSelf)
                    {
                        string repPath = AnimationUtility.CalculateTransformPath(repGo.transform, avatarRoot.transform);
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(repPath, typeof(GameObject), "m_IsActive"), stayActiveCurve);
                    }
                }
            }

            BindDelayedPhysBoneCurves(clip, avatarRoot, go, isStatic: false, turnOnOrVisible: turnOn, dur: dur);
            BindLiteAuxiliaryEffectCurves(clip, avatarRoot, go, isStatic: false, turnOnOrVisible: turnOn, dur: dur, sharedTopY: sharedTopY, sharedBottomY: sharedBottomY);

            float EvalCrossTime(float minY, float maxY)
            {
                float midY = 0.5f * (minY + maxY);
                float u = Mathf.Clamp01((sharedTopY - midY) / Mathf.Max(0.05f, sharedTopY - sharedBottomY));
                return Mathf.Clamp(u * dur, 0.02f, Mathf.Max(0.04f, dur - 0.02f));
            }

            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (r is SkinnedMeshRenderer emptySmr && emptySmr.sharedMesh == null) continue;
                if (r is MeshRenderer && (!r.TryGetComponent<MeshFilter>(out var checkMf) || checkMf == null || checkMf.sharedMesh == null)) continue;
                string rPath = AnimationUtility.CalculateTransformPath(r.transform, avatarRoot.transform);
                bool isNativeFxControlled = nativeFxEnabledPaths != null && nativeFxEnabledPaths.Contains(rPath);
                bool allowEnabledCurve = (r.enabled || !safeActive) && !isNativeFxControlled;
                Type rType = r.GetType();
                var smats = r.sharedMaterials;

                Material lilMat = smats.FirstOrDefault(m => m != null && m.HasProperty("_DissolveParams") && m.HasProperty("_DissolvePos") && !NeedsLiteBoundsTimedFallback(m, r, avatarRoot, sharedTopY, sharedBottomY));
                Material poiMat = smats.FirstOrDefault(m => m != null && !(m.HasProperty("_DissolveParams") && m.HasProperty("_DissolvePos")) && m.HasProperty("_DissolveAlpha") && !NeedsLiteBoundsTimedFallback(m, r, avatarRoot, sharedTopY, sharedBottomY));
                bool allSlotsFallback = lilMat == null && poiMat == null;

                ComputeRendererWorldYBounds(r, out float rMinY, out float rMaxY);
                float tCross = EvalCrossTime(rMinY, rMaxY);
                float sweepEnd = Mathf.Max(0.05f, dur - 0.02f);

                if (allSlotsFallback)
                {
                    if (allowEnabledCurve)
                    {
                        AnimationCurve fallbackEnabled = turnOn
                            ? BuildSteppedFloatCurve((0f, 0f), (Mathf.Max(0.01f, tCross - 0.01f), 0f), (tCross, 1f), (dur, 1f))
                            : BuildSteppedFloatCurve((0f, 1f), (tCross, 1f), (Mathf.Min(dur, tCross + 0.01f), 0f), (dur, 0f));
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "m_Enabled"), fallbackEnabled);
                    }
                    else if (isNativeFxControlled)
                    {
                        Material invFallbackMat = GetOrCreateLiteInvisibleClipMaterial(ResolveFolderForLiteInvisibleMaterial(r));
                        if (invFallbackMat != null)
                        {
                            for (int mi = 0; mi < smats.Length; mi++)
                            {
                                Material slotMat = smats[mi];
                                if (slotMat == null) continue;
                                ComputeRendererWorldYBounds(r, out float smMinY, out float smMaxY, subMeshIndex: mi);
                                float slotTCross = EvalCrossTime(smMinY, smMaxY);
                                var mb = EditorCurveBinding.PPtrCurve(rPath, rType, $"m_Materials.Array.data[{mi}]");
                                ObjectReferenceKeyframe[] subKeys = !turnOn
                                    ? new[]
                                    {
                                        new ObjectReferenceKeyframe { time = 0f, value = slotMat },
                                        new ObjectReferenceKeyframe { time = slotTCross, value = invFallbackMat },
                                        new ObjectReferenceKeyframe { time = dur, value = invFallbackMat }
                                    }
                                    : new[]
                                    {
                                        new ObjectReferenceKeyframe { time = 0f, value = invFallbackMat },
                                        new ObjectReferenceKeyframe { time = slotTCross, value = slotMat },
                                        new ObjectReferenceKeyframe { time = dur, value = slotMat }
                                    };
                                AnimationUtility.SetObjectReferenceCurve(clip, mb, subKeys);
                            }
                        }
                    }
                    continue;
                }

                if (lilMat != null)
                {
                    ProjectWorldYToLilToonRange(r, avatarRoot, sharedTopY, sharedBottomY, out float startZ, out float endZ, out Vector3 localDown);
                    float actualWorldSpan = Mathf.Max(0.015f, Mathf.Abs(sharedTopY - sharedBottomY));
                    float localSpan = Mathf.Max(1e-5f, endZ - startZ);
                    float localPerWorld = Mathf.Clamp(localSpan / actualWorldSpan, 1e-4f, 1e4f);

                    float worldBw = Mathf.Clamp(Mathf.Min(borderWidth, actualWorldSpan * 0.30f), 0.005f, 0.25f);
                    float localBw = worldBw * localPerWorld;
                    float worldNs = Mathf.Clamp(Mathf.Min(0.035f, actualWorldSpan * 0.14f), 0.002f, 0.08f);
                    float localNs = worldNs * localPerWorld;
                    float localPad = Mathf.Clamp(localBw * 0.55f + localNs * 0.6f, localSpan * 0.02f, localSpan * 0.22f);
                    startZ -= localPad;
                    endZ += localPad;

                    // Для синхронного появления СВЕРХУ ВНИЗ на lilToon: переворачиваем _DissolvePos.xyz при появлении!
                    Vector3 dir = turnOn ? -localDown : localDown;
                    SetConstVec3Curves(clip, rPath, rType, "material._DissolvePos", dir, dur);

                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveParams.x"), new AnimationCurve(new Keyframe(0f, 3f), new Keyframe(dur, 3f)));
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveParams.y"), new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(dur, 1f)));
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveParams.w"), new AnimationCurve(new Keyframe(0f, localBw), new Keyframe(dur, localBw)));
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveNoiseStrength"), new AnimationCurve(new Keyframe(0f, localNs), new Keyframe(dur, localNs)));

                    float fromZ = turnOn ? -startZ : startZ;
                    float toZ = turnOn ? -endZ : endZ;
                    if (turnOn && enableSeamOverlap)
                    {
                        float shift = Mathf.Clamp(seamOffset * localPerWorld, -localSpan * 0.25f, localSpan * 0.25f);
                        fromZ -= shift;
                        toZ -= shift;
                    }
                    var zCurve = new AnimationCurve(
                        new Keyframe(0f, fromZ),
                        new Keyframe(sweepEnd, toZ),
                        new Keyframe(dur, turnOn ? -1000f : 1000f));
                    for (int k = 0; k < zCurve.length; k++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(zCurve, k, AnimationUtility.TangentMode.Linear);
                        AnimationUtility.SetKeyRightTangentMode(zCurve, k, AnimationUtility.TangentMode.Linear);
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveParams.z"), zCurve);
                }

                if (poiMat != null)
                {
                    ProjectWorldYToRendererSpace(r, avatarRoot, sharedTopY, sharedBottomY, out Vector3 localTop, out Vector3 localBottom);
                    // Исчезающая вещь: Start=Top, End=Bottom, Alpha 0->1 (Сверху вниз)
                    // Появляющаяся вещь: Start=Bottom, End=Top, Alpha 1->0 (Сверху вниз по ТОЙ ЖЕ линии!)
                    Vector3 st = turnOn ? localBottom : localTop;
                    Vector3 en = turnOn ? localTop : localBottom;

                    var startProps = new HashSet<string>(StringComparer.Ordinal);
                    var endProps = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var m in smats)
                    {
                        if (m == null) continue;
                        string sp = ResolvePoiyomiStartPointProp(m);
                        string ep = ResolvePoiyomiEndPointProp(m);
                        if (!string.IsNullOrEmpty(sp)) startProps.Add(sp);
                        if (!string.IsNullOrEmpty(ep)) endProps.Add(ep);
                    }
                    if (startProps.Count == 0)
                        startProps.Add(poiMat.HasProperty("_DissolveStartPoint") ? "_DissolveStartPoint" : "_DissolveP2PStartPoint");
                    if (endProps.Count == 0)
                        endProps.Add(poiMat.HasProperty("_DissolveEndPoint") ? "_DissolveEndPoint" : "_DissolveP2PEndPoint");

                    foreach (string sp in startProps)
                        SetConstVec4Curves(clip, rPath, rType, "material." + sp, new Vector4(st.x, st.y, st.z, 0f), dur);
                    foreach (string ep in endProps)
                        SetConstVec4Curves(clip, rPath, rType, "material." + ep, new Vector4(en.x, en.y, en.z, 0f), dur);

                    // Фиксируем параметры кромки на время перехода (только в DissolveON/DissolveOFF), чтобы прежние Reset-клипы (Write Defaults OFF) не сжимали кромку!
                    if (poiMat.HasProperty("_DissolveEdgeWidth"))
                        SetConstFloatCurve(clip, rPath, rType, "material._DissolveEdgeWidth", poiMat.GetFloat("_DissolveEdgeWidth"), dur);
                    if (poiMat.HasProperty("_DissolveSoftness"))
                        SetConstFloatCurve(clip, rPath, rType, "material._DissolveSoftness", poiMat.GetFloat("_DissolveSoftness"), dur);
                    if (poiMat.HasProperty("_DissolveEdgeEmission"))
                        SetConstFloatCurve(clip, rPath, rType, "material._DissolveEdgeEmission", poiMat.GetFloat("_DissolveEdgeEmission"), dur);
                    if (poiMat.HasProperty("_DissolveP2PEdgeLength"))
                        SetConstFloatCurve(clip, rPath, rType, "material._DissolveP2PEdgeLength", poiMat.GetFloat("_DissolveP2PEdgeLength"), dur);

                    string noiseStrProp = ResolvePoiyomiScalarProp(poiMat, new[] { "_DissolveDetailStrength", "_DissolveNoiseStrength" });
                    if (!string.IsNullOrEmpty(noiseStrProp))
                        SetConstFloatCurve(clip, rPath, rType, "material." + noiseStrProp, poiMat.GetFloat(noiseStrProp), dur);

                    string edgeGradProp = ResolvePoiyomiScalarProp(poiMat, new[] { "_DissolveEdgeGradient", "_DissolveEdgeGradientEnabled", "_DissolveUseEdgeGradient" });
                    if (!string.IsNullOrEmpty(edgeGradProp))
                        SetConstFloatCurve(clip, rPath, rType, "material." + edgeGradProp, poiMat.GetFloat(edgeGradProp), dur);

                    if (poiMat.HasProperty("_DissolveEdgeColor"))
                        SetConstColorCurves(clip, rPath, rType, "material._DissolveEdgeColor", poiMat.GetColor("_DissolveEdgeColor"), dur);
                    else if (poiMat.HasProperty("_DissolveEdgeColor1"))
                        SetConstColorCurves(clip, rPath, rType, "material._DissolveEdgeColor1", poiMat.GetColor("_DissolveEdgeColor1"), dur);

                    AnimationCurve aCurve;
                    if (!turnOn)
                    {
                        aCurve = AnimationCurve.Linear(0f, 0f, dur, 1f);
                    }
                    else if (enableSeamOverlap && dur > 0.05f)
                    {
                        float edgeOverlap = Mathf.Clamp(seamOffset, -0.25f, 0.25f);
                        const int steps = 24;
                        var keys = new Keyframe[steps + 1];
                        for (int si = 0; si <= steps; si++)
                        {
                            float u = (float)si / steps;
                            float t = u * dur;
                            float baseA = 1f - u;
                            float ramp = Mathf.Clamp01(Mathf.Min(u / 0.03f, (1f - u) / 0.03f));
                            float shift = (si == 0 || si == steps) ? 0f : (edgeOverlap * ramp);
                            keys[si] = new Keyframe(t, Mathf.Clamp01(baseA - shift));
                        }
                        aCurve = new AnimationCurve(keys);
                    }
                    else
                    {
                        aCurve = AnimationCurve.Linear(0f, 1f, dur, 0f);
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "material._DissolveAlpha"), aCurve);
                }

                if (allowEnabledCurve)
                {
                    var enabledCurve = turnOn
                        ? new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(dur, 1f))
                        : BuildSteppedFloatCurve((0f, 1f), (Mathf.Max(0.01f, dur - 0.01f), 1f), (dur, 0f));
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(rPath, rType, "m_Enabled"), enabledCurve);
                }

                // Слот-уровневая обработка: _CutoutAnim (для Refraction/Gem) и переключение на LiteInvisibleClip для не-dissolve слотов смешанного рендерера
                {
                    Material invisibleMat = null;
                    for (int mi = 0; mi < smats.Length; mi++)
                    {
                        Material slotMat = smats[mi];
                        if (slotMat == null) continue;
                        var mb = EditorCurveBinding.PPtrCurve(rPath, rType, $"m_Materials.Array.data[{mi}]");

                        Material cutoutTwin = TryGetLiteCutoutAnimTwin(slotMat);
                        if (cutoutTwin != null)
                        {
                            ObjectReferenceKeyframe[] matKeys = !turnOn
                                ? new[]
                                {
                                    new ObjectReferenceKeyframe { time = 0f, value = cutoutTwin },
                                    new ObjectReferenceKeyframe { time = dur, value = cutoutTwin }
                                }
                                : new[]
                                {
                                    new ObjectReferenceKeyframe { time = 0f, value = cutoutTwin },
                                    new ObjectReferenceKeyframe { time = sweepEnd, value = slotMat },
                                    new ObjectReferenceKeyframe { time = dur, value = slotMat }
                                };
                            AnimationUtility.SetObjectReferenceCurve(clip, mb, matKeys);
                        }
                        else if (NeedsLiteBoundsTimedFallback(slotMat, r, avatarRoot, sharedTopY, sharedBottomY))
                        {
                            if (invisibleMat == null)
                                invisibleMat = GetOrCreateLiteInvisibleClipMaterial(ResolveFolderForLiteInvisibleMaterial(r));
                            if (invisibleMat != null)
                            {
                                ComputeRendererWorldYBounds(r, out float smMinY, out float smMaxY, subMeshIndex: mi);
                                float slotTCross = EvalCrossTime(smMinY, smMaxY);
                                ObjectReferenceKeyframe[] subKeys = !turnOn
                                    ? new[]
                                    {
                                        new ObjectReferenceKeyframe { time = 0f, value = slotMat },
                                        new ObjectReferenceKeyframe { time = slotTCross, value = invisibleMat },
                                        new ObjectReferenceKeyframe { time = dur, value = invisibleMat }
                                    }
                                    : new[]
                                    {
                                        new ObjectReferenceKeyframe { time = 0f, value = invisibleMat },
                                        new ObjectReferenceKeyframe { time = slotTCross, value = slotMat },
                                        new ObjectReferenceKeyframe { time = dur, value = slotMat }
                                    };
                                AnimationUtility.SetObjectReferenceCurve(clip, mb, subKeys);
                            }
                        }
                    }
                }
            }
        }

        private static void WriteConstantBlendShapes(AnimationClip clip, GameObject avatarRoot, List<RadialBlendShapeRule> bsRules, bool turnOn, float dur)
        {
            if (bsRules == null) return;
            foreach (var rule in bsRules)
            {
                if (rule == null || string.IsNullOrEmpty(rule.blendShapeName)) continue;
                var smr = rule.ResolveRenderer(avatarRoot);
                if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(rule.blendShapeName) < 0) continue;
                string path = AnimationUtility.CalculateTransformPath(smr.transform, avatarRoot.transform);
                float w = turnOn ? rule.valueWhenOn : rule.valueWhenOff;
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), $"blendShape.{rule.blendShapeName}"), new AnimationCurve(new Keyframe(0f, w), new Keyframe(dur, w)));
            }
        }

        private static void SetConstFloatCurve(AnimationClip clip, string path, Type type, string propName, float val, float dur)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, propName), new AnimationCurve(new Keyframe(0f, val), new Keyframe(dur, val)));
        }

        private static void SetConstColorCurves(AnimationClip clip, string path, Type type, string baseProp, Color col, float dur)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".r"), new AnimationCurve(new Keyframe(0f, col.r), new Keyframe(dur, col.r)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".g"), new AnimationCurve(new Keyframe(0f, col.g), new Keyframe(dur, col.g)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".b"), new AnimationCurve(new Keyframe(0f, col.b), new Keyframe(dur, col.b)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".a"), new AnimationCurve(new Keyframe(0f, col.a), new Keyframe(dur, col.a)));
        }

        private static void SetConstVec3Curves(AnimationClip clip, string path, Type type, string baseProp, Vector3 v, float dur)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".x"), new AnimationCurve(new Keyframe(0f, v.x), new Keyframe(dur, v.x)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".y"), new AnimationCurve(new Keyframe(0f, v.y), new Keyframe(dur, v.y)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".z"), new AnimationCurve(new Keyframe(0f, v.z), new Keyframe(dur, v.z)));
        }

        private static void SetConstVec4Curves(AnimationClip clip, string path, Type type, string baseProp, Vector4 v, float dur)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".x"), new AnimationCurve(new Keyframe(0f, v.x), new Keyframe(dur, v.x)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".y"), new AnimationCurve(new Keyframe(0f, v.y), new Keyframe(dur, v.y)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".z"), new AnimationCurve(new Keyframe(0f, v.z), new Keyframe(dur, v.z)));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, type, baseProp + ".w"), new AnimationCurve(new Keyframe(0f, v.w), new Keyframe(dur, v.w)));
        }
    }

    /// <summary>
    /// Неразрушающий VRChat SDK Preprocess-хук (Play Mode и загрузка в VRChat):
    /// Находит в объединённом FX-контроллере аватара (включая VRCFury / Modular Avatar) любые родные клипы смены цветов
    /// (COLORS/*, HUE/* Material Swap) для мешей с _RadialLiteDissolve, клонирует их В ПАМЯТИ и переносит туда
    /// настройки Dissolve — 100% сохраняя родной цвет/текстуру аватара и не трогая файлы на диске!
    /// </summary>
    public class VrcRadialLiteDissolvePreprocessHook : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => 2050;

        private const string BuildTempFolder = "Assets/VrcRadialMenuStudio/_BuildTemp";
        private static readonly List<string> s_buildTempPaths = new List<string>();

        internal static void CleanupBuildTempAssets()
        {
            if (s_buildTempPaths.Count > 0)
            {
                for (int i = s_buildTempPaths.Count - 1; i >= 0; i--)
                {
                    string p = s_buildTempPaths[i];
                    if (!string.IsNullOrEmpty(p) && AssetDatabase.LoadMainAssetAtPath(p) != null)
                        AssetDatabase.DeleteAsset(p);
                }
                s_buildTempPaths.Clear();
            }

            if (AssetDatabase.IsValidFolder(BuildTempFolder))
            {
                string[] guids = AssetDatabase.FindAssets(string.Empty, new[] { BuildTempFolder });
                if (guids == null || guids.Length == 0)
                    AssetDatabase.DeleteAsset(BuildTempFolder);
            }
        }

        private static void EnsureBuildTempFolder()
        {
            if (AssetDatabase.IsValidFolder(BuildTempFolder)) return;
            if (!AssetDatabase.IsValidFolder("Assets/VrcRadialMenuStudio"))
                AssetDatabase.CreateFolder("Assets", "VrcRadialMenuStudio");
            if (!AssetDatabase.IsValidFolder(BuildTempFolder))
                AssetDatabase.CreateFolder("Assets/VrcRadialMenuStudio", "_BuildTemp");
        }

        private static bool IsDisposableBuildController(AnimatorController ctrl)
        {
            if (ctrl == null) return false;
            string p = AssetDatabase.GetAssetPath(ctrl);
            if (string.IsNullOrEmpty(p)) return false;
            return p.StartsWith("Packages/nadena.dev.ndmf/__Generated/", StringComparison.OrdinalIgnoreCase) ||
                   p.IndexOf("/_BuildTemp/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static AnimatorController PrepareWritableController(
            AnimatorController origCtrl,
            SerializedObject soDesc,
            SerializedProperty layerElem,
            Component desc,
            bool isRealBuild,
            out UnityEngine.Object subAssetContainer)
        {
            subAssetContainer = null;
            if (origCtrl == null) return null;

            if (!isRealBuild)
            {
                if (AssetDatabase.Contains(origCtrl))
                {
                    var memCopy = UnityEngine.Object.Instantiate(origCtrl);
                    memCopy.name = origCtrl.name + "_RadialLiteSwap";
                    layerElem.FindPropertyRelative("animatorController").objectReferenceValue = memCopy;
                    soDesc.ApplyModifiedPropertiesWithoutUndo();
                    return memCopy;
                }
                return origCtrl;
            }

            string origPath = AssetDatabase.GetAssetPath(origCtrl);
            if (IsDisposableBuildController(origCtrl))
            {
                subAssetContainer = AssetDatabase.LoadMainAssetAtPath(origPath);
                return origCtrl;
            }

            if (!string.IsNullOrEmpty(origPath) && AssetDatabase.Contains(origCtrl))
            {
                EnsureBuildTempFolder();
                string tempPath = AssetDatabase.GenerateUniqueAssetPath($"{BuildTempFolder}/RadialFxSwap_{Guid.NewGuid():N}.controller");
                if (AssetDatabase.CopyAsset(origPath, tempPath))
                {
                    var diskCopy = AssetDatabase.LoadAssetAtPath<AnimatorController>(tempPath);
                    if (diskCopy != null)
                    {
                        s_buildTempPaths.Add(tempPath);
                        layerElem.FindPropertyRelative("animatorController").objectReferenceValue = diskCopy;
                        soDesc.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(desc);
                        subAssetContainer = diskCopy;
                        return diskCopy;
                    }
                }
            }

            EnsureBuildTempFolder();
            string fallbackCtrlPath = AssetDatabase.GenerateUniqueAssetPath($"{BuildTempFolder}/RadialFxSwap_{Guid.NewGuid():N}.controller");
            var clonedFallback = UnityEngine.Object.Instantiate(origCtrl);
            clonedFallback.name = origCtrl.name + "_RadialLiteSwap";
            AssetDatabase.CreateAsset(clonedFallback, fallbackCtrlPath);
            s_buildTempPaths.Add(fallbackCtrlPath);
            layerElem.FindPropertyRelative("animatorController").objectReferenceValue = clonedFallback;
            soDesc.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(desc);
            subAssetContainer = clonedFallback;
            return clonedFallback;
        }

        private static void PersistBuildSubAssets(
            IEnumerable<UnityEngine.Object> objs,
            AnimatorController workingCtrl,
            ref UnityEngine.Object container)
        {
            if (objs == null) return;
            bool dirty = false;
            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (var obj in objs)
                {
                    if (obj == null || EditorUtility.IsPersistent(obj)) continue;

                    if (container != null && EditorUtility.IsPersistent(container))
                    {
                        try
                        {
                            AssetDatabase.AddObjectToAsset(obj, container);
                            EditorUtility.SetDirty(obj);
                            dirty = true;
                            continue;
                        }
                        catch { }
                    }

                    EnsureBuildTempFolder();
                    string fallbackAssetPath = AssetDatabase.GenerateUniqueAssetPath($"{BuildTempFolder}/RadialSwapAssets_{Guid.NewGuid():N}.asset");
                    AssetDatabase.CreateAsset(obj, fallbackAssetPath);
                    s_buildTempPaths.Add(fallbackAssetPath);
                    container = obj;
                    dirty = true;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            if (dirty)
            {
                if (workingCtrl != null) EditorUtility.SetDirty(workingCtrl);
                if (container != null) EditorUtility.SetDirty(container);
                AssetDatabase.SaveAssets();
            }
        }

        private static void DeactivateAllDissolveVfxObjects(GameObject avatarRoot)
        {
            if (avatarRoot == null) return;
            foreach (Transform ch in avatarRoot.transform)
            {
                if (ch == null) continue;
                bool isDissolveVfx =
                    ch.name.StartsWith("DissolveVFX", StringComparison.OrdinalIgnoreCase) ||
                    ch.name.StartsWith("FuwakieRadialVfx_", StringComparison.OrdinalIgnoreCase);
                if (!isDissolveVfx) continue;

                foreach (var ps in ch.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps == null) continue;
                    var em = ps.emission;
                    if (em.enabled) em.enabled = false;
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                if (ch.gameObject.activeSelf)
                    ch.gameObject.SetActive(false);
            }
        }

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (avatarGameObject == null) return true;
            DeactivateAllDissolveVfxObjects(avatarGameObject);
            bool isRealBuild = !EditorApplication.isPlayingOrWillChangePlaymode;
            if (isRealBuild)
                CleanupBuildTempAssets();

            try
            {
                var refBySlot = new Dictionary<string, (Renderer r, Material refMat)>(StringComparer.Ordinal);
                var multiMaterialPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var r in avatarGameObject.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    string relPath = AnimationUtility.CalculateTransformPath(r.transform, avatarGameObject.transform);
                    if (r.sharedMaterials.Length > 1)
                        multiMaterialPaths.Add(relPath);
                    for (int i = 0; i < r.sharedMaterials.Length; i++)
                    {
                        var m = r.sharedMaterials[i];
                        if (m != null &&
                            (m.name.EndsWith("_RadialLiteDissolve", StringComparison.Ordinal) ||
                             m.name.EndsWith("_RLD", StringComparison.Ordinal)))
                        {
                            if (!VrcRadialDissolveBridge.IsPoiyomiLockedMaterial(m) &&
                                VrcRadialDissolveBridge.HasRenamedAnimatedProperties(m))
                            {
                                VrcRadialDissolveBridge.SyncRenamedUdimDiscardValuesToBase(m, m);
                            }
                            refBySlot[$"{relPath}|{i}"] = (r, m);
                        }
                    }
                }

                // Находим объединённый FX-контроллер на VRCAvatarDescriptor
                Component desc = null;
                foreach (var c in avatarGameObject.GetComponents<Component>())
                {
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") { desc = c; break; }
                }
                if (desc == null) return true;

                var soDesc = new SerializedObject(desc);
                var layersProp = soDesc.FindProperty("baseAnimationLayers");
                if (layersProp == null || !layersProp.isArray) return true;

                var matCache = new Dictionary<string, Material>(StringComparer.Ordinal);
                var renamedPropsCache = new Dictionary<int, List<string>>();
                int totalInjectedCount = 0;
                int totalPreservedRenamedCount = 0;
                int totalReorderedControllers = 0;

                for (int i = 0; i < layersProp.arraySize; i++)
                {
                    var elem = layersProp.GetArrayElementAtIndex(i);
                    int lType = elem.FindPropertyRelative("type")?.intValue ?? -1;
                    if (lType != 5) continue; // FX layer
                    var origCtrl = elem.FindPropertyRelative("animatorController")?.objectReferenceValue as AnimatorController;
                    if (origCtrl == null || origCtrl.layers == null) continue;

                    bool needsBsReorder = NeedsStudioBlendShapePriorityReorder(origCtrl.layers);

                    var clipCache = new Dictionary<AnimationClip, AnimationClip>();
                    var fxSwappedSlots = new HashSet<string>(StringComparer.Ordinal);
                    var renamedAnimatedDissolveSlots = new Dictionary<string, Material>(StringComparer.Ordinal);
                    int injectedCount = 0;
                    int preservedRenamedCount = 0;

                    if (refBySlot.Count > 0)
                    {
                        var animatedFloatPropsByPath = CollectAnimatedMaterialFloatPropsByPath(origCtrl);

                        foreach (var layer in origCtrl.layers)
                        {
                            if (layer?.stateMachine == null) continue;
                            InjectStateMachineSwaps(
                                layer.stateMachine,
                                refBySlot,
                                multiMaterialPaths,
                                animatedFloatPropsByPath,
                                renamedPropsCache,
                                matCache,
                                clipCache,
                                fxSwappedSlots,
                                renamedAnimatedDissolveSlots,
                                ref injectedCount,
                                ref preservedRenamedCount);
                        }

                        if (fxSwappedSlots.Count > 0 || renamedAnimatedDissolveSlots.Count > 0)
                        {
                            foreach (var layer in origCtrl.layers)
                            {
                                if (layer?.stateMachine == null) continue;
                                PatchLiteDissolveStateMachineClips(
                                    layer.stateMachine,
                                    avatarGameObject,
                                    fxSwappedSlots,
                                    renamedAnimatedDissolveSlots,
                                    clipCache);
                            }
                        }
                    }

                    bool hasAnyClipReplacement = refBySlot.Count > 0 && clipCache.Any(kv => kv.Key != null && kv.Value != null && kv.Key != kv.Value);
                    if (!hasAnyClipReplacement && !needsBsReorder)
                        continue;

                    AnimatorController workingCtrl = PrepareWritableController(origCtrl, soDesc, elem, desc, isRealBuild, out UnityEngine.Object subAssetContainer);
                    if (workingCtrl == null)
                        continue;

                    if (hasAnyClipReplacement)
                    {
                        if (isRealBuild)
                        {
                            var toPersist = new List<UnityEngine.Object>();
                            toPersist.AddRange(matCache.Values);
                            foreach (var kv in clipCache)
                            {
                                if (kv.Key != null && kv.Value != null && kv.Key != kv.Value)
                                    toPersist.Add(kv.Value);
                            }
                            PersistBuildSubAssets(toPersist, workingCtrl, ref subAssetContainer);
                        }

                        ReplaceClipsInController(workingCtrl, clipCache, isRealBuild);
                    }

                    if (needsBsReorder && ReorderStudioBlendShapeLayers(workingCtrl))
                        totalReorderedControllers++;

                    if (isRealBuild)
                    {
                        EditorUtility.SetDirty(workingCtrl);
                        AssetDatabase.SaveAssets();
                    }

                    totalInjectedCount += injectedCount;
                    totalPreservedRenamedCount += preservedRenamedCount;
                }

                if (totalInjectedCount > 0 || totalPreservedRenamedCount > 0)
                    RadialLoc.Log(
                        $"Non-destructively injected Lite Dissolve into {totalInjectedCount} native FX Material Swap(s) (preserved {totalPreservedRenamedCount} Animated-Renamed slot(s)).",
                        $"Неразрушающе встроен Lite Dissolve в {totalInjectedCount} родных Material Swap в FX (защищено слотов Animated-Renamed: {totalPreservedRenamedCount}).",
                        $"ネイティブ FX のマテリアル切替 {totalInjectedCount} 件に Lite ディゾルブを注入しました（Animated-Renamed 保護: {totalPreservedRenamedCount} 件）。");

                if (totalReorderedControllers > 0)
                    RadialLoc.Log(
                        $"Prioritized Studio BlendShape/Override layers after outfit/VRCFury FX layers on {totalReorderedControllers} controller(s).",
                        $"Поднят приоритет BlendShape/Override-слоёв Studio поверх слоёв одежды/VRCFury в {totalReorderedControllers} FX-контроллере(ах).",
                        $"Studio の BlendShape / Override レイヤーを衣装・VRCFury FX レイヤーより後に配置しました（{totalReorderedControllers} 件）。");
            }
            catch (Exception ex)
            {
                RadialLoc.LogWarning(
                    $"Lite Dissolve preprocess note: {ex.Message}",
                    $"Примечание предобработки Lite Dissolve: {ex.Message}",
                    $"Lite ディゾルブ前処理の注記: {ex.Message}");
            }
            return true;
        }

        private static bool IsStudioBlendShapePriorityLayer(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return false;
            return layerName.StartsWith("RadialBS_", StringComparison.Ordinal) ||
                   layerName.StartsWith("RadialToggle_RadialBS_", StringComparison.Ordinal) ||
                   layerName.StartsWith("RadialEdit_", StringComparison.Ordinal) ||
                   layerName.StartsWith("RadialEditHide_", StringComparison.Ordinal);
        }

        private static bool IsFullAvatarDissolveLayer(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return false;
            return string.Equals(layerName, "AvatarDissolve", StringComparison.Ordinal) ||
                   string.Equals(layerName, "PoiDissolve", StringComparison.Ordinal) ||
                   layerName.StartsWith("Dissolve_", StringComparison.Ordinal) ||
                   layerName.StartsWith("PoiDissolve_", StringComparison.Ordinal) ||
                   layerName.StartsWith("PBTrigger_", StringComparison.Ordinal) ||
                   layerName.StartsWith("AvatarDissolve_", StringComparison.Ordinal);
        }

        private static List<AnimatorControllerLayer> BuildReorderedStudioLayers(AnimatorControllerLayer[] layers)
        {
            if (layers == null || layers.Length <= 1) return null;

            var regular = new List<AnimatorControllerLayer>(layers.Length);
            var studioBs = new List<AnimatorControllerLayer>();
            var fullDissolve = new List<AnimatorControllerLayer>();

            // Layer 0 (Base Layer) всегда остаётся первым
            regular.Add(layers[0]);
            for (int i = 1; i < layers.Length; i++)
            {
                var l = layers[i];
                string n = l != null ? l.name : string.Empty;
                if (IsStudioBlendShapePriorityLayer(n))
                    studioBs.Add(l);
                else if (IsFullAvatarDissolveLayer(n))
                    fullDissolve.Add(l);
                else
                    regular.Add(l);
            }

            if (studioBs.Count == 0) return null;

            var result = new List<AnimatorControllerLayer>(layers.Length);
            result.AddRange(regular);
            result.AddRange(studioBs);
            result.AddRange(fullDissolve);
            return result;
        }

        private static bool NeedsStudioBlendShapePriorityReorder(AnimatorControllerLayer[] layers)
        {
            var desired = BuildReorderedStudioLayers(layers);
            if (desired == null || desired.Count != layers.Length) return false;
            for (int i = 0; i < layers.Length; i++)
            {
                if (!ReferenceEquals(desired[i], layers[i]))
                    return true;
            }
            return false;
        }

        private static bool ReorderStudioBlendShapeLayers(AnimatorController ctrl)
        {
            if (ctrl == null || ctrl.layers == null || ctrl.layers.Length <= 1) return false;
            var desired = BuildReorderedStudioLayers(ctrl.layers);
            if (desired == null || desired.Count != ctrl.layers.Length) return false;

            bool changed = false;
            for (int i = 0; i < ctrl.layers.Length; i++)
            {
                if (!ReferenceEquals(desired[i], ctrl.layers[i])) { changed = true; break; }
            }
            if (!changed) return false;

            ctrl.layers = desired.ToArray();
            return true;
        }

        private static void ReplaceClipsInController(
            AnimatorController ctrl,
            Dictionary<AnimationClip, AnimationClip> map,
            bool isRealBuild)
        {
            if (ctrl == null || ctrl.layers == null || map == null || map.Count == 0) return;
            var btCache = new Dictionary<BlendTree, BlendTree>();
            foreach (var layer in ctrl.layers)
            {
                if (layer?.stateMachine != null)
                    ReplaceClipsInStateMachine(layer.stateMachine, map, isRealBuild, btCache);
            }
        }

        private static void ReplaceClipsInStateMachine(
            AnimatorStateMachine sm,
            Dictionary<AnimationClip, AnimationClip> map,
            bool isRealBuild,
            Dictionary<BlendTree, BlendTree> btCache)
        {
            if (sm == null) return;
            if (sm.states != null)
            {
                foreach (var childState in sm.states)
                {
                    var st = childState.state;
                    if (st == null || st.motion == null) continue;
                    st.motion = ReplaceMotionRecursive(st.motion, map, isRealBuild, btCache);
                }
            }
            if (sm.stateMachines != null)
            {
                foreach (var sub in sm.stateMachines)
                {
                    if (sub.stateMachine != null)
                        ReplaceClipsInStateMachine(sub.stateMachine, map, isRealBuild, btCache);
                }
            }
        }

        private static Motion ReplaceMotionRecursive(
            Motion motion,
            Dictionary<AnimationClip, AnimationClip> map,
            bool isRealBuild,
            Dictionary<BlendTree, BlendTree> btCache)
        {
            if (motion is AnimationClip ac)
                return map.TryGetValue(ac, out var rep) && rep != null ? rep : ac;

            if (motion is BlendTree bt && bt.children != null)
            {
                var origChildren = bt.children;
                bool anyChildChanged = false;
                var newChildren = new ChildMotion[origChildren.Length];
                for (int i = 0; i < origChildren.Length; i++)
                {
                    newChildren[i] = origChildren[i];
                    var repMotion = ReplaceMotionRecursive(origChildren[i].motion, map, isRealBuild, btCache);
                    if (repMotion != origChildren[i].motion)
                    {
                        newChildren[i].motion = repMotion;
                        anyChildChanged = true;
                    }
                }
                if (!anyChildChanged) return bt;

                BlendTree targetBt = bt;
                if (!isRealBuild && AssetDatabase.Contains(bt))
                {
                    if (!btCache.TryGetValue(bt, out targetBt) || targetBt == null)
                    {
                        targetBt = UnityEngine.Object.Instantiate(bt);
                        targetBt.name = bt.name + "_RadialLiteSwap";
                        btCache[bt] = targetBt;
                    }
                }
                targetBt.children = newChildren;
                return targetBt;
            }

            return motion;
        }

        private static Dictionary<string, HashSet<string>> CollectAnimatedMaterialFloatPropsByPath(AnimatorController fxCtrl)
        {
            var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (fxCtrl == null) return result;
            foreach (var clip in fxCtrl.animationClips.Distinct())
            {
                if (clip == null) continue;
                if (clip.name.IndexOf("Dissolve", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var bindings = AnimationUtility.GetCurveBindings(clip);
                if (bindings == null) continue;
                foreach (var b in bindings)
                {
                    if (string.IsNullOrEmpty(b.path) || string.IsNullOrEmpty(b.propertyName)) continue;
                    if (!b.propertyName.StartsWith("material.", StringComparison.Ordinal)) continue;
                    string prop = b.propertyName.Substring("material.".Length);
                    int dot = prop.IndexOf('.');
                    if (dot > 0) prop = prop.Substring(0, dot);
                    if (!result.TryGetValue(b.path, out var set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        result[b.path] = set;
                    }
                    set.Add(prop);
                }
            }
            return result;
        }

        private static bool HasRenamedAnimatedPropConflict(
            Material foreignMat,
            string rendererPath,
            Dictionary<string, HashSet<string>> animatedPropsByPath,
            Dictionary<int, List<string>> renamedCache)
        {
            if (foreignMat == null || string.IsNullOrEmpty(rendererPath) || animatedPropsByPath == null) return false;
            if (!animatedPropsByPath.TryGetValue(rendererPath, out var animProps) || animProps == null || animProps.Count == 0)
                return false;

            int id = foreignMat.GetInstanceID();
            if (!renamedCache.TryGetValue(id, out var renamedProps))
            {
                renamedProps = VrcRadialDissolveBridge.GetRenamedAnimatedProperties(foreignMat);
                renamedCache[id] = renamedProps;
            }
            if (renamedProps == null || renamedProps.Count == 0) return false;

            foreach (var baseProp in renamedProps)
            {
                string renamedPrefix = baseProp + "_";
                foreach (var ap in animProps)
                {
                    if (ap.StartsWith(renamedPrefix, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        private static void InjectStateMachineSwaps(
            AnimatorStateMachine sm,
            Dictionary<string, (Renderer r, Material refMat)> refBySlot,
            HashSet<string> multiMaterialPaths,
            Dictionary<string, HashSet<string>> animatedFloatPropsByPath,
            Dictionary<int, List<string>> renamedPropsCache,
            Dictionary<string, Material> matCache,
            Dictionary<AnimationClip, AnimationClip> clipCache,
            HashSet<string> fxSwappedSlots,
            Dictionary<string, Material> renamedAnimatedDissolveSlots,
            ref int injectedCount,
            ref int preservedRenamedCount)
        {
            if (sm == null) return;
            if (sm.states != null)
            {
                foreach (var cs in sm.states)
                {
                    if (cs.state == null || cs.state.motion == null) continue;
                    ProcessMotion(
                        cs.state.motion,
                        refBySlot,
                        multiMaterialPaths,
                        animatedFloatPropsByPath,
                        renamedPropsCache,
                        matCache,
                        clipCache,
                        fxSwappedSlots,
                        renamedAnimatedDissolveSlots,
                        ref injectedCount,
                        ref preservedRenamedCount);
                }
            }
            if (sm.stateMachines != null)
            {
                foreach (var sub in sm.stateMachines)
                    InjectStateMachineSwaps(
                        sub.stateMachine,
                        refBySlot,
                        multiMaterialPaths,
                        animatedFloatPropsByPath,
                        renamedPropsCache,
                        matCache,
                        clipCache,
                        fxSwappedSlots,
                        renamedAnimatedDissolveSlots,
                        ref injectedCount,
                        ref preservedRenamedCount);
            }
        }

        private static Motion ProcessMotion(
            Motion motion,
            Dictionary<string, (Renderer r, Material refMat)> refBySlot,
            HashSet<string> multiMaterialPaths,
            Dictionary<string, HashSet<string>> animatedFloatPropsByPath,
            Dictionary<int, List<string>> renamedPropsCache,
            Dictionary<string, Material> matCache,
            Dictionary<AnimationClip, AnimationClip> clipCache,
            HashSet<string> fxSwappedSlots,
            Dictionary<string, Material> renamedAnimatedDissolveSlots,
            ref int injectedCount,
            ref int preservedRenamedCount)
        {
            if (motion is AnimationClip clip)
            {
                if (clip.name.IndexOf("Dissolve", StringComparison.OrdinalIgnoreCase) >= 0) return clip;
                if (clipCache.TryGetValue(clip, out var cached)) return cached;

                var bindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                bool needsClone = false;
                foreach (var b in bindings)
                {
                    if (string.IsNullOrEmpty(b.propertyName) || !b.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    int idx = ParseMaterialSlotIndex(b.propertyName);
                    if (idx < 0) continue;
                    if (refBySlot.ContainsKey($"{b.path}|{idx}")) { needsClone = true; break; }
                }

                if (!needsClone)
                {
                    clipCache[clip] = clip;
                    return clip;
                }

                var clonedClip = UnityEngine.Object.Instantiate(clip);
                clonedClip.name = clip.name + "_RadialLiteSwap";

                foreach (var b in bindings)
                {
                    if (string.IsNullOrEmpty(b.propertyName) || !b.propertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    int idx = ParseMaterialSlotIndex(b.propertyName);
                    if (idx < 0) continue;
                    string slotKey = $"{b.path}|{idx}";
                    if (!refBySlot.TryGetValue(slotKey, out var refInfo)) continue;

                    var keys = AnimationUtility.GetObjectReferenceCurve(clonedClip, b);
                    if (keys == null || keys.Length == 0) continue;

                    bool modifiedKeys = false;
                    for (int k = 0; k < keys.Length; k++)
                    {
                        var swapMat = keys[k].value as Material;
                        if (swapMat == null ||
                            swapMat.name.EndsWith("_RadialLiteDissolve", StringComparison.Ordinal) ||
                            swapMat.name.EndsWith("_RLD", StringComparison.Ordinal) ||
                            swapMat.name.EndsWith("_CutoutAnim", StringComparison.Ordinal))
                            continue;

                        string sn = swapMat.shader != null ? swapMat.shader.name.ToLowerInvariant() : string.Empty;
                        bool swapIsPoi = !sn.Contains("liltoon") && !sn.Contains("_lil/") &&
                                         (sn.Contains("poiyomi") || swapMat.HasProperty("_DissolveAlpha") || swapMat.HasProperty("_ShaderOptimizerEnabled"));

                        if (swapIsPoi &&
                            multiMaterialPaths.Contains(b.path) &&
                            HasRenamedAnimatedPropConflict(swapMat, b.path, animatedFloatPropsByPath, renamedPropsCache))
                        {
                            fxSwappedSlots.Add(slotKey);
                            if (refInfo.refMat != null &&
                                refInfo.refMat.HasProperty("_DissolveAlpha") &&
                                !renamedAnimatedDissolveSlots.ContainsKey(slotKey))
                            {
                                renamedAnimatedDissolveSlots[slotKey] = refInfo.refMat;
                            }
                            preservedRenamedCount++;
                            continue;
                        }

                        string cacheKey = $"{swapMat.GetInstanceID()}|{refInfo.refMat.GetInstanceID()}";
                        if (!matCache.TryGetValue(cacheKey, out var injectedMat))
                        {
                            injectedMat = CloneAndInjectDissolveSettings(swapMat, refInfo.refMat);
                            matCache[cacheKey] = injectedMat;
                            injectedCount++;
                        }
                        fxSwappedSlots.Add(slotKey);
                        keys[k].value = injectedMat;
                        modifiedKeys = true;
                    }

                    if (modifiedKeys)
                        AnimationUtility.SetObjectReferenceCurve(clonedClip, b, keys);
                }

                clipCache[clip] = clonedClip;
                return clonedClip;
            }
            else if (motion is BlendTree bt && bt.children != null)
            {
                var ch = bt.children;
                for (int i = 0; i < ch.Length; i++)
                {
                    ProcessMotion(
                        ch[i].motion,
                        refBySlot,
                        multiMaterialPaths,
                        animatedFloatPropsByPath,
                        renamedPropsCache,
                        matCache,
                        clipCache,
                        fxSwappedSlots,
                        renamedAnimatedDissolveSlots,
                        ref injectedCount,
                        ref preservedRenamedCount);
                }
            }
            return motion;
        }

        private static void PatchLiteDissolveStateMachineClips(
            AnimatorStateMachine sm,
            GameObject avatarRoot,
            HashSet<string> fxSwappedSlots,
            Dictionary<string, Material> renamedAnimatedDissolveSlots,
            Dictionary<AnimationClip, AnimationClip> clipCache)
        {
            if (sm == null) return;
            if (sm.states != null)
            {
                foreach (var cs in sm.states)
                {
                    if (cs.state == null || cs.state.motion == null) continue;
                    PatchLiteDissolveMotion(
                        cs.state.motion,
                        avatarRoot,
                        fxSwappedSlots,
                        renamedAnimatedDissolveSlots,
                        clipCache);
                }
            }
            if (sm.stateMachines != null)
            {
                foreach (var sub in sm.stateMachines)
                    PatchLiteDissolveStateMachineClips(
                        sub.stateMachine,
                        avatarRoot,
                        fxSwappedSlots,
                        renamedAnimatedDissolveSlots,
                        clipCache);
            }
        }

        private static Motion PatchLiteDissolveMotion(
            Motion motion,
            GameObject avatarRoot,
            HashSet<string> fxSwappedSlots,
            Dictionary<string, Material> renamedAnimatedDissolveSlots,
            Dictionary<AnimationClip, AnimationClip> clipCache)
        {
            if (motion is AnimationClip clip)
            {
                if (clip.name.IndexOf("Dissolve", StringComparison.OrdinalIgnoreCase) < 0)
                    return clip;
                if (clipCache.TryGetValue(clip, out var cached))
                    return cached;

                bool isTransitionClip =
                    clip.name.IndexOf("DissolveON", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clip.name.IndexOf("DissolveOFF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clip.name.IndexOf("Forward", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clip.name.IndexOf("Reverse", StringComparison.OrdinalIgnoreCase) >= 0;

                var objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                List<EditorCurveBinding> toRemove = null;
                if (objBindings != null && fxSwappedSlots.Count > 0)
                {
                    foreach (var b in objBindings)
                    {
                        int matIdx = ParseMaterialSlotIndex(b.propertyName ?? string.Empty);
                        if (matIdx < 0) continue;
                        if (!fxSwappedSlots.Contains(b.path + "|" + matIdx)) continue;

                        if (isTransitionClip)
                        {
                            var curKeys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                            bool targetsInvisibleClip = curKeys != null && curKeys.Any(ck =>
                                ck.value is Material cm &&
                                cm.name.IndexOf("InvisibleClip", StringComparison.OrdinalIgnoreCase) >= 0);
                            if (targetsInvisibleClip) continue;
                        }
                        if (toRemove == null) toRemove = new List<EditorCurveBinding>();
                        toRemove.Add(b);
                    }
                }

                List<(string path, int matIdx, Material mat)> renamedSwaps = null;
                if (isTransitionClip && renamedAnimatedDissolveSlots.Count > 0)
                {
                    var clipDissolvePaths = new HashSet<string>(StringComparer.Ordinal);
                    var fbs = AnimationUtility.GetCurveBindings(clip);
                    if (fbs != null)
                    {
                        foreach (var fb in fbs)
                        {
                            if (!string.IsNullOrEmpty(fb.path) && fb.propertyName != null &&
                                fb.propertyName.IndexOf("_Dissolve", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                clipDissolvePaths.Add(fb.path);
                            }
                        }
                    }

                    foreach (var kv in renamedAnimatedDissolveSlots)
                    {
                        int sep = kv.Key.LastIndexOf('|');
                        if (sep <= 0 || sep >= kv.Key.Length - 1) continue;
                        string rPath = kv.Key.Substring(0, sep);
                        if (!clipDissolvePaths.Contains(rPath)) continue;
                        if (!int.TryParse(kv.Key.Substring(sep + 1), out int mIdx)) continue;
                        if (renamedSwaps == null) renamedSwaps = new List<(string, int, Material)>();
                        renamedSwaps.Add((rPath, mIdx, kv.Value));
                    }
                }

                if ((toRemove == null || toRemove.Count == 0) && (renamedSwaps == null || renamedSwaps.Count == 0))
                {
                    clipCache[clip] = clip;
                    return clip;
                }

                AnimationClip targetClip = AssetDatabase.Contains(clip) ? UnityEngine.Object.Instantiate(clip) : clip;
                if (targetClip != clip) targetClip.name = clip.name + "_LiteFxCompat";

                if (toRemove != null)
                {
                    foreach (var b in toRemove)
                        AnimationUtility.SetObjectReferenceCurve(targetClip, b, null);
                }

                if (renamedSwaps != null)
                {
                    float clipLen = Mathf.Max(0.05f, targetClip.length);
                    foreach (var sw in renamedSwaps)
                    {
                        Transform tr = avatarRoot.transform.Find(sw.path);
                        Renderer ren = tr != null ? tr.GetComponent<Renderer>() : null;
                        if (ren == null || sw.mat == null) continue;
                        var matBinding = EditorCurveBinding.PPtrCurve(sw.path, ren.GetType(), $"m_Materials.Array.data[{sw.matIdx}]");
                        var existingKeys = AnimationUtility.GetObjectReferenceCurve(targetClip, matBinding);
                        bool hasInvisibleClip = existingKeys != null && existingKeys.Any(ek =>
                            ek.value is Material em &&
                            em.name.IndexOf("InvisibleClip", StringComparison.OrdinalIgnoreCase) >= 0);
                        if (hasInvisibleClip) continue;

                        AnimationUtility.SetObjectReferenceCurve(targetClip, matBinding, new[]
                        {
                            new ObjectReferenceKeyframe { time = 0f, value = sw.mat },
                            new ObjectReferenceKeyframe { time = clipLen, value = sw.mat }
                        });
                    }
                }

                clipCache[clip] = targetClip;
                return targetClip;
            }
            else if (motion is BlendTree bt && bt.children != null)
            {
                var ch = bt.children;
                for (int i = 0; i < ch.Length; i++)
                {
                    PatchLiteDissolveMotion(
                        ch[i].motion,
                        avatarRoot,
                        fxSwappedSlots,
                        renamedAnimatedDissolveSlots,
                        clipCache);
                }
            }
            return motion;
        }

        private static int ParseMaterialSlotIndex(string propName)
        {
            int l = propName.IndexOf('[');
            int r = propName.IndexOf(']');
            if (l < 0 || r <= l + 1) return -1;
            return int.TryParse(propName.Substring(l + 1, r - l - 1), out int idx) ? idx : -1;
        }

        private static Material CloneAndInjectDissolveSettings(Material srcSwapMat, Material refDissolveMat)
        {
            Material readableRef = refDissolveMat;
            Material tempUnlockedRef = null;
            try
            {
                if (refDissolveMat != null && refDissolveMat.shader != null &&
                    (refDissolveMat.shader.name.StartsWith("Hidden/Locked/", StringComparison.OrdinalIgnoreCase) ||
                     refDissolveMat.shader.name.IndexOf("/Locked/", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    tempUnlockedRef = VrcRadialDissolveBridge.CreateStandaloneMaterialCopy(refDissolveMat, refDissolveMat.name + "_UnlockedTmp");
                    VrcRadialDissolveBridge.TryUnlockPoiyomiShader(tempUnlockedRef);
                    readableRef = tempUnlockedRef;
                }

                var clone = VrcRadialDissolveBridge.CreateStandaloneMaterialCopy(srcSwapMat, srcSwapMat.name + "_RadialLiteSwap");
                int origRenderQueue = srcSwapMat.renderQueue;
                string origRenderType = srcSwapMat.GetTag("RenderType", false);
                string sn = clone.shader != null ? clone.shader.name.ToLowerInvariant() : string.Empty;

                if (sn.Contains("liltoon") || sn.Contains("_lil/") || (clone.HasProperty("_DissolveParams") && clone.HasProperty("_DissolvePos")))
                {
                    if (readableRef != null && readableRef.shader != null &&
                        readableRef.shader.name.StartsWith("Hidden/Fuwakie/lilToonFur", StringComparison.OrdinalIgnoreCase))
                    {
                        clone.shader = readableRef.shader;
                    }
                    else if (clone.shader != null && (clone.shader.name == "lilToon" || clone.shader.name == "Hidden/lilToonOutline"))
                    {
                        bool outline = clone.shader.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0;
                        Shader cutout = Shader.Find(outline ? "Hidden/lilToonCutoutOutline" : "Hidden/lilToonCutout") ?? Shader.Find("Hidden/lilToonCutout");
                        if (cutout != null) clone.shader = cutout;
                    }
                    CopyVec(readableRef, clone, "_DissolveParams");
                    CopyVec(readableRef, clone, "_DissolvePos");
                    CopyCol(readableRef, clone, "_DissolveColor");
                    CopyFlt(readableRef, clone, "_DissolveNoiseStrength");
                    return clone;
                }

                // Poiyomi: разблокируем с сохранением версии 9.3/10.0, включаем Cutout (_AlphaForceOpaque=0 + _ALPHATEST_ON) и копируем только параметры Dissolve (сохраняя цвет и _AlphaMod!)
                if (VrcRadialDissolveBridge.HasRenamedAnimatedProperties(srcSwapMat))
                {
                    string origSuffix = VrcRadialDissolveBridge.GetRenamedPropertySuffix(srcSwapMat);
                    if (!string.IsNullOrEmpty(origSuffix))
                        clone.SetOverrideTag("thry_rename_suffix", origSuffix);
                }
                VrcRadialDissolveBridge.TryUnlockPoiyomiShader(clone);
                VrcRadialDissolveBridge.SyncRenamedUdimDiscardValuesToBase(clone, srcSwapMat);
                if (readableRef != null && readableRef.shader != null && clone.shader != null &&
                    readableRef.shader != clone.shader &&
                    readableRef.HasProperty("_DissolveP2PEdgeLength") &&
                    !clone.HasProperty("_DissolveP2PEdgeLength"))
                {
                    clone.shader = readableRef.shader;
                }
                if (origRenderQueue > 0) clone.renderQueue = origRenderQueue;
                if (!string.IsNullOrEmpty(origRenderType)) clone.SetOverrideTag("RenderType", origRenderType);

                bool wasOriginallyOpaque = clone.HasProperty("_Mode") && Mathf.RoundToInt(clone.GetFloat("_Mode")) == 0;
                bool wasOpaque = !clone.HasProperty("_Mode") || clone.GetFloat("_Mode") < 1.5f;
                if (wasOpaque)
                {
                    if (clone.HasProperty("_Mode")) clone.SetFloat("_Mode", 1f);
                    if (clone.HasProperty("_AlphaForceOpaque")) clone.SetFloat("_AlphaForceOpaque", 0f);
                    if (clone.HasProperty("_AlphaDitherBias")) clone.SetFloat("_AlphaDitherBias", 0f);
                    if (clone.HasProperty("_AlphaPremultiply")) clone.SetFloat("_AlphaPremultiply", 0f);
                    if (clone.HasProperty("_AlphaToCoverage")) clone.SetFloat("_AlphaToCoverage", 0f);
                    if (clone.HasProperty("_Cutoff"))
                    {
                        if (wasOriginallyOpaque) clone.SetFloat("_Cutoff", 0.01f);
                        else if (clone.GetFloat("_Cutoff") <= 0.01f) clone.SetFloat("_Cutoff", 0.5f);
                    }
                    if (clone.HasProperty("_SrcBlend")) clone.SetFloat("_SrcBlend", 1f);
                    if (clone.HasProperty("_DstBlend")) clone.SetFloat("_DstBlend", 0f);
                    if (clone.HasProperty("_SrcBlendAlpha")) clone.SetFloat("_SrcBlendAlpha", 1f);
                    if (clone.HasProperty("_DstBlendAlpha")) clone.SetFloat("_DstBlendAlpha", 1f);
                    if (clone.HasProperty("_BlendOp")) clone.SetFloat("_BlendOp", 0f);
                    if (clone.HasProperty("_BlendOpAlpha")) clone.SetFloat("_BlendOpAlpha", 4f);
                    if (clone.HasProperty("_AddSrcBlend")) clone.SetFloat("_AddSrcBlend", 1f);
                    if (clone.HasProperty("_AddDstBlend")) clone.SetFloat("_AddDstBlend", 1f);
                    if (clone.HasProperty("_AddSrcBlendAlpha")) clone.SetFloat("_AddSrcBlendAlpha", 0f);
                    if (clone.HasProperty("_AddDstBlendAlpha")) clone.SetFloat("_AddDstBlendAlpha", 1f);
                    if (clone.HasProperty("_ZWrite")) clone.SetFloat("_ZWrite", 1f);
                    if (clone.HasProperty("_ZTest")) clone.SetFloat("_ZTest", 4f);
                    if (clone.HasProperty("_OutlineSrcBlend")) clone.SetFloat("_OutlineSrcBlend", 1f);
                    if (clone.HasProperty("_OutlineDstBlend")) clone.SetFloat("_OutlineDstBlend", 0f);
                    if (clone.HasProperty("_OutlineSrcBlendAlpha")) clone.SetFloat("_OutlineSrcBlendAlpha", 1f);
                    if (clone.HasProperty("_OutlineDstBlendAlpha")) clone.SetFloat("_OutlineDstBlendAlpha", 1f);
                    if (clone.HasProperty("_OutlineBlendOp")) clone.SetFloat("_OutlineBlendOp", 0f);
                    if (clone.HasProperty("_OutlineBlendOpAlpha")) clone.SetFloat("_OutlineBlendOpAlpha", 4f);
                    clone.SetOverrideTag("RenderType", "TransparentCutout");
                    if (clone.renderQueue < 2450) clone.renderQueue = 2450;
                    clone.EnableKeyword("_ALPHATEST_ON");
                    clone.DisableKeyword("_ALPHABLEND_ON");
                    clone.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                }
                else if (clone.HasProperty("_AlphaForceOpaque"))
                {
                    clone.SetFloat("_AlphaForceOpaque", 0f);
                }

                string[] floatProps = {
                    "_EnableDissolve", "_DissolveEnabled", "m_start_dissolve", "_DissolveType", "_DissolveAlphaOnly", "_DissolveToAlpha",
                    "_DissolveP2PWorldLocal", "_DissolvePointToPointSpace", "_DissolveP2PSpace", "_DissolveP2PMode",
                    "_DissolveP2PEdgeLength", "_DissolveP2PClamp",
                    "_DissolveEdgeEnabled", "_DissolveEdgeWidth", "_DissolveEdgeEmission", "_DissolveEdgeHardness",
                    "_DissolveEdgeGradientEnabled", "_DissolveUseEdgeGradient", "_DissolveEdgeHueShiftEnabled",
                    "_DissolveEdgeBorder1", "_DissolveEdgeBorder2", "_DissolveEdgeBlur1", "_DissolveEdgeBlur2",
                    "_DissolveSoftness", "_DissolveAlpha", "_DissolveMaskInvert", "_DissolveUseVertexColors",
                    "_DissolveDetailNoiseEnabled", "_DissolveNoiseEnabled", "_DissolveDetailNoiseMode",
                    "_DissolveDetailStrength", "_DissolveNoiseStrength",
                    "_DissolveVertexHeightEnabled", "_DissolveVertexHeight", "_DissolveVertexHeightOffset",
                    "_DissolveWaveMode", "_UVTileDissolveEnabled"
                };
                foreach (var fp in floatProps) CopyFlt(readableRef, clone, fp);

                if (!string.IsNullOrEmpty(VrcRadialDissolveBridge.ResolvePoiyomiScalarProp(readableRef, new[] { "_DissolveEdgeGradient" })) &&
                    !string.IsNullOrEmpty(VrcRadialDissolveBridge.ResolvePoiyomiScalarProp(clone, new[] { "_DissolveEdgeGradient" })))
                {
                    CopyFlt(readableRef, clone, "_DissolveEdgeGradient");
                }

                if (clone.HasProperty("_ContinuousDissolveEnabled")) clone.SetFloat("_ContinuousDissolveEnabled", 0f);
                if (clone.HasProperty("_ContinuousDissolveSpeed")) clone.SetFloat("_ContinuousDissolveSpeed", 0f);
                if (clone.HasProperty("_ContinuousDissolve")) clone.SetFloat("_ContinuousDissolve", 0f);
                if (clone.HasProperty("_ShaderOptimizerEnabled")) clone.SetFloat("_ShaderOptimizerEnabled", 0f);

                string[] vecProps = {
                    "_DissolveP2PStartPoint", "_DissolveP2PEndPoint",
                    "_DissolveStartPoint", "_DissolveEndPoint",
                    "_DissolvePointToPointStartPoint", "_DissolvePointToPointEndPoint",
                    "_DissolveAlphaOnlyRamp", "_DissolveDotNoiseScale", "_DissolveDotNoiseSpeed"
                };
                foreach (var vp in vecProps) CopyVec(readableRef, clone, vp);

                string[] colProps = {
                    "_DissolveEdgeColor", "_DissolveEdgeColor1", "_DissolveEdgeColor2", "_DissolveEdgeColor3",
                    "_DissolveTextureColor", "_DissolveToColor"
                };
                foreach (var cp in colProps) CopyCol(readableRef, clone, cp);

                if (readableRef != null && readableRef.HasProperty("_DissolveDetailNoise") && clone.HasProperty("_DissolveDetailNoise"))
                {
                    clone.SetTexture("_DissolveDetailNoise", readableRef.GetTexture("_DissolveDetailNoise"));
                    clone.SetTextureScale("_DissolveDetailNoise", readableRef.GetTextureScale("_DissolveDetailNoise"));
                    clone.SetTextureOffset("_DissolveDetailNoise", readableRef.GetTextureOffset("_DissolveDetailNoise"));
                }
                if (readableRef != null && readableRef.HasProperty("_DissolveNoiseTexture") && clone.HasProperty("_DissolveNoiseTexture"))
                {
                    clone.SetTexture("_DissolveNoiseTexture", readableRef.GetTexture("_DissolveNoiseTexture"));
                    clone.SetTextureScale("_DissolveNoiseTexture", readableRef.GetTextureScale("_DissolveNoiseTexture"));
                    clone.SetTextureOffset("_DissolveNoiseTexture", readableRef.GetTextureOffset("_DissolveNoiseTexture"));
                }
                else if (clone.HasProperty("_DissolveTexture"))
                {
                    clone.SetTexture("_DissolveTexture", null);
                }
                if (clone.HasProperty("_DissolveGradient")) clone.SetTexture("_DissolveGradient", null);
                if (clone.HasProperty("_DissolveMask")) clone.SetTexture("_DissolveMask", null);
                clone.EnableKeyword("DISTORT");
                clone.EnableKeyword("POI_DISSOLVE");
                clone.EnableKeyword("_DISSOLVE_ON");
                string startProp = VrcRadialDissolveBridge.ResolvePoiyomiStartPointProp(clone);
                string endProp = VrcRadialDissolveBridge.ResolvePoiyomiEndPointProp(clone);
                VrcRadialDissolveBridge.MarkPoiyomiLiteDissolvePropertiesAnimated(clone, startProp, endProp);
                return clone;
            }
            finally
            {
                if (tempUnlockedRef != null)
                    UnityEngine.Object.DestroyImmediate(tempUnlockedRef);
            }
        }

        private static void CopyFlt(Material from, Material to, string prop)
        {
            if (from != null && to != null && from.HasProperty(prop) && to.HasProperty(prop))
                to.SetFloat(prop, from.GetFloat(prop));
        }

        private static void CopyVec(Material from, Material to, string prop)
        {
            if (from != null && to != null && from.HasProperty(prop) && to.HasProperty(prop))
                to.SetVector(prop, from.GetVector(prop));
        }

        private static void CopyCol(Material from, Material to, string prop)
        {
            if (from != null && to != null && from.HasProperty(prop) && to.HasProperty(prop))
                to.SetColor(prop, from.GetColor(prop));
        }
    }

    public class VrcRadialLiteDissolvePostprocessHook : VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPostprocessAvatarCallback
    {
        public int callbackOrder => 2050;

        public void OnPostprocessAvatar()
        {
            VrcRadialLiteDissolvePreprocessHook.CleanupBuildTempAssets();
        }
    }
}
#endif
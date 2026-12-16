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
        // ==========================================================================================
        // ВАРИАНТЫ МАТЕРИАЛОВ / РАСЦВЕТОК (КРУГЛЯШОК RADIAL PUPPET НА ОСНОВЕ ОДНОГО БАЗОВОГО ОБЪЕКТА)
        // ==========================================================================================
        private struct RendererMatchInfo
        {
            public GameObject rootObj;
            public Renderer renderer;
            public string avatarRelPath;
            public string localRelPath;
            public string goName;
            public bool isSkinned;
            public Mesh sharedMesh;
            public string meshName;
            public int vertexCount;
            public int subMeshCount;
            public int slotCount;
            public Material[] materials;
        }

        private static bool IsCleanMaterialAsset(Material m)
        {
            if (m == null) return true;
            string n = m.name;
            if (n.EndsWith("_RadialLiteDissolve", StringComparison.Ordinal) ||
                n.EndsWith("_CutoutAnim", StringComparison.Ordinal) ||
                n == "LiteInvisibleClip")
                return false;
            return true;
        }

        private static string StripGeneratedMaterialSuffixes(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string s = name.Trim();
            bool stripped;
            do
            {
                stripped = false;
                if (s.EndsWith("_CutoutAnim", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - "_CutoutAnim".Length); stripped = true; }
                else if (s.EndsWith("_RadialLiteDissolve", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - "_RadialLiteDissolve".Length); stripped = true; }
                else if (s.EndsWith("_PoiDissolve", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - "_PoiDissolve".Length); stripped = true; }
                else if (s.EndsWith("_LilDissolve", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - "_LilDissolve".Length); stripped = true; }
                else if (s.EndsWith("_RadialLiteSwap", StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - "_RadialLiteSwap".Length); stripped = true; }
            } while (stripped);
            return s;
        }

        private static Texture GetMaterialPrimaryTexture(Material m)
        {
            if (m == null) return null;
            if (m.HasProperty("_MainTex"))
            {
                var t = m.GetTexture("_MainTex");
                if (t != null) return t;
            }
            if (m.HasProperty("_BaseMap"))
            {
                var t = m.GetTexture("_BaseMap");
                if (t != null) return t;
            }
            if (m.HasProperty("_BaseColorMap"))
            {
                var t = m.GetTexture("_BaseColorMap");
                if (t != null) return t;
            }
            return null;
        }

        private static bool AreMaterialsEquivalentForVariant(Material a, Material b, string rendererName = null, int slotIndex = -1)
        {
            if (a == b) return true;
            if (a == null || b == null) return false;

            string guidA = GetAssetGuid(a);
            string guidB = GetAssetGuid(b);
            if (!string.IsNullOrEmpty(guidA) && string.Equals(guidA, guidB, StringComparison.OrdinalIgnoreCase))
                return true;

            bool aGen = !IsCleanMaterialAsset(a);
            bool bGen = !IsCleanMaterialAsset(b);
            if (!aGen && !bGen) return false;

            string StripClonePrefix(string rawName)
            {
                string s = StripGeneratedMaterialSuffixes(rawName);
                if (!string.IsNullOrEmpty(rendererName) && slotIndex >= 0)
                {
                    string prefix = $"{RadialRichTextUtility.SanitizeFileName(rendererName)}_{slotIndex}_";
                    if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        s = s.Substring(prefix.Length);
                }
                return s;
            }

            string cleanA = StripClonePrefix(a.name);
            string cleanB = StripClonePrefix(b.name);
            string sanA = RadialRichTextUtility.SanitizeFileName(cleanA);
            string sanB = RadialRichTextUtility.SanitizeFileName(cleanB);

            bool namesMatch = string.Equals(cleanA, cleanB, StringComparison.OrdinalIgnoreCase)
                           || (!string.IsNullOrEmpty(sanA) && string.Equals(sanA, sanB, StringComparison.OrdinalIgnoreCase));
            if (!namesMatch) return false;

            Texture texA = GetMaterialPrimaryTexture(a);
            Texture texB = GetMaterialPrimaryTexture(b);
            if (texA != null && texB != null && texA != texB)
                return false;

            return true;
        }

        private static Mesh GetRendererSharedMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer mr)
            {
                var mf = mr.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        private static string GetRelativeTransformPathSafe(Transform target, Transform root)
        {
            if (target == null || root == null) return string.Empty;
            if (target == root) return string.Empty;
            return AnimationUtility.CalculateTransformPath(target, root);
        }

        private static List<RendererMatchInfo> CollectRendererInfosForRoots(GameObject avatarRoot, IEnumerable<GameObject> roots)
        {
            var list = new List<RendererMatchInfo>();
            if (roots == null) return list;

            var seenRenderers = new HashSet<Renderer>();
            foreach (var root in roots)
            {
                if (root == null) continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !seenRenderers.Add(r)) continue;
                    if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;

                    Mesh m = GetRendererSharedMesh(r);
                    var mats = r.sharedMaterials ?? Array.Empty<Material>();
                    list.Add(new RendererMatchInfo
                    {
                        rootObj = root,
                        renderer = r,
                        avatarRelPath = avatarRoot != null ? GetRelativeTransformPathSafe(r.transform, avatarRoot.transform) : string.Empty,
                        localRelPath = GetRelativeTransformPathSafe(r.transform, root.transform),
                        goName = r.gameObject.name,
                        isSkinned = r is SkinnedMeshRenderer,
                        sharedMesh = m,
                        meshName = m != null ? m.name : string.Empty,
                        vertexCount = m != null ? m.vertexCount : -1,
                        subMeshCount = m != null ? m.subMeshCount : mats.Length,
                        slotCount = mats.Length,
                        materials = mats
                    });
                }
            }
            return list;
        }

        internal static Material ResolveValidMaterial(Material candidate, string guid, bool ignoreCandidate = false)
        {
            if (!ignoreCandidate && candidate != null)
            {
                int id = candidate.GetInstanceID();
                if (id != 0 && EditorUtility.InstanceIDToObject(id) is Material liveMat && liveMat != null)
                    return liveMat;
            }
            if (!string.IsNullOrEmpty(guid))
            {
                var loaded = LoadAssetByGuid<Material>(guid);
                if (loaded != null) return loaded;
            }
            return null;
        }

        public static void CaptureBaseMaterialSnapshot(GameObject avatarRoot, RadialMenuNode node, bool forceRefresh = false)
        {
            if (avatarRoot == null || node == null || node.targetObjects == null) return;
            if (node.baseMaterialSnapshot == null)
                node.baseMaterialSnapshot = new List<RadialMaterialSlotEntry>();

            var validRoots = node.targetObjects
                .Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform))
                .Distinct()
                .ToList();
            if (validRoots.Count == 0) return;

            var infos = CollectRendererInfosForRoots(avatarRoot, validRoots);
            if (infos.Count == 0) return;

            var existingByKey = new Dictionary<string, RadialMaterialSlotEntry>(StringComparer.Ordinal);
            if (!forceRefresh)
            {
                foreach (var e in node.baseMaterialSnapshot)
                {
                    if (e == null || string.IsNullOrEmpty(e.rendererPath)) continue;
                    e.material = ResolveValidMaterial(e.material, e.materialGuid);
                    existingByKey[$"{e.rendererPath}#{e.slotIndex}"] = e;
                }
            }

            var updated = new List<RadialMaterialSlotEntry>();
            foreach (var info in infos)
            {
                for (int si = 0; si < info.slotCount; si++)
                {
                    string key = $"{info.avatarRelPath}#{si}";
                    Material sceneMat = info.materials != null && si < info.materials.Length ? info.materials[si] : null;
                    Material chosenMat = sceneMat;

                    if (!IsCleanMaterialAsset(sceneMat) && existingByKey.TryGetValue(key, out var prev) && prev.material != null)
                        chosenMat = prev.material;
                    else if (!forceRefresh && existingByKey.TryGetValue(key, out var prevValid) && prevValid.material != null && sceneMat == null)
                        chosenMat = prevValid.material;

                    updated.Add(new RadialMaterialSlotEntry
                    {
                        rendererPath = info.avatarRelPath,
                        rendererTypeName = info.isSkinned ? "SkinnedMeshRenderer" : "MeshRenderer",
                        slotIndex = si,
                        material = chosenMat,
                        materialGuid = GetAssetGuid(chosenMat)
                    });
                }
            }

            node.baseMaterialSnapshot = updated;
        }

        public static void RestoreBaseMaterialsOnScene(GameObject avatarRoot, RadialMenuNode node)
        {
            if (avatarRoot == null || node == null || node.baseMaterialSnapshot == null || node.baseMaterialSnapshot.Count == 0)
                return;

            var byPath = new Dictionary<string, List<RadialMaterialSlotEntry>>(StringComparer.Ordinal);
            foreach (var e in node.baseMaterialSnapshot)
            {
                if (e == null || string.IsNullOrEmpty(e.rendererPath)) continue;
                e.material = ResolveValidMaterial(e.material, e.materialGuid);
                if (!byPath.TryGetValue(e.rendererPath, out var list))
                {
                    list = new List<RadialMaterialSlotEntry>();
                    byPath[e.rendererPath] = list;
                }
                list.Add(e);
            }

            foreach (var kv in byPath)
            {
                var tr = avatarRoot.transform.Find(kv.Key);
                if (tr == null) continue;
                var r = tr.GetComponent<Renderer>();
                if (r == null) continue;

                var mats = r.sharedMaterials;
                bool changed = false;
                foreach (var entry in kv.Value)
                {
                    if (entry.slotIndex >= 0 && entry.slotIndex < mats.Length && entry.material != null && mats[entry.slotIndex] != entry.material)
                    {
                        mats[entry.slotIndex] = entry.material;
                        changed = true;
                    }
                }
                if (changed)
                {
                    Undo.RecordObject(r, "Restore Base Materials");
                    r.sharedMaterials = mats;
                    EditorUtility.SetDirty(r);
                }
            }
        }

        private static bool RendererGeometryCompatible(RendererMatchInfo a, RendererMatchInfo b)
        {
            if (a.isSkinned != b.isSkinned) return false;
            if (a.slotCount != b.slotCount || a.slotCount <= 0) return false;
            if (a.sharedMesh != null && b.sharedMesh != null)
            {
                if (a.sharedMesh == b.sharedMesh) return true;
                return a.vertexCount == b.vertexCount && a.subMeshCount == b.subMeshCount;
            }
            return a.sharedMesh == null && b.sharedMesh == null;
        }

        private static string StripLeadingPathSegment(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return string.Empty;
            int slash = relPath.IndexOf('/');
            return slash >= 0 ? relPath.Substring(slash + 1) : relPath;
        }

        private static string DeriveVariantDisplayName(GameObject candidateObj, IEnumerable<GameObject> baseObjs)
        {
            string raw = candidateObj != null ? RadialRichTextUtility.StripRichText(candidateObj.name).Trim() : "Variant";
            if (string.IsNullOrEmpty(raw)) return "Variant";
            return raw;
        }

        public static bool TryExtractMaterialVariantFromObject(
            GameObject avatarRoot,
            RadialMenuNode targetNode,
            GameObject candidateObj,
            out RadialMaterialVariant variant,
            out string errorMsg)
        {
            variant = null;
            errorMsg = string.Empty;

            if (avatarRoot == null || targetNode == null)
            {
                errorMsg = RadialLoc.Pick(
                    "Select an avatar and an Item/Outfit slot first.",
                    "Сначала выбери аватар и слот «Вещь / Наряд».",
                    "先にアバターと衣装・小物スロットを選択してください。");
                return false;
            }
            if (candidateObj == null)
            {
                errorMsg = RadialLoc.Pick(
                    "Dropped object is empty.",
                    "Перетащенный объект пуст.",
                    "ドロップされたオブジェクトが無効です。");
                return false;
            }

            var baseRoots = targetNode.targetObjects != null
                ? targetNode.targetObjects.Where(g => g != null && g != avatarRoot && g.transform.IsChildOf(avatarRoot.transform)).Distinct().ToList()
                : new List<GameObject>();
            if (baseRoots.Count == 0)
            {
                errorMsg = RadialLoc.Pick(
                    "Add at least one base object to «Target Objects» first!",
                    "Сначала добавь хотя бы 1 базовый объект в «Объекты в этом слоте»!",
                    "先に「対象オブジェクト」へベースとなる衣装を追加してください！");
                return false;
            }

            if (baseRoots.Contains(candidateObj))
            {
                errorMsg = RadialLoc.Pick(
                    $"'{candidateObj.name}' is already the base object of this slot.",
                    $"«{candidateObj.name}» уже является базовым объектом этого слота.",
                    $"「{candidateObj.name}」はこのスロットのベースオブジェクトです。");
                return false;
            }

            var candInfos = CollectRendererInfosForRoots(null, new[] { candidateObj });
            if (candInfos.Count == 0)
            {
                errorMsg = RadialLoc.Pick(
                    $"'{candidateObj.name}' has no SkinnedMeshRenderer or MeshRenderer components.",
                    $"У «{candidateObj.name}» не найдено ни одного SkinnedMeshRenderer / MeshRenderer.",
                    $"「{candidateObj.name}」に SkinnedMeshRenderer / MeshRenderer が見つかりません。");
                return false;
            }

            CaptureBaseMaterialSnapshot(avatarRoot, targetNode, forceRefresh: false);

            var baseInfos = CollectRendererInfosForRoots(avatarRoot, baseRoots);
            if (baseInfos.Count == 0)
            {
                errorMsg = RadialLoc.Pick(
                    "Base object has no SkinnedMeshRenderer or MeshRenderer components.",
                    "У базового объекта этого слота нет SkinnedMeshRenderer / MeshRenderer.",
                    "ベースオブジェクトにレンダラーがありません。");
                return false;
            }

            bool candHasSingleWrapperChild = candidateObj.transform.childCount == 1;

            bool TryMatchSubset(List<RendererMatchInfo> targetSubset, out Dictionary<int, int> baseToCand)
            {
                var localMap = new Dictionary<int, int>();
                baseToCand = localMap;
                if (targetSubset.Count != candInfos.Count) return false;

                var usedCand = new HashSet<int>();

                bool PassMatch(Func<RendererMatchInfo, RendererMatchInfo, bool> pred)
                {
                    for (int bi = 0; bi < targetSubset.Count; bi++)
                    {
                        if (localMap.ContainsKey(bi)) continue;
                        var b = targetSubset[bi];
                        for (int ci = 0; ci < candInfos.Count; ci++)
                        {
                            if (usedCand.Contains(ci)) continue;
                            var c = candInfos[ci];
                            if (!RendererGeometryCompatible(b, c)) continue;
                            if (pred(b, c))
                            {
                                localMap[bi] = ci;
                                usedCand.Add(ci);
                                break;
                            }
                        }
                    }
                    return localMap.Count == targetSubset.Count;
                }

                // 1. Точный относительный путь (без учёта имени корня)
                if (PassMatch((b, c) =>
                    string.Equals(b.localRelPath, c.localRelPath, StringComparison.OrdinalIgnoreCase) ||
                    (candHasSingleWrapperChild && string.Equals(b.localRelPath, StripLeadingPathSegment(c.localRelPath), StringComparison.OrdinalIgnoreCase))))
                    return true;

                // 2. Совпадение имени объекта-носителя рендера
                if (PassMatch((b, c) => string.Equals(b.goName, c.goName, StringComparison.OrdinalIgnoreCase)))
                    return true;

                // 3. Совпадение конкретной ссылки Mesh
                if (PassMatch((b, c) => b.sharedMesh != null && b.sharedMesh == c.sharedMesh))
                    return true;

                // 4. Fallback по имени меша, числу вершин, подмешей и слотов материалов
                if (PassMatch((b, c) =>
                    !string.IsNullOrEmpty(b.meshName) &&
                    string.Equals(b.meshName, c.meshName, StringComparison.OrdinalIgnoreCase)))
                    return true;

                // 5. Fallback по геометрии (vertexCount + subMeshCount + slotCount)
                if (PassMatch((b, c) => b.vertexCount >= 0 && b.vertexCount == c.vertexCount && b.subMeshCount == c.subMeshCount))
                    return true;

                return localMap.Count == targetSubset.Count;
            }

            List<RendererMatchInfo> matchedBaseList = null;
            Dictionary<int, int> matchedMap = null;

            if (TryMatchSubset(baseInfos, out var fullMap))
            {
                matchedBaseList = baseInfos;
                matchedMap = fullMap;
            }
            else if (baseRoots.Count > 1)
            {
                foreach (var br in baseRoots)
                {
                    var sub = baseInfos.Where(x => x.rootObj == br).ToList();
                    if (sub.Count > 0 && TryMatchSubset(sub, out var subMap))
                    {
                        matchedBaseList = sub;
                        matchedMap = subMap;
                        break;
                    }
                }
            }

            if (matchedBaseList == null || matchedMap == null)
            {
                errorMsg = RadialLoc.Pick(
                    $"'{candidateObj.name}' does not match the structure/meshes of this slot's base object (renderers: {candInfos.Count} vs base: {baseInfos.Count}). Variant skipped.",
                    $"Объект «{candidateObj.name}» не совпадает по структуре или мешам с базовым объектом (рендеров: {candInfos.Count} вместо {baseInfos.Count}) — вариант не добавлен.",
                    $"「{candidateObj.name}」はベースオブジェクトと構造・メッシュが一致しないため追加しませんでした（レンダラー数: {candInfos.Count} / ベース: {baseInfos.Count}）。");
                return false;
            }

            var baseLookup = new Dictionary<string, Material>(StringComparer.Ordinal);
            foreach (var be in targetNode.baseMaterialSnapshot)
            {
                if (be == null || string.IsNullOrEmpty(be.rendererPath)) continue;
                baseLookup[$"{be.rendererPath}#{be.slotIndex}"] = be.material;
            }

            var entries = new List<RadialMaterialSlotEntry>();
            bool differsFromBase = false;
            bool baseSnapshotHasGenClones = false;
            for (int bi = 0; bi < matchedBaseList.Count; bi++)
            {
                var b = matchedBaseList[bi];
                var c = candInfos[matchedMap[bi]];
                string rName = b.renderer != null ? b.renderer.name : b.goName;
                for (int si = 0; si < b.slotCount; si++)
                {
                    Material candMat = c.materials != null && si < c.materials.Length ? c.materials[si] : null;
                    string key = $"{b.avatarRelPath}#{si}";
                    baseLookup.TryGetValue(key, out var baseMat);
                    if (baseMat != null && !IsCleanMaterialAsset(baseMat))
                        baseSnapshotHasGenClones = true;
                    if (!AreMaterialsEquivalentForVariant(candMat, baseMat, rName, si))
                        differsFromBase = true;

                    entries.Add(new RadialMaterialSlotEntry
                    {
                        rendererPath = b.avatarRelPath,
                        rendererTypeName = b.isSkinned ? "SkinnedMeshRenderer" : "MeshRenderer",
                        slotIndex = si,
                        material = candMat,
                        materialGuid = GetAssetGuid(candMat)
                    });
                }
            }

            if (!differsFromBase)
            {
                if (baseSnapshotHasGenClones)
                {
                    foreach (var ce in entries)
                    {
                        if (ce.material == null || !IsCleanMaterialAsset(ce.material)) continue;
                        int snapIdx = targetNode.baseMaterialSnapshot.FindIndex(x => x != null && x.rendererPath == ce.rendererPath && x.slotIndex == ce.slotIndex);
                        if (snapIdx >= 0 && !IsCleanMaterialAsset(targetNode.baseMaterialSnapshot[snapIdx].material))
                        {
                            targetNode.baseMaterialSnapshot[snapIdx].material = ce.material;
                            targetNode.baseMaterialSnapshot[snapIdx].materialGuid = ce.materialGuid;
                        }
                    }
                }
                errorMsg = RadialLoc.Pick(
                    $"'{candidateObj.name}' has the exact same materials as Base (#0). Skipped.",
                    $"У «{candidateObj.name}» такие же материалы, как у базового варианта (#0) — дубликат пропущен.",
                    $"「{candidateObj.name}」はベース (#0) と同じマテリアルです。スキップしました。");
                return false;
            }

            // Проверяем дубликаты среди уже добавленных вариантов расцветки (по фактическим материалам, а не по имени!)
            if (targetNode.materialVariants != null && targetNode.materialVariants.Count > 0)
            {
                foreach (var ev in targetNode.materialVariants)
                {
                    if (ev == null) continue;
                    var evMerged = BuildMergedVariantEntries(avatarRoot, targetNode, ev);
                    var evLookup = new Dictionary<string, Material>(StringComparer.Ordinal);
                    foreach (var em in evMerged)
                    {
                        if (em == null || string.IsNullOrEmpty(em.rendererPath)) continue;
                        evLookup[$"{em.rendererPath}#{em.slotIndex}"] = ResolveValidMaterial(em.material, em.materialGuid);
                    }

                    bool allSameAsExisting = entries.Count > 0;
                    foreach (var ce in entries)
                    {
                        string key = $"{ce.rendererPath}#{ce.slotIndex}";
                        evLookup.TryGetValue(key, out var evMat);
                        if (!AreMaterialsEquivalentForVariant(ce.material, evMat))
                        {
                            allSameAsExisting = false;
                            break;
                        }
                    }
                    if (allSameAsExisting)
                    {
                        errorMsg = RadialLoc.Pick(
                            $"'{candidateObj.name}' has the exact same materials as existing variant '{ev.name}'. Duplicate skipped.",
                            $"У «{candidateObj.name}» такие же материалы, как у уже добавленного варианта «{ev.name}» — дубликат пропущен.",
                            $"「{candidateObj.name}」は既存の「{ev.name}」と全く同じマテリアルです。重複のためスキップしました。");
                        return false;
                    }
                }
            }

            variant = new RadialMaterialVariant
            {
                name = DeriveVariantDisplayName(candidateObj, baseRoots),
                entries = entries
            };
            return true;
        }

        private static AnimationClip BuildMaterialSwapClip(
            GameObject avatarRoot,
            string clipName,
            List<RadialMaterialSlotEntry> entries)
        {
            var clip = new AnimationClip { name = clipName, frameRate = 60f };
            if (avatarRoot == null || entries == null) return clip;

            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.rendererPath)) continue;
                Material mat = ResolveValidMaterial(entry.material, entry.materialGuid);
                if (mat == null) continue;

                Type rType = null;
                var tr = avatarRoot.transform.Find(entry.rendererPath);
                if (tr != null)
                {
                    var r = tr.GetComponent<Renderer>();
                    if (r is SkinnedMeshRenderer) rType = typeof(SkinnedMeshRenderer);
                    else if (r is MeshRenderer) rType = typeof(MeshRenderer);
                }
                if (rType == null)
                    rType = string.Equals(entry.rendererTypeName, "MeshRenderer", StringComparison.Ordinal)
                        ? typeof(MeshRenderer)
                        : typeof(SkinnedMeshRenderer);

                var binding = EditorCurveBinding.PPtrCurve(entry.rendererPath, rType, $"m_Materials.Array.data[{entry.slotIndex}]");
                AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = mat },
                    new ObjectReferenceKeyframe { time = 0.02f, value = mat }
                });
            }

            return clip;
        }

        private static List<RadialMaterialSlotEntry> BuildMergedVariantEntries(
            GameObject avatarRoot,
            RadialMenuNode node,
            RadialMaterialVariant variant)
        {
            var merged = new Dictionary<string, RadialMaterialSlotEntry>(StringComparer.Ordinal);
            if (node.baseMaterialSnapshot != null)
            {
                foreach (var be in node.baseMaterialSnapshot)
                {
                    if (be == null || string.IsNullOrEmpty(be.rendererPath)) continue;
                    Material m = ResolveValidMaterial(be.material, be.materialGuid);
                    merged[$"{be.rendererPath}#{be.slotIndex}"] = new RadialMaterialSlotEntry
                    {
                        rendererPath = be.rendererPath,
                        rendererTypeName = be.rendererTypeName,
                        slotIndex = be.slotIndex,
                        material = m,
                        materialGuid = GetAssetGuid(m)
                    };
                }
            }
            if (variant?.entries != null)
            {
                foreach (var ve in variant.entries)
                {
                    if (ve == null || string.IsNullOrEmpty(ve.rendererPath)) continue;
                    Material m = ResolveValidMaterial(ve.material, ve.materialGuid);
                    if (m == null) continue;
                    merged[$"{ve.rendererPath}#{ve.slotIndex}"] = new RadialMaterialSlotEntry
                    {
                        rendererPath = ve.rendererPath,
                        rendererTypeName = ve.rendererTypeName,
                        slotIndex = ve.slotIndex,
                        material = m,
                        materialGuid = GetAssetGuid(m)
                    };
                }
            }
            return merged.Values.ToList();
        }

        public const float RadialMatSwapActiveThreshold = 0.005f;

        public static float ComputeRadialColorSectorMidpoint(int colorCount, int colorIndex)
        {
            int n = Mathf.Max(2, colorCount);
            float step = (1f - RadialMatSwapActiveThreshold) / n;
            return Mathf.Clamp01(RadialMatSwapActiveThreshold + (Mathf.Clamp(colorIndex, 0, n - 1) + 0.5f) * step);
        }

        public static float ComputeRadialColorDefaultOnFloat(int colorCount) =>
            ComputeRadialColorSectorMidpoint(colorCount, 0);

        private static void AddMaterialSwapRadialLayer(
            AnimatorController ctrl,
            int layerIdx,
            string floatParam,
            float defaultFloatVal,
            List<(string stateName, AnimationClip clip)> variantClips,
            string saveLastValParam = null)
        {
            if (ctrl == null || string.IsNullOrEmpty(floatParam) || variantClips == null || variantClips.Count < 2)
                return;

            if (!ctrl.parameters.Any(p => p.name == floatParam))
                ctrl.AddParameter(new AnimatorControllerParameter { name = floatParam, type = AnimatorControllerParameterType.Float, defaultFloat = defaultFloatVal });

            bool trackLastVal = !string.IsNullOrEmpty(saveLastValParam);
            if (trackLastVal && !ctrl.parameters.Any(p => p.name == saveLastValParam))
            {
                ctrl.AddParameter(new AnimatorControllerParameter
                {
                    name = saveLastValParam,
                    type = AnimatorControllerParameterType.Float,
                    defaultFloat = ComputeRadialColorDefaultOnFloat(variantClips.Count)
                });
            }

            string safeLayerParam = RadialRichTextUtility.SanitizeFileName(floatParam);
            var sm = new AnimatorStateMachine { name = $"RadialMatSwap_{safeLayerParam}" };
            AddLayerToController(ctrl, layerIdx, sm.name, sm);

            int n = variantClips.Count;
            float step = (1f - RadialMatSwapActiveThreshold) / n;
            var states = new List<AnimatorState>(n);
            for (int i = 0; i < n; i++)
            {
                var st = sm.AddState(variantClips[i].stateName, new Vector3(260, 40 + i * 65, 0));
                st.motion = variantClips[i].clip;
                st.writeDefaultValues = false;
                if (trackLastVal)
                    TryAttachVrcParameterDriverSet(st, saveLastValParam, ComputeRadialColorSectorMidpoint(n, i));
                states.Add(st);
            }
            sm.defaultState = states[0];

            // Переключаем расцветки строго внутри диапазона > 0.005 (1–100%).
            // При падении ниже 0.005 (0% = выкл) переход не срабатывает, чтобы наряд при растворении сохранял последний выбранный цвет!
            for (int i = 0; i < n; i++)
            {
                var tr = sm.AddAnyStateTransition(states[i]);
                tr.hasExitTime = false;
                tr.duration = 0f;
                tr.canTransitionToSelf = false;

                float minT = RadialMatSwapActiveThreshold + i * step;
                float maxT = RadialMatSwapActiveThreshold + (i + 1) * step;

                tr.AddCondition(AnimatorConditionMode.Greater, minT, floatParam);
                if (i < n - 1)
                    tr.AddCondition(AnimatorConditionMode.Less, maxT, floatParam);
            }
        }

        public static bool IsAutoMaterialSwapOverflowMenu(ScriptableObject menuAsset)
        {
            if (menuAsset == null) return false;
            string p = AssetDatabase.GetAssetPath(menuAsset);
            if (!string.IsNullOrEmpty(p) &&
                p.IndexOf("/Menus/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                Path.GetFileNameWithoutExtension(p).IndexOf("_Colors", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return false;
        }

        private static void CleanAutoMaterialSwapControlsFromMenuAsset(ScriptableObject menuAsset)
        {
            if (menuAsset == null) return;
            var so = new SerializedObject(menuAsset);
            var ctrls = so.FindProperty("controls");
            if (ctrls == null || !ctrls.isArray) return;

            bool changed = false;
            for (int i = ctrls.arraySize - 1; i >= 0; i--)
            {
                var el = ctrls.GetArrayElementAtIndex(i);
                int cType = el.FindPropertyRelative("type")?.intValue ?? 102;
                var sp = el.FindPropertyRelative("subParameters");
                string subP = (sp != null && sp.isArray && sp.arraySize > 0)
                    ? (sp.GetArrayElementAtIndex(0).FindPropertyRelative("name")?.stringValue ?? string.Empty)
                    : string.Empty;
                var subMenu = el.FindPropertyRelative("subMenu")?.objectReferenceValue as ScriptableObject;

                bool isAutoMatPuppet = cType == 203 && subP.StartsWith("RadialMatSwap_", StringComparison.Ordinal);
                bool isAutoOverflowSub = cType == 103 && subMenu != null && IsAutoMaterialSwapOverflowMenu(subMenu);

                if (isAutoMatPuppet || isAutoOverflowSub)
                {
                    if (isAutoOverflowSub)
                    {
                        CleanAutoMaterialSwapControlsFromMenuAsset(subMenu);
                        string subPath = AssetDatabase.GetAssetPath(subMenu);
                        if (!string.IsNullOrEmpty(subPath))
                            AssetDatabase.DeleteAsset(subPath);
                    }
                    ctrls.DeleteArrayElementAtIndex(i);
                    changed = true;
                }
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(menuAsset);
            }
        }

        private static void CleanAutoMaterialSwapControlsRecursive(RadialMenuNode folder)
        {
            if (folder == null) return;
            if (folder.folderMenuAsset != null)
                CleanAutoMaterialSwapControlsFromMenuAsset(folder.folderMenuAsset);
            if (folder.children == null) return;
            foreach (var c in folder.children)
            {
                if (c != null && c.IsFolder)
                    CleanAutoMaterialSwapControlsRecursive(c);
            }
        }

        private static void CleanupOrphanedMatSwapClips(string clipsFolder, HashSet<string> usedClipPaths)
        {
            if (string.IsNullOrEmpty(clipsFolder) || !AssetDatabase.IsValidFolder(clipsFolder)) return;
            try
            {
                string absDir = Path.GetFullPath(clipsFolder);
                if (!Directory.Exists(absDir)) return;
                foreach (var file in Directory.GetFiles(absDir, "*_MatSwap_*.anim", SearchOption.TopDirectoryOnly))
                {
                    string rel = file.Replace('\\', '/');
                    int idx = rel.IndexOf("/Assets/", StringComparison.OrdinalIgnoreCase);
                    string assetPath = idx >= 0 ? rel.Substring(idx + 1) : $"{clipsFolder}/{Path.GetFileName(file)}";
                    if (usedClipPaths == null || !usedClipPaths.Contains(assetPath))
                        AssetDatabase.DeleteAsset(assetPath);
                }
            }
            catch { }
        }

        private static void CleanupOrphanedLiteMaterials(string liteMatsFolder, AnimatorController fxCtrl, GameObject avatarRoot)
        {
            if (string.IsNullOrEmpty(liteMatsFolder) || !AssetDatabase.IsValidFolder(liteMatsFolder)) return;
            var usedMatPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void CollectFromClip(AnimationClip clip)
            {
                if (clip == null) return;
                foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    if (!b.propertyName.StartsWith("m_Materials", StringComparison.Ordinal)) continue;
                    var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                    if (keys == null) continue;
                    foreach (var kf in keys)
                    {
                        if (kf.value is Material m)
                        {
                            string mp = AssetDatabase.GetAssetPath(m);
                            if (!string.IsNullOrEmpty(mp)) usedMatPaths.Add(mp);
                        }
                    }
                }
            }

            void CollectFromMotion(Motion motion, HashSet<Motion> seenMotions)
            {
                if (motion == null || !seenMotions.Add(motion)) return;
                if (motion is AnimationClip ac)
                    CollectFromClip(ac);
                else if (motion is BlendTree bt && bt.children != null)
                {
                    foreach (var ch in bt.children)
                        CollectFromMotion(ch.motion, seenMotions);
                }
            }

            void CollectFromStateMachine(AnimatorStateMachine sm, HashSet<Motion> seenMotions)
            {
                if (sm == null) return;
                if (sm.states != null)
                {
                    foreach (var cs in sm.states)
                    {
                        if (cs.state != null)
                            CollectFromMotion(cs.state.motion, seenMotions);
                    }
                }
                if (sm.stateMachines != null)
                {
                    foreach (var sub in sm.stateMachines)
                        CollectFromStateMachine(sub.stateMachine, seenMotions);
                }
            }

            var seen = new HashSet<Motion>();
            if (fxCtrl?.layers != null)
            {
                foreach (var layer in fxCtrl.layers)
                    CollectFromStateMachine(layer?.stateMachine, seen);
            }

            if (avatarRoot != null)
            {
                foreach (var r in avatarRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        string mp = AssetDatabase.GetAssetPath(m);
                        if (!string.IsNullOrEmpty(mp)) usedMatPaths.Add(mp);
                    }
                }
            }

            try
            {
                string absDir = Path.GetFullPath(liteMatsFolder);
                if (!Directory.Exists(absDir)) return;
                foreach (var file in Directory.GetFiles(absDir, "*.mat", SearchOption.TopDirectoryOnly))
                {
                    string fileName = Path.GetFileName(file);
                    if (string.Equals(fileName, "LiteInvisibleClip.mat", StringComparison.OrdinalIgnoreCase)) continue;
                    string assetPath = $"{liteMatsFolder}/{fileName}";
                    if (!usedMatPaths.Contains(assetPath))
                        AssetDatabase.DeleteAsset(assetPath);
                }

                string legacyNoise = $"{liteMatsFolder}/LiteDissolveNoise.asset";
                string sharedNoise = "Assets/VrcRadialMenuStudio/Shared/LiteDissolveNoise.asset";
                if (File.Exists(legacyNoise) && File.Exists(sharedNoise))
                    AssetDatabase.DeleteAsset(legacyNoise);
            }
            catch { }
        }
    }
}
#endif

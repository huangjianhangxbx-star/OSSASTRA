/* 登记本工程已有图片与模型。工坊保留原始媒体，单独存储作者使用的图件标定。 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal static class TerrainWorkshopArtImport
    {
        private const string WrapperFolder = "TerrainArt";

        public static TerrainArt RegisterForKit(TerrainKit kit, UnityEngine.Object asset)
        {
            string folder = SetupFolder(kit);
            return folder == null ? null : Register(folder, asset);
        }

        public static string ImportSelection(TerrainLibrary library, Action<TerrainArt> select, bool onlyModels = false)
        {
            string folder = AssetDatabase.GetAssetPath(library);
            if (!IsProjectAsset(folder)) return "请先把素材库保存为 Assets 中的资源。";
            var assets = new HashSet<UnityEngine.Object>();
            foreach (var selected in Selection.objects)
            {
                if (onlyModels)
                {
                    if (selected is GameObject model && PrefabUtility.IsPartOfPrefabAsset(model) ||
                        selected is TerrainArt entry && TerrainMeshLayout.SupportsArt(entry)) assets.Add(selected);
                    continue;
                }
                if (selected is Sprite || selected is TerrainArt)
                {
                    assets.Add(selected);
                    continue;
                }
                string path = AssetDatabase.GetAssetPath(selected);
                if (!IsProjectAsset(path)) continue;
                if (AssetDatabase.IsValidFolder(path))
                {
                    foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { path }))
                        ReadImage(AssetDatabase.GUIDToAssetPath(guid), assets);
                }
                else if (selected is Texture2D)
                    ReadImage(path, assets);
            }
            if (assets.Count == 0) return onlyModels ? "请在 Project 中选中一个模型或 Prefab。" :
                "请在 Project 中选中原创 Sprite、图片或其所在文件夹。";
            var prior = library.items ?? Array.Empty<TerrainArt>();
            var existing = new HashSet<TerrainArt>(prior.Where(item => item != null));
            var added = new List<TerrainArt>();
            var wrappers = IndexWrappers(prior.Concat(AssetDatabase.LoadAllAssetsAtPath(folder).OfType<TerrainArt>()));
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var asset in assets.OrderBy(asset => asset.name, StringComparer.CurrentCulture))
                {
                    var item = asset as TerrainArt ?? (onlyModels ? RegisterModel(folder, asset as GameObject, wrappers) : Register(folder, asset, wrappers));
                    if (item != null && existing.Add(item))
                        added.Add(item);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            if (added.Count == 0) return onlyModels ? "有效模型已收录，或所选资源缺少带 MeshRenderer 的网格。" : "所选素材已收录。";
            Undo.RecordObject(library, "添加原创地形素材");
            library.items = prior.Concat(added).ToArray();
            EditorUtility.SetDirty(library);
            select?.Invoke(added[0]);
            return onlyModels ? $"已收录 {added.Count} 件模型，可从当前图层选作候选。" :
                $"已添加 {added.Count} 项，新增项目素材归入待核。";
        }

        public static TerrainArt AddCrop(TerrainLibrary library, TerrainArt original, Rect pixels)
        {
            string folder = AssetDatabase.GetAssetPath(library);
            if (!IsProjectAsset(folder) || original == null || original.Image == null || pixels.width < 1 || pixels.height < 1)
                return original;
            var items = library.items ?? Array.Empty<TerrainArt>();
            var known = items.FirstOrDefault(art => art != null && art.sprite == null && art.Image == original.Image && art.crop == pixels);
            if (known != null) return known;

            var mapped = ScriptableObject.CreateInstance<TerrainArt>();
            mapped.texture = original.Image;
            mapped.crop = pixels;
            mapped.theme = original.theme;
            mapped.purpose = "待核";
            mapped.origin = original.origin;
            mapped.name = $"{original.name} · {pixels.x:0},{pixels.y:0}";
            AssetDatabase.AddObjectToAsset(mapped, library);
            Undo.RecordObject(library, "添加原页裁片");
            library.items = items.Append(mapped).ToArray();
            EditorUtility.SetDirty(library);
            return mapped;
        }

        private static void ReadImage(string path, HashSet<UnityEngine.Object> assets)
        {
            var sprites = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToArray();
            if (sprites.Length != 0)
            {
                foreach (var sprite in sprites) assets.Add(sprite);
                return;
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture != null) assets.Add(texture);
        }

        internal static TerrainArt FromDrop(TerrainLibrary library, UnityEngine.Object source)
        {
            string path = AssetDatabase.GetAssetPath(library);
            if (!IsProjectAsset(path)) return null;
            var items = library.items ?? Array.Empty<TerrainArt>();
            if (source is Texture2D)
            {
                var sprites = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(source)).OfType<Sprite>().Take(2).ToArray();
                if (sprites.Length == 1) source = sprites[0];
            }
            var art = source as TerrainArt ?? Register(path, source,
                IndexWrappers(items.Concat(AssetDatabase.LoadAllAssetsAtPath(path).OfType<TerrainArt>())));
            if (art == null || items.Contains(art)) return art;
            Undo.RecordObject(library, "收录拖入的地形图件");
            library.items = items.Append(art).ToArray();
            EditorUtility.SetDirty(library);
            return art;
        }

        private static TerrainArt Register(string folder, UnityEngine.Object asset,
            Dictionary<UnityEngine.Object, TerrainArt> wrappers = null)
        {
            if (!(asset is Sprite) && !(asset is Texture2D)) return null;
            string source = AssetDatabase.GetAssetPath(asset);
            if (!IsProjectAsset(source)) return null;
            wrappers ??= ReadWrappers(folder);
            if (wrappers.TryGetValue(asset, out var known)) return known;
            var art = ScriptableObject.CreateInstance<TerrainArt>();
            art.sprite = asset as Sprite;
            art.texture = asset as Texture2D;
            art.name = asset.name;
            art.theme = "项目原创";
            art.purpose = "待核";
            art.origin = source;
            StoreArt(folder, art);
            wrappers[asset] = art;
            return art;
        }

        private static Dictionary<UnityEngine.Object, TerrainArt> ReadWrappers(string folder)
        {
            return IndexWrappers(AssetDatabase.FindAssets("t:TerrainArt", new[] { folder })
                .Select(guid => AssetDatabase.LoadAssetAtPath<TerrainArt>(AssetDatabase.GUIDToAssetPath(guid))));
        }

        private static void StoreArt(string destination, TerrainArt art)
        {
            if (AssetDatabase.IsValidFolder(destination))
                AssetDatabase.CreateAsset(art, AssetDatabase.GenerateUniqueAssetPath($"{destination}/{SafeName(art.name)}.asset"));
            else AssetDatabase.AddObjectToAsset(art, destination);
        }

        private static Dictionary<UnityEngine.Object, TerrainArt> IndexWrappers(IEnumerable<TerrainArt> entries)
        {
            var mapped = new Dictionary<UnityEngine.Object, TerrainArt>();
            foreach (var art in entries)
            {
                if (art == null || (art.sprite == null && art.crop.width > 0 && art.crop.height > 0)) continue;
                UnityEngine.Object source = art.meshPrefab;
                if (source == null) source = art.sprite != null ? (UnityEngine.Object)art.sprite : art.texture;
                if (source != null) mapped[source] = art;
            }
            return mapped;
        }

        private static TerrainArt RegisterModel(string folder, GameObject asset, Dictionary<UnityEngine.Object, TerrainArt> wrappers)
        {
            if (asset == null) return null;
            string source = AssetDatabase.GetAssetPath(asset);
            if (!IsProjectAsset(source)) return null;
            if (wrappers.TryGetValue(asset, out var known)) return known;
            Bounds bounds = default;
            bool found = false;
            var pivot = Matrix4x4.TRS(Vector3.zero, asset.transform.localRotation, asset.transform.localScale) *
                asset.transform.worldToLocalMatrix;
            foreach (var filter in asset.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent<MeshRenderer>(out _)) continue;
                var matrix = pivot * filter.transform.localToWorldMatrix;
                var sourceBounds = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var min = sourceBounds.min;
                    var max = sourceBounds.max;
                    var corner = matrix.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? min.x : max.x,
                        (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z));
                    if (found) bounds.Encapsulate(corner);
                    else { bounds = new Bounds(corner, Vector3.zero); found = true; }
                }
            }
            var size = bounds.size;
            if (!found || size.x <= .0001f || size.y <= .0001f || size.z <= .0001f) return null;
            var art = ScriptableObject.CreateInstance<TerrainArt>();
            art.name = asset.name;
            art.theme = "项目原创";
            art.purpose = "三维构件";
            art.origin = source;
            art.meshPrefab = asset;
            art.meshSize = size;
            var origin = -bounds.min;
            art.meshPivot = new Vector3(origin.x / size.x, origin.y / size.y, origin.z / size.z);
            StoreArt(folder, art);
            wrappers[asset] = art;
            return art;
        }

        private static string SetupFolder(UnityEngine.Object owner)
        {
            string path = AssetDatabase.GetAssetPath(owner);
            if (!IsProjectAsset(path)) return null;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string folder = $"{parent}/{WrapperFolder}";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(parent, WrapperFolder);
            return AssetDatabase.IsValidFolder(folder) ? folder : null;
        }

        private static bool IsProjectAsset(string path) =>
            !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal);

        private static string SafeName(string name) =>
            string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
    }
}

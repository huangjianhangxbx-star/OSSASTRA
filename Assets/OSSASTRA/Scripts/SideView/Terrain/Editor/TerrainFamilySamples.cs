using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainFamilySamples
    {
        public const string Folder = TerrainCaveTheme05.Folder + "/岩洞素材族";
        public const string MossPath = Folder + "/岩洞苔藓.asset";
        public const string RubblePath = Folder + "/顶部碎石.asset";
        private const string Config = TerrainCaveTheme05.Folder + "/岩洞尺度配置";
        private const float PixelsPerCell = 89f;
        private const string TopJoin = "岩洞低叶 84";
        private const string WallJoin = "岩洞右壁 89";

        // Explicit local installation. Existing family edits and the open map are preserved.
        public static void Ensure()
        {
            var library = Required<TerrainLibrary>(Config + "/岩洞原始素材.asset");
            var moss = AssetDatabase.LoadAssetAtPath<TerrainFamily>(MossPath);
            var rubble = AssetDatabase.LoadAssetAtPath<TerrainFamily>(RubblePath);
            if (moss == null) moss = Create("岩洞苔藓", MossPath, false, MossMembers());
            else CompleteLegacySample(moss);
            if (rubble == null)
            {
                var art = Required<TerrainArt>(TerrainCaveTheme05.Folder + "/岩洞修饰/散落碎石.asset");
                var scatter = new TerrainFamilyMember {
                    art = art, role = TerrainFamilyRole.Straight, coverSide = TerrainSlot.Top,
                    size = new Vector2(1.7608f, .2556f), pivot = new Vector2(.5f,.045f),
                    support = 1.0224f
                };
                rubble = Create("顶部碎石", RubblePath, true, new List<TerrainFamilyMember> { scatter });
            }
            var families = library.families ?? Array.Empty<TerrainFamily>();
            var missing = new[] { moss, rubble }.Where(f => !families.Contains(f)).ToArray();
            if (missing.Length == 0) return;
            library.families = families.Concat(missing).ToArray();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
        }

        private static List<TerrainFamilyMember> MossMembers()
        {
            var members = new List<TerrainFamilyMember>();
            void Top(string name, TerrainFamilyRole role, float weight = 1f, float pixelsPerCell = PixelsPerCell)
            {
                var art = TopArt(name, role);
                Vector2 size = art.PixelSize / pixelsPerCell;
                members.Add(new TerrainFamilyMember {
                    art = art, role = role, coverSide = TerrainSlot.Top, size = size,
                    pivot = new Vector2(.5f,.12f), support = size.x * .75f, weight = weight,
                    coverJoin = TopJoin
                });
            }
            Top("苔叶左端", TerrainFamilyRole.LowEnd);
            Top("苔叶起伏中段", TerrainFamilyRole.Straight);
            Top("苔叶疏密中段", TerrainFamilyRole.Straight);
            Top("苔叶双峰长段", TerrainFamilyRole.Straight, 2.5f);
            Top("苔叶低伏短段", TerrainFamilyRole.Straight, 1.7f);
            Top("苔叶右端", TerrainFamilyRole.HighEnd);
            Top("苔叶短整丛", TerrainFamilyRole.Short, 1f, 190f);

            // Port lengths match the original crop pixel coordinates. Pivots below are
            // the actual terrain vertex in bottom-left texture space, not the texture centre.
            void Join(string name, TerrainFamilyRole role, TerrainSlot first, TerrainSlot second,
                Vector2 vertexPixels, Vector2 legPixels)
            {
                var art = Module(name);
                members.Add(new TerrainFamilyMember {
                    art = art, role = role, coverSide = first, otherSide = second,
                    size = art.PixelSize / PixelsPerCell,
                    pivot = new Vector2(vertexPixels.x / art.PixelSize.x, vertexPixels.y / art.PixelSize.y),
                    cornerLengths = legPixels / PixelsPerCell, support = .25f,
                    coverJoin = first == TerrainSlot.Top ? TopJoin : WallJoin,
                    otherJoin = second == TerrainSlot.Top ? TopJoin : WallJoin
                });
            }
            Join("苔叶台沿下垂", TerrainFamilyRole.Convex, TerrainSlot.Top, TerrainSlot.Right,
                new Vector2(80, 45), new Vector2(80, 45));
            Join("苔叶墙脚返台", TerrainFamilyRole.Concave, TerrainSlot.Right, TerrainSlot.Top,
                new Vector2(48, 10), new Vector2(44, 80));
            foreach (var name in new[] { "苔叶右壁连续", "苔叶右壁侧芽" })
            {
                var art = Module(name);
                members.Add(new TerrainFamilyMember {
                    art = art, role = TerrainFamilyRole.Straight, coverSide = TerrainSlot.Right,
                    size = art.PixelSize / PixelsPerCell, pivot = new Vector2(.5f,.5f),
                    support = 1f, coverJoin = WallJoin
                });
            }
            return members;
        }

        private static TerrainArt TopArt(string name, TerrainFamilyRole role)
        {
            var original = Required<TerrainArt>(Config + "/" + name + ".asset");
            return role == TerrainFamilyRole.Straight || role == TerrainFamilyRole.HighEnd
                ? Module(name + "接边", original.origin + " · 顶面接点采自 MvSpr_Env_Ruin_bush_2 (100,0)，原向接色")
                : original;
        }

        private static void CompleteLegacySample(TerrainFamily family)
        {
            bool changed = false;
            foreach (var m in family.members)
            {
                if (m?.art == null) continue;
                string source = AssetDatabase.GetAssetPath(m.art);
                if (m.coverSide == TerrainSlot.Top && m.coverJoin == TopJoin &&
                    (m.role == TerrainFamilyRole.Straight || m.role == TerrainFamilyRole.HighEnd) &&
                    source == Config + "/" + m.art.name + ".asset" &&
                    AssetImporter.GetAtPath(Folder + "/" + m.art.name + "接边.png") != null)
                {
                    var original = m.art;
                    var joined = TopArt(original.name, m.role);
                    if (Mathf.Abs(m.size.y - original.PixelSize.y / PixelsPerCell) < .001f)
                        m.size.y = joined.PixelSize.y / PixelsPerCell;
                    m.art = joined;
                    changed = true;
                }
                if (!string.IsNullOrEmpty(m.coverJoin) || !string.IsNullOrEmpty(m.otherJoin)) continue;
                bool upper = m.role == TerrainFamilyRole.Convex && m.coverSide == TerrainSlot.Top &&
                    m.otherSide == TerrainSlot.Right && AssetDatabase.GetAssetPath(m.art) == Folder + "/苔叶台沿下垂.asset";
                bool lower = m.role == TerrainFamilyRole.Concave && m.coverSide == TerrainSlot.Right &&
                    m.otherSide == TerrainSlot.Top && AssetDatabase.GetAssetPath(m.art) == Folder + "/苔叶墙脚返台.asset";
                if (!upper && !lower) continue;
                m.coverJoin = upper ? TopJoin : WallJoin;
                m.otherJoin = upper ? WallJoin : TopJoin;
                changed = true;
            }
            if (!changed) return;
            EditorUtility.SetDirty(family);
            AssetDatabase.SaveAssetIfDirty(family);
        }

        private static TerrainArt Module(string name, string origin = null)
        {
            string path = Folder + "/" + name;
            var art = AssetDatabase.LoadAssetAtPath<TerrainArt>(path + ".asset");
            if (art != null) return art;
            string png = path + ".png";
            var importer = AssetImporter.GetAtPath(png) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("缺少本地接头图 " + png);
            // These calibrated connection lengths are in original pixels, and top
            // and bottom wall ports must sample their own last pixel at the seam.
            if (importer.npotScale != TextureImporterNPOTScale.None || importer.mipmapEnabled ||
                importer.wrapMode != TextureWrapMode.Clamp || importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            var texture = Required<Texture2D>(png);
            art = ScriptableObject.CreateInstance<TerrainArt>();
            art.texture = texture;
            art.theme = "遗迹岩洞";
            art.purpose = name;
            art.origin = origin ?? "遗迹苔叶原向组合 · MvSpr_Env_Ruin_bush_2 / bush_Shadow_1 / bush_Shadow_2";
            AssetDatabase.CreateAsset(art, path + ".asset");
            return art;
        }

        private static TerrainFamily Create(string label, string path, bool sparse, List<TerrainFamilyMember> members)
        {
            var family = ScriptableObject.CreateInstance<TerrainFamily>();
            family.label = label;
            family.sparse = sparse;
            family.members = members;
            AssetDatabase.CreateAsset(family, path);
            return family;
        }

        private static T Required<T>(string path) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) throw new InvalidOperationException("岩洞示范缺少本地图件或配置 " + path);
            return asset;
        }
    }
}

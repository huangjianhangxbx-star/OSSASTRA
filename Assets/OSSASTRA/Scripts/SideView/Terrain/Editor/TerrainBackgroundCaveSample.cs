using System;
using System.Collections.Generic;
using System.Linq;
using Ossastra.Characters;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    /// <summary>从已保存的岩洞纵深样板复制角色与渲染接线。所有本轮作者数据均落在独立目录。</summary>
    public static class TerrainBackgroundCaveSample
    {
        public const string Folder = "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-06C1";
        public const string MapPath = Folder + "/连续岩洞.asset";
        public const string ThemePath = Folder + "/石环井背景.asset";
        const string Depth = "Assets/OSSASTRA/SideView/PrivateValidation/OS-RENDER-02";
        const string Media = "Assets/OSSASTRA/SideView/LocalMedia/NG-TERRAIN-01/";
        const string Ring = "ruin-well-broken-ring";

        internal static void Build(string destinationScene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在编辑状态建立背景样板。");
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets/OSSASTRA/SideView/PrivateValidation", "OS-TERRAIN-06C1");
            var authored = AssetDatabase.LoadAssetAtPath<TerrainMap>(MapPath);
            if (authored == null)
            {
                var basis = Require<TerrainMap>(Depth + "/岩洞纵深.asset");
                var theme = CreateTheme();
                authored = CreateMap(basis, theme);
                AssetDatabase.CreateAsset(authored, MapPath);
            }
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(destinationScene) &&
                !AssetDatabase.CopyAsset(Depth + "/SC_CaveDepth.unity", destinationScene))
                throw new InvalidOperationException("无法在验证目录复制纵深样板。");

            var scene = SceneManager.GetSceneByPath(destinationScene);
            bool openedHere = !scene.IsValid() || !scene.isLoaded;
            var previous = SceneManager.GetActiveScene();
            if (openedHere) scene = EditorSceneManager.OpenScene(destinationScene, OpenSceneMode.Additive);
            try
            {
                var root = TerrainWorkshopScenes.Find(scene);
                if (!root) throw new InvalidOperationException("纵深样板缺少地形工坊根。");
                if (root.map == authored)
                {
                    // 已打开且有未保存编辑时，只把木桩改动放入同一编辑现场。
                    bool saveHere = openedHere || !scene.isDirty;
                    if (DisablePracticeDummy(scene) && saveHere && !EditorSceneManager.SaveScene(scene))
                        throw new InvalidOperationException("背景样板木桩修复保存失败。");
                    return;
                }
                if (!openedHere && scene.isDirty)
                    throw new InvalidOperationException("样板有未保存编辑，先保存或撤销后才能初始化。");
                if (root.map != Require<TerrainMap>(Depth + "/岩洞纵深.asset"))
                    throw new InvalidOperationException("此路径已被另一份作者地图使用。");

                root.map = authored;
                root.locked = root.frozen = false;
                var output = root.transform.Find(TerrainWorkshopBake.OutputName);
                if (output) UnityEngine.Object.DestroyImmediate(output.gameObject);
                var party = SceneComponent<CharacterControlCoordinator>(scene);
                for (int i = 0; i < party.Characters.Count; i++)
                {
                    var player = party.Characters[i].transform;
                    player.position = root.transform.TransformPoint(new Vector3(i * 1.6f, .08f, 0));
                    PrefabUtility.RecordPrefabInstancePropertyModifications(player);
                }
                ConfigureCamera(scene, root);
                DisablePracticeDummy(scene);
                TerrainWorkshopBake.Rebuild(root);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("背景样板保存失败。");
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                if (previous.IsValid() && previous.isLoaded && SceneManager.GetActiveScene() != previous)
                    SceneManager.SetActiveScene(previous);
            }
        }

        static bool DisablePracticeDummy(Scene scene)
        {
            var practice = scene.GetRootGameObjects().FirstOrDefault(go => go.name == "横版动作练习");
            var dummy = practice != null ? practice.transform.Find("击打木桩") : null;
            if (dummy == null || !dummy.gameObject.activeSelf) return false;
            Undo.RecordObject(dummy.gameObject, "停用连续岩洞继承的练习木桩");
            dummy.gameObject.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(dummy.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }

        static T Require<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("缺少样板资源 " + path);

        public static string MaterialCounts()
        {
            var parts = TerrainAssembly.Solve(Require<TerrainMap>(MapPath)).Parts
                .Where(p => p.Art && (p.BackgroundRegionId != null || p.BackgroundLandmarkId != null)).ToList();
            var rows = parts.GroupBy(p => p.Art).OrderBy(g => g.Key.name)
                .Select(g => $"{g.Key.name} {g.Select(p => p.Key).Distinct().Count()} 件 / {g.Count()} 片");
            return $"视觉实例 {parts.Select(p => p.Key).Distinct().Count()}；贴图 {parts.Select(p => p.Art.Image).Distinct().Count()}；绘制片 {parts.Count}\n" +
                string.Join("\n", rows);
        }

        static T SceneComponent<T>(Scene scene) where T : Component => scene.GetRootGameObjects()
            .SelectMany(go => go.GetComponentsInChildren<T>(true)).Single();

        static TerrainArt Art(string label, string file, string purpose, Rect crop = default)
        {
            var path = Folder + "/" + label + ".asset";
            var art = AssetDatabase.LoadAssetAtPath<TerrainArt>(path);
            if (art) return art;
            string source = Media + file + ".png";
            var texture = Require<Texture2D>(source);
            art = ScriptableObject.CreateInstance<TerrainArt>();
            art.theme = "遗迹岩洞";
            art.purpose = purpose;
            art.origin = source;
            art.texture = texture;
            art.crop = crop;
            AssetDatabase.CreateAsset(art, path);
            return art;
        }

        static TerrainBackgroundTheme CreateTheme()
        {
            var existing = AssetDatabase.LoadAssetAtPath<TerrainBackgroundTheme>(ThemePath);
            if (existing) return existing;
            var wall = Art("灰蓝砌面", "MvSpr_Env_Ruin_Wall_Only", "近背墙 · 顺向连续铺面");
            var column = Art("束箍长柱", "MvSpr_Env_Ruin_StoneStand_1st_0", "近柱列／石环承柱 · 底心承接");
            var farArcade = Art("双拱远墙", "MvEnv_Ruin_Bg00_0", "远处遗迹 · 单组轮廓");
            var farGallery = Art("缺跨远廊", "MvEnv_Ruin_Bg01_0", "远处遗迹 · 单组轮廓");
            var ring = Art("崩口圆环", "MvSpr_Env_Ruin_StoneStand_1st_4", "共享地标 · 顶部识别点");
            var theme = ScriptableObject.CreateInstance<TerrainBackgroundTheme>();
            theme.walls = new[]{wall};
            theme.columns = new[]{column};
            theme.distant = new[]{farArcade,farGallery};
            theme.landmark = ring;
            theme.wallSize = new Vector2(10.57f,14f);
            theme.columnSize = new Vector2(3.35f,12f);
            theme.distantSize = new Vector2(10,12);
            theme.airColor = new Color(.18f,.27f,.38f,1);
            theme.wallTint = new Color(.84f,.92f,1f,1);
            theme.columnTint = new Color(.76f,.86f,1f,1);
            theme.distantTint = new Color(.69f,.81f,1f,1);
            theme.landmarkArtBounds = new Rect(0,.49f,1,.51f);
            theme.landmarkParts = new[]{
                new TerrainBackgroundLandmarkPiece {art=column, normalizedBounds=new Rect(.338f,0,.324f,.63f)}
            };
            AssetDatabase.CreateAsset(theme, ThemePath);
            return theme;
        }

        static TerrainMap CreateMap(TerrainMap basis, TerrainBackgroundTheme theme)
        {
            var map = ScriptableObject.CreateInstance<TerrainMap>();
            map.kits = basis.kits.ToArray();
            map.library = basis.library;
            map.cellSize = basis.cellSize;
            map.scalePresetVersion = basis.scalePresetVersion;
            map.referencePixelsPerCell = basis.referencePixelsPerCell;
            map.collisionDepth = basis.collisionDepth;
            map.gameLens = JsonUtility.FromJson<SideViewMapLens>(JsonUtility.ToJson(basis.gameLens));
            map.layers = basis.layers.Select(layer => layer.Copy()).ToArray();
            foreach (var layer in map.layers)
            {
                layer.solo = false;
                layer.art = null;
            }
            // 这些开口属于背墙本身，整面墙和它的开口共同在玩法面的后方投影。
            var near = map.Layer(TerrainLayerKind.Near);
            near.spaceMode = TerrainSpaceMode.TrueDepth;
            near.localDepth = 3f;
            near.parallax = 0;
            var far = map.Layer(TerrainLayerKind.Far);
            far.spaceMode = TerrainSpaceMode.TrueDepth;
            far.localDepth = 12f;
            far.parallax = 0;
            var ground = new HashSet<TerrainPoint>();
            void Block(int x, int y, int w, int h)
            {
                for (int row = y; row < y+h; row++)
                    for (int col=x; col<x+w; col++) ground.Add(new TerrainPoint(col,row));
            }
            Block(-26,-10,102,6);     // 下穿折返阶梯的通道留足两个角色的净高。
            Block(-26,-4,73,4);
            Block(47,-4,3,3);
            Block(50,-4,3,2);
            Block(53,-4,3,1);
            Block(65,-4,8,2);        // 井底尽头转身进入折返上行。
            Block(66,-2,7,2);
            Block(-26,0,3,38);
            Block(73,0,3,38);
            Block(-26,8,35,5);       // 通道只在入口段收低，回环落点留净空。
            Block(12,14,28,2);       // 上层回廊，左端可落回通道出口。
            for (int step=1;step<=8;step++)
                Block(62-step*3,step*2-1,4,1);
            // 开口上沿随大厅升高；井顶保持通透。
            Block(12,29,30,2);
            Block(64,32,12,4);
            string kit = map.kits[0].Id;
            map.tiles = ground.OrderBy(p=>p.y).ThenBy(p=>p.x).Select(p=>new TerrainTile(p,kit)).ToList();

            map.background.enabled = true;
            map.background.id = "rock-cave-loop";
            map.background.theme = theme;
            var corridor = Region("entry", "入口低廊", TerrainBackgroundPreset.Corridor, new Rect(-55,-22,67,65), 197);
            var hall = Region("hall","大厅低窗",TerrainBackgroundPreset.Hall,new Rect(12,-22,31,36),233);
            hall.openings.Add(new Rect(21,.25f,18,13.5f));
            hall.landmarkIds.Add(Ring);
            var gallery = Region("gallery","高窗回廊",TerrainBackgroundPreset.Corridor,new Rect(12,14,31,29),211);
            gallery.openings.Add(new Rect(20,16,19,11.5f));
            gallery.landmarkIds.Add(Ring);
            var shaft = Region("shaft","折返竖井",TerrainBackgroundPreset.Shaft,new Rect(43,-22,58,65),269);
            shaft.openings.Add(new Rect(47,6,11,21));
            shaft.blanks.Add(new Rect(59,25,4,6));
            map.background.regions.AddRange(new[]{corridor,hall,shaft,gallery});
            map.background.landmarks.Add(new TerrainBackgroundLandmark{
                id=Ring,label="断环井柱",art=theme.landmark,bounds=new Rect(19,-7,22,37)
            });
            return map;
        }

        static TerrainBackgroundRegion Region(string id,string label,TerrainBackgroundPreset preset,Rect area,int seed)
            => new TerrainBackgroundRegion{id=id,label=label,preset=preset,bounds=area,seed=seed};

        static void ConfigureCamera(Scene scene,TerrainWorkshopRoot root)
        {
            var follow=SceneComponent<SideViewCameraFollow>(scene);
            var binding=new SerializedObject(follow);
            var slot=binding.FindProperty("profile");
            var path=Folder+"/连续岩洞镜头.asset";
            var profile=AssetDatabase.LoadAssetAtPath<SideViewCameraProfile>(path);
            if (!profile)
            {
                profile=UnityEngine.Object.Instantiate((SideViewCameraProfile)slot.objectReferenceValue);
                var fields=new SerializedObject(profile);
                float cell=root.map.cellSize;
                fields.FindProperty("worldBounds").rectValue=new Rect(-23*cell,-8*cell,96*cell,44*cell);
                fields.FindProperty("verticalOffset").floatValue=3f;
                fields.FindProperty("roomFraming").arraySize=0;
                fields.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(profile,path);
            }
            slot.objectReferenceValue=profile;
            binding.ApplyModifiedPropertiesWithoutUndo();
            var cam=follow.GetComponent<Camera>();
            cam.backgroundColor=root.map.background.theme.airColor;
            follow.transform.position=root.transform.TransformPoint(new Vector3(0,3,-root.map.gameLens.PlaneDistance));
        }
    }
}

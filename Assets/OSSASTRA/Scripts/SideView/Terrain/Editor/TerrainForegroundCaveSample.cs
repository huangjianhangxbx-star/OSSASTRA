/* 从已经保存的岩洞主样板进入近镜编辑与检查。 */
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainForegroundCaveSample
    {
        public const string Folder = "Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-06C2";
        public const string ScenePath = Folder + "/SC_CaveForeground.unity";
        public const string MapPath = Folder + "/岩洞近镜前景.asset";

        [MenuItem("OSSASTRA/地形工坊/打开近镜前景样板")]
        public static void Open()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            RequireExisting();
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                scene = EditorSceneManager.OpenScene(ScenePath);
            if (scene.path == ScenePath) TerrainWorkshopWindow.OpenForeground(TerrainWorkshopScenes.Find(scene));
        }

        [MenuItem("OSSASTRA/地形工坊/验证近镜前景")]
        public static void Validate()
        {
            RequireExisting();
            TerrainForegroundViewAcceptance.Run();
            Debug.Log(TerrainForegroundLayoutAcceptance.Run());
        }

        // 就地更新原有样板数据，并用同一场景文件保存派生绘制结果。
        public static void ApplySupportRevision()
        {
            Validate();
            var scene = SceneManager.GetActiveScene();
            if (Application.isBatchMode && !scene.isDirty && scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath);
            var map = AssetDatabase.LoadAssetAtPath<TerrainMap>(MapPath);
            var root = scene.path == ScenePath ? TerrainWorkshopScenes.Find(scene) : null;
            if (EditorApplication.isPlayingOrWillChangePlaymode || root == null || root.map != map ||
                root.locked || root.frozen || scene.isDirty || EditorUtility.IsDirty(map))
                throw new InvalidOperationException("需要打开已保存且可编辑的岩洞主样板，才能更新原有前景。");

            var previous = map.foreground;
            var hall = previous.regions.Single(region => region.id == "hall-roots");
            if (hall.supportArt != null)
            {
                ValidateSampleSupport(map);
                TerrainWorkshopBake.Rebuild(root);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("岩洞主样板没有保存成功。");
                return;
            }
            var leaves = previous.regions.Single(region => region.id == "route-leaves");
            if (hall.axisStart != new Vector2(-16, 21) || hall.axisEnd != new Vector2(50, 21) ||
                hall.choices.Count != 1 || hall.edits.Count != 0 || leaves.choices.Count != 0 || leaves.edits.Count != 0)
                throw new InvalidOperationException("岩洞前景已有人工作业，请在工坊内为现有布置指定承接件。");

            const string texturePath = "Assets/OSSASTRA/SideView/LocalMedia/NG-TERRAIN-01/MvEnv_Ruin_Platform_Joint2.png";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (texture == null)
                throw new InvalidOperationException("未找到岩洞主样板的承接石原图。");

            var draft = UnityEngine.Object.Instantiate(map);
            var cap = ScriptableObject.CreateInstance<TerrainArt>();
            cap.name = "洞檐承接石";
            cap.theme = "遗迹岩洞";
            cap.purpose = "垂根承接";
            cap.origin = texturePath;
            cap.texture = texture;
            bool saved = false;
            try
            {
                hall = draft.foreground.regions.Single(region => region.id == "hall-roots");
                leaves = draft.foreground.regions.Single(region => region.id == "route-leaves");
                var rootMaterial = draft.foreground.materials.Single(material => material.art == hall.choices.Single());
                var completeBush = draft.foreground.materials.Single(material =>
                    material.use == TerrainForegroundUse.Clusters && material.cutEdges == TerrainForegroundCut.None);
                rootMaterial.size = new Vector2(3.2f, 3.52f);
                rootMaterial.mirror = false;
                hall.axisStart = new Vector2(31, 15.2f);
                hall.axisEnd = new Vector2(40, 15.2f);
                hall.spacing = 10;
                hall.scaleRange = new Vector2(.94f, 1.04f);
                hall.supportArt = cap;
                draft.foreground.materials.Add(new TerrainForegroundMaterial
                {
                    art = cap, use = TerrainForegroundUse.None, size = new Vector2(5.6f, 1.98f),
                    supportOpaque = new Rect(.15f, .34f, .67f, .30f)
                });
                leaves.choices.Add(completeBush.art);
                ValidateSampleSupport(draft);

                AssetDatabase.AddObjectToAsset(cap, map);
                map.foreground = draft.foreground;
                EditorUtility.SetDirty(map);
                TerrainWorkshopBake.Rebuild(root);
                AssetDatabase.SaveAssetIfDirty(map);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("岩洞主样板没有保存成功。");
                saved = true;
                Debug.Log("近镜前景勘验通过。已就地更新岩洞主样板的一处承接根须和底部完整叶丛。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(draft);
                if (!saved)
                {
                    bool attached = AssetDatabase.Contains(cap);
                    map.foreground = previous;
                    UnityEngine.Object.DestroyImmediate(cap, attached);
                    if (attached)
                    {
                        EditorUtility.SetDirty(map);
                        AssetDatabase.SaveAssetIfDirty(map);
                    }
                }
            }
        }

        private static void ValidateSampleSupport(TerrainMap map)
        {
            var hall = map.foreground.regions.Single(region => region.id == "hall-roots");
            var parts = TerrainForegroundLayout.Solve(map, hall).Parts;
            if (parts.Count != 2 || parts.Count(part => part.ForegroundSupport) != 1 ||
                parts.Any(part => part.ForegroundCutEdges != TerrainForegroundCut.None) ||
                parts.Select(part => (part.LayerId, part.ForegroundStructureId)).Distinct().Count() != 1)
                throw new InvalidOperationException("垂根与承接石应当组成一个同层接头，且不留外露裁边。");
            var leaves = map.foreground.regions.Single(region => region.id == "route-leaves");
            var clusters = TerrainForegroundLayout.Solve(map, leaves).Parts;
            if (clusters.Count == 0 || clusters.Any(part => part.ForegroundCutEdges != TerrainForegroundCut.None))
                throw new InvalidOperationException("底部应使用完整轮廓的叶丛。");
        }

        private static void RequireExisting()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null ||
                AssetDatabase.LoadAssetAtPath<TerrainMap>(MapPath) == null)
                throw new InvalidOperationException("未找到现有岩洞工坊主样板，请检查场景和作者地图的路径。");
        }
    }
}

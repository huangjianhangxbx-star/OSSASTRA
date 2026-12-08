/* 验证混合受光预设不会改写作者环境，亮辅光和底光可分别恢复。 */
#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using Ossastra.Development.VoxelSurface;
using Ossastra.EnvironmentSimulation;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.WorldRendering.VoxelSurface
{
    public static class HybridVoxelSurfaceAcceptance
    {
        public static string CheckLoadedSceneIsolation()
        {
            Require(Application.isPlaying, "混合相机路由需在 Play 中验收。");
            var active = SceneManager.GetActiveScene();
            var bridges = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Where(scene => scene.isLoaded).SelectMany(scene => scene.GetRootGameObjects())
                .SelectMany(root => root.GetComponentsInChildren<SideViewHybridLighting>(true)).ToArray();
            Require(bridges.Length > 0 && SceneManager.sceneCount >= 2, "需要同时载入已保存的手绘场与混合实验场。");
            var bridgeProperty = typeof(SideViewRenderComparison).GetProperty("HybridLighting",
                BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var bridge in bridges)
            {
                var comparison = bridge.GetComponent<SideViewRenderComparison>();
                Require(comparison != null, "混合场的相机缺少横版比较组件。");
                bool isInActiveScene = bridge.gameObject.scene == active;
                var bound = bridgeProperty.GetValue(comparison) as SideViewHybridLighting;
                Require((bound == bridge) == isInActiveScene,
                    "混合相机在退出当前场景后仍能取得实验渲染和诊断路由。");
                var panel = bridge.GetComponent<VoxelSurfacePanel>();
                if (!isInActiveScene && panel != null)
                    Require(!panel.IsCapturingInput, "退出当前场景后，混合受光面板继续占用输入。");
                if (!isInActiveScene)
                    Require(bridge.LastLightContextFrame == -1 && bridge.LastSurfaceFrame == -1,
                        "退出当前场景后，混合相机没有归还实验渲染上下文。");
                var controls = bridge.GetComponent<SideViewOSLightControls>();
                var formalControls = FindFormalControls(bridge.gameObject.scene);
                Require(controls != null && formalControls != null, "两场均须取得 OSLight 控件。");
                var experimentalWorld = ReadWorldSettings(controls);
                var formalWorld = ReadWorldSettings(formalControls);
                Require(experimentalWorld != null && formalWorld != null && experimentalWorld != formalWorld,
                    "混合实验与手绘场共用了可变的 OSLight 成片参数。");
                bool formalBloom = formalWorld.bloom;
                bool previewBloom = experimentalWorld.bloom;
                try
                {
                    experimentalWorld.bloom = !formalBloom;
                    Require(formalWorld.bloom == formalBloom, "混合试调 Bloom 串改了手绘成片参数。");
                }
                finally { experimentalWorld.bloom = previewBloom; }
                var profiles = typeof(SideViewOSLightControls).GetField("profiles", BindingFlags.Instance | BindingFlags.NonPublic);
                var experimentalRoles = (SideViewOSLightSettings[])profiles.GetValue(controls);
                var formalRoles = (SideViewOSLightSettings[])profiles.GetValue(formalControls);
                Require(!experimentalRoles.Any(profile => profile != null && formalRoles.Contains(profile)),
                    "混合实验与手绘场共用了可变的 OSLight 角色参数。");
            }
            return active.name + " · 混合相机路由与输入隔离通过";
        }

        private static SideViewOSLightControls FindFormalControls(Scene experimentalScene) =>
            Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                .Where(scene => scene.isLoaded && scene != experimentalScene).SelectMany(scene => scene.GetRootGameObjects())
                .SelectMany(root => root.GetComponentsInChildren<SideViewOSLightControls>()).FirstOrDefault();

        private static SideViewOSLightSettings ReadWorldSettings(SideViewOSLightControls controls)
        {
            var property = typeof(SideViewOSLightControls).GetProperty("WorldSettings", BindingFlags.Instance | BindingFlags.NonPublic);
            return (SideViewOSLightSettings)property.GetValue(controls);
        }

        public static void CheckAuthoredScope(HybridVoxelSurfaceSession session)
        {
            Require(session != null && HybridVoxelSurfaceSave.TryScope(session.comparison, session, out _) &&
                session.referenceLook.hybridLighting?.dayCycle != null && session.referenceLook.Validate(out _),
                "混合受光的已保存场景、冷蓝参考或独立候选与默认路径未校验通过。");
        }

        [MenuItem("OSSASTRA/渲染/验证混合受光预设合同")]
        public static void Check()
        {
            var go = new GameObject("临时三维受光预设验收");
            go.SetActive(false);
            var day = ScriptableObject.CreateInstance<DayCycleProfileSO>();
            var privateDay = Object.Instantiate(day);
            try
            {
                var env = go.AddComponent<EnvironmentRoot>();
                env.dayCycle = day;
                var original = HybridVoxelLightingSettings.Read(env);
                var preset = original.Clone();
                preset.sunIntensity = .7f;
                preset.fillIntensity = 1.6f;
                preset.ambientIntensity = .4f;
                preset.manualSun = true;
                preset.sunAzimuth = 40f;
                preset.sunElevation = 25f;
                preset.Apply(env, privateDay);
                Require(env.dayCycle == privateDay && Mathf.Approximately(day.dayFillIntensity, .1f) &&
                    Mathf.Approximately(privateDay.dayFillIntensity, .16f), "补光改变了原档，或者没有改变实际环境使用的档。");
                Require(Mathf.Approximately(env.ambientMultiplier, .4f) && Mathf.Approximately(env.sunIntensityMultiplier, .7f) &&
                    env.manualSun && Mathf.Approximately(env.sunAzimuthDegrees, 40f), "补光串改了底光，或太阳未生效。");
                original.Apply(env, privateDay);
                Require(privateDay.dayFillIntensity == day.dayFillIntensity && Mathf.Approximately(env.ambientMultiplier, 1.99f),
                    "恢复参考后没有复原底光和独立补光。");
                preset.ambientIntensity = float.NaN;
                preset.fillIntensity = float.PositiveInfinity;
                preset.Sanitize();
                Require(float.IsFinite(preset.ambientIntensity) && float.IsFinite(preset.fillIntensity), "异常值进入环境预设。");
                Debug.Log("混合受光预设合同通过：补光、底光、太阳独立，原昼夜档未写。");
            }
            finally
            {
                Object.DestroyImmediate(privateDay);
                Object.DestroyImmediate(day);
                Object.DestroyImmediate(go);
            }
        }
        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
#endif

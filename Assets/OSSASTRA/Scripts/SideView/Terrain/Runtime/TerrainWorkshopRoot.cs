/* 场景的地图与显示材质入口。地图引用由工坊管理，冻结的派生物可在关闭工坊后直接载入。 */
using UnityEngine;
using Ossastra.Characters;
using Ossastra.WorldRendering.SideView;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainViewComparison { FlatBaseline, DepthOnly, DepthAndFocus }

    [DisallowMultipleComponent]
    public sealed class TerrainWorkshopRoot : MonoBehaviour
    {
        public TerrainMap map;
        [System.Serializable]
        public sealed class LayerContainer
        {
            public string layerId;
            public Transform parent;
        }

        [HideInInspector] public System.Collections.Generic.List<LayerContainer> layerContainers = new();
        public Transform ContainerFor(string id)
        {
            foreach (var entry in layerContainers)
                if (entry != null && entry.layerId == id && entry.parent && entry.parent.parent == transform)
                    return entry.parent;
            return null;
        }

        public Material cardMaterial;
        public bool locked, frozen;
        private SideViewCameraFollow boundCamera;
        private SideViewCameraFollow boundsCamera;
        private void UpdateCameraBounds()
        {
            var cam = Camera.main;
            SideViewCameraFollow follow = null;
            if (map != null && map.HasCameraBounds && cam != null && cam.gameObject.scene == gameObject.scene)
                cam.TryGetComponent(out follow);
            if (boundsCamera != null && boundsCamera != follow) boundsCamera.ReleaseMapBounds(transform);
            boundsCamera = follow;
            if (follow != null) follow.SetMapBounds(transform, map.cameraBounds);
        }
        private TerrainAtmosphere atmospherePreview;
        public TerrainAtmosphere EffectiveAtmosphere => atmospherePreview ?? map?.atmosphere;
        public void SetAtmospherePreview(TerrainAtmosphere candidate) => atmospherePreview = candidate;
        public void ClearAtmospherePreview() => atmospherePreview = null;

#if UNITY_EDITOR
        public void RegisterPreviewAtmosphere() => TerrainAtmosphereRuntime.Register(this);
        public void UnregisterPreviewAtmosphere() => TerrainAtmosphereRuntime.Unregister(this);
#endif
        private void OnEnable() => TerrainAtmosphereRuntime.Register(this);
        private SideViewMapLens boundLens;
        private SideViewLayerFocus previewFocus;
        private bool previousSuppression;
        public TerrainViewComparison Comparison { get; private set; } = TerrainViewComparison.DepthAndFocus;

        /// <summary>只对本根的生成画片及同场游戏相机作 Play 对照。作者数据始终保留。</summary>
        public void SetComparison(TerrainViewComparison mode)
        {
            if (!Application.isPlaying || mode == Comparison) return;
            Comparison = mode;
            foreach (var card in GetComponentsInChildren<TerrainWorkshopCardPolicy>(true))
                if (card.GetComponentInParent<TerrainWorkshopRoot>() == this)
                    card.SetFlatPreview(mode == TerrainViewComparison.FlatBaseline);
            if (mode == TerrainViewComparison.DepthAndFocus) RefreshFocusPreview();
            if (isActiveAndEnabled) Update();
        }

        private void RefreshFocusPreview()
        {
            var cam = Camera.main;
            var desired = Comparison != TerrainViewComparison.DepthAndFocus && cam != null &&
                cam.gameObject.scene == gameObject.scene && cam.TryGetComponent<SideViewCameraFollow>(out _) ?
                cam.GetComponent<SideViewLayerFocus>() : null;
            if (desired == previewFocus) return;
            if (previewFocus != null) previewFocus.SetPreviewSuppressed(previousSuppression);
            previewFocus = desired;
            if (previewFocus == null) return;
            previousSuppression = previewFocus.PreviewSuppressed;
            previewFocus.SetPreviewSuppressed(true);
        }

        private void Update()
        {
            UpdateCameraBounds();
            if (Comparison != TerrainViewComparison.DepthAndFocus) RefreshFocusPreview();
            var lens = map != null ? map.gameLens : null;
            if (lens == null || !lens.enabled || Comparison == TerrainViewComparison.FlatBaseline)
            {
                if (boundCamera != null) UnbindCamera();
                return;
            }
            if (boundCamera != null && boundLens == lens && boundCamera.isActiveAndEnabled) return;
            UnbindCamera();
            var cam = Camera.main;
            if (cam == null || cam.gameObject.scene != gameObject.scene ||
                !cam.TryGetComponent(out SideViewCameraFollow follow) || !follow.isActiveAndEnabled) return;
            boundCamera = follow;
            boundLens = lens;
            follow.BindMapLens(transform, lens);
        }

        private void OnDisable()
        {
            if (boundsCamera != null) boundsCamera.ReleaseMapBounds(transform);
            boundsCamera = null;
            TerrainAtmosphereRuntime.Unregister(this);
            ClearAtmospherePreview();
            SetComparison(TerrainViewComparison.DepthAndFocus);
            UnbindCamera();
        }

        private void UnbindCamera()
        {
            if (boundCamera != null) boundCamera.ReleaseMapLens(transform);
            boundCamera = null;
            boundLens = null;
        }
    }
}

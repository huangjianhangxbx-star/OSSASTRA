/* 渲染图层的视差与 OSLight 响应。镜头检查复用相同的视差位移，碰撞和作者坐标保持固定。 */
using Ossastra.Characters;
using Ossastra.WorldRendering.SideView;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [DefaultExecutionOrder(2000)]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class TerrainWorkshopCardPolicy : MonoBehaviour
    {
        private static readonly int AceResponse = Shader.PropertyToID("_SideViewAceSurfaceResponse");
        [SerializeField] private float parallax;
        [SerializeField] private float lightResponse;
        [SerializeField] private Vector2 referenceCameraPosition;
        [SerializeField] private string decorGroupId;
        [SerializeField] private string outputLayerId;
        [SerializeField] private TerrainFocusGroup focusGroup;
        public TerrainFocusGroup FocusGroup => focusGroup;
        public string DecorGroupId => decorGroupId;
        public string LayerId => outputLayerId;
        public float Parallax => parallax;
        public bool IsRuntimeTerrainCard { get; internal set; }
        public static SideViewComparisonCardCatalog.Entry Describe(TerrainLayerKind layer, float light, Renderer renderer, Material source = null)
        {
            var material = source ? source : renderer.sharedMaterial;
            bool far = layer == TerrainLayerKind.Far;
            bool below = TerrainMap.BelowActors(layer);
            return new SideViewComparisonCardCatalog.Entry(renderer, material, below, far, false, true,
                far ? -1 : 0, below ? 1 : 0, .22f * light, Vector4.one, material.shader.name, SurfaceKind(layer));
        }
        internal static string SurfaceKind(TerrainLayerKind layer) => layer switch
        {
            TerrainLayerKind.Far => "FarBackground",
            TerrainLayerKind.Middle or TerrainLayerKind.Near => "NearBackground",
            TerrainLayerKind.Body => "Ground",
            TerrainLayerKind.Border => "Structure",
            _ => "Decoration"
        };
        private Camera view;
        private Transform mapRoot;
        private Vector3 authorPosition;
        private bool previewFlattened;
        private float beforePreviewZ;

        public void SetFlatPreview(bool flatten)
        {
            if (flatten == previewFlattened) return;
            var position = transform.localPosition;
            if (flatten)
            {
                if (position.z == 0f) return;
                beforePreviewZ = position.z;
            }
            position.z = flatten ? 0f : beforePreviewZ;
            transform.localPosition = position;
            previewFlattened = flatten;
        }

        public void Configure(float authoredParallax, float authoredLight, Vector2 referencePosition = default, string groupId = null,
            string layerId = null, TerrainFocusGroup focus = TerrainFocusGroup.Sharp)
            => (parallax, lightResponse, referenceCameraPosition, decorGroupId, outputLayerId, focusGroup) =
                (authoredParallax, Mathf.Clamp01(authoredLight), referencePosition, groupId, layerId, focus);

        internal static Vector2 ParallaxOffset(Transform root, Vector3 cameraPosition, float response, Vector2 referencePosition)
            => ((Vector2)root.InverseTransformPoint(cameraPosition) - referencePosition) * response;

        private void Awake()
        {
            var renderer = GetComponent<MeshRenderer>();
            var root = GetComponentInParent<TerrainWorkshopRoot>();
            var layer = root != null && root.map != null ? root.map.Layer(outputLayerId) : null;
            if (layer != null) renderer.sortingLayerName = TerrainLayer.SortingName(layer.kind);
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetFloat(AceResponse, lightResponse);
            renderer.SetPropertyBlock(block);
            authorPosition = transform.localPosition;
            mapRoot = root == null ? null : root.transform;
            if (root != null && root.Comparison == TerrainViewComparison.FlatBaseline) SetFlatPreview(true);
        }

        private void LateUpdate()
        {
            if (Mathf.Approximately(parallax, 0) || mapRoot == null) return;
            if (view == null) view = Camera.main;
            if (view == null || view.GetComponent<SideViewCameraFollow>() == null) return;
            var offset = ParallaxOffset(mapRoot, view.transform.position, parallax, referenceCameraPosition);
            transform.localPosition = authorPosition + (Vector3)offset;
        }
    }
}


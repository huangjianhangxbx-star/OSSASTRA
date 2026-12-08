/* 氛围相机查找及正反变换。沿现有真实纵深或人工视差二选一。 */
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainAtmosphereRuntime
    {
        private static readonly HashSet<TerrainWorkshopRoot> Roots = new HashSet<TerrainWorkshopRoot>();

        internal static void Register(TerrainWorkshopRoot root) => Roots.Add(root);
        internal static void Unregister(TerrainWorkshopRoot root) => Roots.Remove(root);

        public static TerrainWorkshopRoot Find(Camera camera) => Find(camera, requireAtmosphere: true);

        internal static TerrainWorkshopRoot Find(Camera camera, bool requireAtmosphere)
        {
            if (camera == null || camera.cameraType != CameraType.Game) return null;
            foreach (var root in Roots)
                if (root != null && root.isActiveAndEnabled && root.gameObject.scene == camera.gameObject.scene &&
                    (requireAtmosphere ? root.EffectiveAtmosphere?.enabled == true : root.map != null)) return root;
            return null;
        }

        public static Matrix4x4 Plane(TerrainWorkshopRoot root, TerrainAtmosphereSpace space, Camera camera)
        {
            if (root == null) return Matrix4x4.identity;
            var layer = space == TerrainAtmosphereSpace.Far ? root.map?.Layer(TerrainLayerKind.Far) : null;
            Vector2 shift = Vector2.zero;
            if (layer?.spaceMode == TerrainSpaceMode.LegacyParallax && camera != null &&
                camera.TryGetComponent<Ossastra.Characters.SideViewCameraFollow>(out _))
                shift = (Vector2)root.transform.InverseTransformPoint(camera.transform.position) * layer.parallax;
            float depth = root.Comparison == TerrainViewComparison.FlatBaseline ? 0 : layer?.DisplayDepth(false) ?? 0;
            return TerrainLayerSpace.DisplayMatrix(root.transform, depth, shift);
        }
    }
}

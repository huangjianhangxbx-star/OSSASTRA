/* 记录实际游戏镜头的投影状态，供近镜画幅、裁边和离线书签检查使用。 */
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed class TerrainForegroundView
    {
        private readonly Ray[] rays;
        private readonly Matrix4x4 cameraSpace;
        private readonly Matrix4x4 clipSpace;
        private readonly float near, far;

        internal Vector3 Position { get; }
        internal Matrix4x4 Projection { get; }
        internal float Aspect { get; }
        internal bool MatchesFraming(Camera camera) => camera &&
            camera.projectionMatrix == Projection && Mathf.Approximately(camera.aspect, Aspect) &&
            Mathf.Approximately(camera.nearClipPlane, near) && Mathf.Approximately(camera.farClipPlane, far);

        internal TerrainForegroundView(Camera camera)
        {
            Position = camera.transform.position;
            Projection = camera.projectionMatrix;
            Aspect = camera.aspect;
            near = camera.nearClipPlane;
            far = camera.farClipPlane;
            cameraSpace = camera.worldToCameraMatrix;
            clipSpace = Projection * cameraSpace;
            rays = new[]
            {
                camera.ViewportPointToRay(new Vector3(0, 0)),
                camera.ViewportPointToRay(new Vector3(1, 0)),
                camera.ViewportPointToRay(new Vector3(1, 1)),
                camera.ViewportPointToRay(new Vector3(0, 1))
            };
        }

        internal bool TryFootprint(Matrix4x4 display, out Vector2[] corners)
        {
            corners = new Vector2[rays.Length];
            for (int i = 0; i < rays.Length; i++)
            {
                if (!TerrainLayerSpace.TryAuthorPoint(display, rays[i], out corners[i])) return false;
                if (Depth(display.MultiplyPoint3x4(corners[i])) > far) return false;
            }
            return true;
        }

        internal bool IsTooNear(Vector3 world) => Depth(world) < near;

        internal bool SeesEdge(Matrix4x4 display, Vector2 a, Vector2 b)
        {
            Vector3 start = display.MultiplyPoint3x4(a), end = display.MultiplyPoint3x4(b);
            float startDepth = Depth(start), endDepth = Depth(end);
            var first = clipSpace * new Vector4(start.x, start.y, start.z, 1);
            var last = clipSpace * new Vector4(end.x, end.y, end.z, 1);
            float tMin = 0, tMax = 1;
            return Clip(startDepth - near, endDepth - near, ref tMin, ref tMax)
                && Clip(far - startDepth, far - endDepth, ref tMin, ref tMax)
                && Clip(first.w + first.x, last.w + last.x, ref tMin, ref tMax)
                && Clip(first.w - first.x, last.w - last.x, ref tMin, ref tMax)
                && Clip(first.w + first.y, last.w + last.y, ref tMin, ref tMax)
                && Clip(first.w - first.y, last.w - last.y, ref tMin, ref tMax);
        }

        internal static IEnumerable<(Vector2 start, Vector2 end)> CutSegments(TerrainPart part)
        {
            // A/B/C/D 是作者平面上的左下、左上、右上、右下。
            var edges = part.ForegroundCutEdges;
            if ((edges & TerrainForegroundCut.Left) != 0) yield return (part.A, part.B);
            if ((edges & TerrainForegroundCut.Right) != 0) yield return (part.C, part.D);
            if ((edges & TerrainForegroundCut.Top) != 0) yield return (part.B, part.C);
            if ((edges & TerrainForegroundCut.Bottom) != 0) yield return (part.D, part.A);
        }

        private float Depth(Vector3 world) => -cameraSpace.MultiplyPoint3x4(world).z;

        private static bool Clip(float start, float end, ref float tMin, ref float tMax)
        {
            if (start < 0 && end < 0) return false;
            if (start < 0) tMin = Mathf.Max(tMin, start / (start - end));
            if (end < 0) tMax = Mathf.Min(tMax, start / (start - end));
            return tMin <= tMax;
        }
    }
}

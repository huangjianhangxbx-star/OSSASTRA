/* 验证近镜平面和真正的游戏视口是否使用同一坐标，包含人为裁边负例。 */
using System;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal static class TerrainForegroundViewAcceptance
    {
        internal static void Run()
        {
            var preview = new PreviewRenderUtility();
            try
            {
                var camera = preview.camera;
                camera.transform.position = new Vector3(3, 2, -12);
                camera.enabled = false;
                camera.aspect = 16f / 9;
                camera.fieldOfView = 24;
                camera.nearClipPlane = .3f;
                camera.farClipPlane = 60;
                var shot = new TerrainForegroundView(camera);
                var display = Matrix4x4.Translate(new Vector3(2, -1, -5));
                if (!shot.TryFootprint(display, out var corners))
                    throw new InvalidOperationException("在合法近镜纵深没有计算到视域。");
                foreach (var corner in corners)
                {
                    var uv = camera.WorldToViewportPoint(display.MultiplyPoint3x4(corner));
                    if (Mathf.Abs(Mathf.Abs(uv.x - .5f) - .5f) > .001f ||
                        Mathf.Abs(Mathf.Abs(uv.y - .5f) - .5f) > .001f)
                        throw new InvalidOperationException("视域没有落在真实视口的四角。");
                }
                if (!shot.SeesEdge(display, new Vector2(0, 3), new Vector2(3, 3)) ||
                    shot.SeesEdge(display, new Vector2(50, 50), new Vector2(52, 50)))
                    throw new InvalidOperationException("裁边检查没有区分画幅内外。");
                var tooNear = Matrix4x4.Translate(new Vector3(2, -1, -11.9f));
                if (shot.TryFootprint(tooNear, out _) || !shot.IsTooNear(tooNear.MultiplyPoint3x4(Vector3.zero)))
                    throw new InvalidOperationException("近裁剪前的平面被错误地判为可见。");
            }
            finally
            {
                preview.Cleanup();
            }
        }
    }
}

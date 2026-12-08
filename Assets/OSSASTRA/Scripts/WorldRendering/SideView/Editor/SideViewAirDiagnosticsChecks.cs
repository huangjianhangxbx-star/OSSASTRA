#if UNITY_EDITOR
using System;
using Ossastra.WorldRendering.SideView;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView.Editor
{
    public static class SideViewAirDiagnosticsChecks
    {
        public static string VerifyRanges()
        {
            var probe = new GameObject("Atmosphere compare geometry") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var camera = probe.AddComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 2;
                camera.aspect = 1;
                camera.transform.position = new Vector3(0, 0, -10);
                var effect = new SideViewAirDiagnostics.LocalArea("薄空气", Matrix4x4.TRS(
                    new Vector3(1, 0, 1), Quaternion.Euler(0, 0, 30), new Vector3(2, 1, 1)), false, true);
                Require(effect.IsOnScreen(camera), "In-view atmospheric card");
                Require(effect.ContainsProjection(camera, new Vector3(1, 0, 0)), "The actor projects into a visible air card");
                Require(!effect.ContainsProjection(camera, new Vector3(-1, 0, 0)), "Global draw count does not imply actor coverage");
                camera.transform.position = new Vector3(-6, 0, -10);
                Require(!effect.IsOnScreen(camera), "An offscreen draw is not an in-view effect");

                camera.transform.position = new Vector3(0, 0, -10);
                camera.orthographic = false;
                camera.fieldOfView = 28;
                var lamp = new SideViewAirDiagnostics.LocalArea("联动灯", Matrix4x4.Scale(new Vector3(2, 2, 1)), true, true);
                Require(lamp.ContainsProjection(camera, Vector3.zero), "The authored lamp reaches the actor");
                Require(!lamp.ContainsProjection(camera, new Vector3(.9f, .9f, 0)), "Corners of the lamp quad are outside the round light");
                return "6 independent air/light geometry checks passed";
            }
            finally { UnityEngine.Object.DestroyImmediate(probe); }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif

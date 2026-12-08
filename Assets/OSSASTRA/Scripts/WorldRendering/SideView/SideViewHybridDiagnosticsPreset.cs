using System;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    public enum SideViewHybridDiagnosticView { Shaded, Albedo, Normals, Direct, Shadow, Coverage, Depth }

    [Serializable]
    public sealed class SideViewHybridDiagnostics
    {
        public SideViewHybridDiagnosticView view;
        public bool key = true, fill = true, local = true, shadows = true;
        public Vector3 keyAngle, localOffset;
        public bool roleLights = true, roleEdges = true;
        public bool spot = true, groundMask = true, air = true, beams = true, grade = true;

        internal int VoxelDiagnostic => view switch
        {
            SideViewHybridDiagnosticView.Albedo => 1,
            SideViewHybridDiagnosticView.Normals => 2,
            SideViewHybridDiagnosticView.Direct => 3,
            SideViewHybridDiagnosticView.Shadow => 7,
            _ => 0
        };
    }

    public sealed class SideViewHybridDiagnosticsPreset : ScriptableObject
    {
        public SideViewHybridDiagnostics settings = new();
    }
}

/* 混合洞穴的独立照明预设。补光只改环境根消费的私有昼夜副本。 */
using System;
using Ossastra.EnvironmentSimulation;
using UnityEngine;

namespace Ossastra.WorldRendering.VoxelSurface
{
    [Serializable]
    public sealed class HybridVoxelLightingSettings
    {
        public DayCycleProfileSO dayCycle;
        public bool manualSun;
        public float sunAzimuth = 135f, sunElevation = 45f;
        public float sunIntensity = 1f, fillIntensity = 1f, ambientIntensity = 1f;
        public float indoorAmbient = 1f, shadowStrength = .85f, sunTemperatureOffset;
        public EnvironmentContribution contribution = EnvironmentContribution.Combined;

        public static HybridVoxelLightingSettings Read(EnvironmentRoot root)
        {
            if (root == null) return null;
            return new HybridVoxelLightingSettings
            {
                dayCycle = root.dayCycle, manualSun = root.manualSun,
                sunAzimuth = root.sunAzimuthDegrees, sunElevation = root.sunElevationDegrees,
                sunIntensity = root.sunIntensityMultiplier, ambientIntensity = root.ambientMultiplier,
                indoorAmbient = root.indoorAmbientScale, shadowStrength = root.shadowStrength,
                sunTemperatureOffset = root.sunTemperatureOffset, contribution = root.contribution
            };
        }

        public HybridVoxelLightingSettings Clone() => (HybridVoxelLightingSettings)MemberwiseClone();

        public void Sanitize()
        {
            sunAzimuth = Mathf.Repeat(Finite(sunAzimuth, 135), 360);
            sunElevation = Mathf.Clamp(Finite(sunElevation, 45), -89, 89);
            sunIntensity = Mathf.Clamp(Finite(sunIntensity, 1), 0, 8);
            fillIntensity = Mathf.Clamp(Finite(fillIntensity, 1), 0, 8);
            ambientIntensity = Mathf.Clamp(Finite(ambientIntensity, 1), 0, 8);
            indoorAmbient = Mathf.Clamp01(Finite(indoorAmbient, 1));
            shadowStrength = Mathf.Clamp01(Finite(shadowStrength, .85f));
            sunTemperatureOffset = Mathf.Clamp(Finite(sunTemperatureOffset, 0), -5500, 33500);
            if (!Enum.IsDefined(typeof(EnvironmentContribution), contribution))
                contribution = EnvironmentContribution.Combined;
        }

        public void Apply(EnvironmentRoot root, DayCycleProfileSO privateDay)
        {
            if (root == null || dayCycle == null || privateDay == null || privateDay == dayCycle) return;
            Sanitize();
            privateDay.dayFillIntensity = dayCycle.dayFillIntensity * fillIntensity;
            privateDay.nightFillIntensity = dayCycle.nightFillIntensity * fillIntensity;
            root.dayCycle = privateDay;
            ApplyControls(root);
        }

        internal void ApplyControls(EnvironmentRoot root)
        {
            root.manualSun = manualSun;
            root.sunAzimuthDegrees = sunAzimuth;
            root.sunElevationDegrees = sunElevation;
            root.sunIntensityMultiplier = sunIntensity;
            root.ambientMultiplier = ambientIntensity;
            root.indoorAmbientScale = indoorAmbient;
            root.shadowStrength = shadowStrength;
            root.sunTemperatureOffset = sunTemperatureOffset;
            root.contribution = contribution;
            root.RefreshNow();
        }

        private static float Finite(float value, float fallback) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
    }
}

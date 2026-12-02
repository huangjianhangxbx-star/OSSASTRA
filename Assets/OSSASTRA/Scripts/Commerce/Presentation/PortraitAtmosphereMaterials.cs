using System.Collections.Generic;
using Spine.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Ossastra.Commerce.Presentation
{
    // These are the template materials of this portrait instance. Spine still assigns atlas
    // textures, slot geometry, clipping, and the materials of new submesh CanvasRenderers.
    internal sealed class PortraitAtmosphereMaterials
    {
        private static readonly int Response = Shader.PropertyToID("_SvPortraitResponse");
        private static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        private readonly Dictionary<Material, Material> instances = new();
        private readonly MaskableGraphic target;
        private readonly SkeletonGraphic spine;
        private readonly Material normal, additive, multiply, screen;
        private Shader variant;
        private bool adapted;
        private Vector4 weights;

        internal PortraitAtmosphereMaterials(MaskableGraphic targetGraphic)
        {
            target = targetGraphic;
            spine = targetGraphic as SkeletonGraphic;
            normal = targetGraphic.material;
            if (spine != null)
            {
                additive = spine.additiveMaterial;
                multiply = spine.multiplyMaterial;
                screen = spine.screenMaterial;
            }
        }

        internal void Update(PortraitAtmosphereResponse settings)
        {
            var next = settings.Weights;
            if (next.Equals(weights)) return;
            weights = next;
            if (next == Vector4.zero)
            {
                Restore();
                return;
            }

            if (!adapted)
            {
                variant = Resources.Load<Shader>(spine != null ? "PortraitAtmosphereSpine" : "PortraitAtmosphereImage");
                if (variant == null || !variant.isSupported) return;
                target.material = Adapt(normal);
                if (spine != null)
                {
                    spine.additiveMaterial = Adapt(additive);
                    spine.multiplyMaterial = Adapt(multiply);
                    spine.screenMaterial = Adapt(screen);
                    spine.SetMaterialDirty();
                }
                adapted = true;
            }
            foreach (var m in instances.Values) m.SetVector(Response, weights);
            // MaskableGraphic can cache a stencil derivative. Each adapted template belongs
            // to this view, so derivatives of these templates also have isolated strength.
            UpdateDerivative(target.materialForRendering);
            if (spine != null && spine.allowMultipleCanvasRenderers)
                foreach (var renderer in spine.canvasRenderers)
                    if (renderer != null && renderer.materialCount > 0) UpdateDerivative(renderer.GetMaterial(0));
        }

        private void UpdateDerivative(Material material)
        {
            if (material != null && material.shader == variant) material.SetVector(Response, weights);
        }

        private Material Adapt(Material source)
        {
            if (source == null) return null;
            if (instances.TryGetValue(source, out var known)) return known;
            var name = source.shader.name;
            bool twoColor = name.Contains(" Tint Black");
            BlendMode src = BlendMode.One, dst = BlendMode.OneMinusSrcAlpha;
            if (spine != null)
            {
                switch (name.Replace(" Tint Black", ""))
                {
                    case "Spine/SkeletonGraphic": break;
                    case "Spine/SkeletonGraphic Additive": dst = BlendMode.One; break;
                    case "Spine/SkeletonGraphic Multiply": src = BlendMode.DstColor; break;
                    case "Spine/SkeletonGraphic Screen": dst = BlendMode.OneMinusSrcColor; break;
                    default: return source;
                }
            }
            else if (name != "UI/Default") return source;

            var material = new Material(variant);
            material.CopyPropertiesFromMaterial(source);
            material.shaderKeywords = source.shaderKeywords;
            material.name = "交互立绘调色 · " + source.name;
            material.hideFlags = HideFlags.HideAndDontSave;
            if (spine != null)
            {
                material.SetInt(SrcBlend, (int)src);
                material.SetInt(DstBlend, (int)dst);
                if (twoColor) material.EnableKeyword("_SV_PORTRAIT_TINT_BLACK");
            }
            material.SetVector(Response, weights);
            instances.Add(source, material);
            return material;
        }

        private void Restore()
        {
            if (!adapted) return;
            if (target != null) target.material = normal;
            if (spine != null)
            {
                spine.additiveMaterial = additive;
                spine.multiplyMaterial = multiply;
                spine.screenMaterial = screen;
                spine.SetMaterialDirty();
            }
            adapted = false;
        }

        internal void Release()
        {
            Restore();
            foreach (var material in instances.Values) Object.Destroy(material);
            instances.Clear();
            weights = Vector4.zero;
        }
    }
}

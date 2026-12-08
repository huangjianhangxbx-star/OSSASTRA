/* 脚本：CharacterUprightDepth
 * 功能：由CharacterRoot显式Prepare身体与左右独立Spine的竖直环境深度；不改变屏幕XY。
 * 边界：无Update/LateUpdate、输入/动作/移动、研究场路径；不写Mesh、alpha、骨架、原Material或MPB。
 * 协作：公开CustomMaterialOverride按原key包住既有effective材质；正式Mesh回执接住同帧新装备。
 * 生命周期：自有override/slot条件归还；外部接管不抢回；普通摄像机Begin/End只切自有uniform。
 */
using System;
using System.Collections.Generic;
using Ossastra.Characters.ViewSpace;
using Spine.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Ossastra.Characters.Rendering
{
    [DisallowMultipleComponent]
    public sealed class CharacterUprightDepth : MonoBehaviour, ICharacterVisualDepth
    {
        [Tooltip("显式本角色身体SkeletonRenderer；不扫描命名对象。")]
        public SkeletonRenderer bodySkeleton;
        public Shader depthPlaneShader;
        public Shader spinePmaShader;
        public Shader spriteDepthShader;
        public Shader opaqueCoverageShader;
        public bool sideViewTransparent;

        private readonly List<SourceBinding> sources = new List<SourceBinding>(3);
        private readonly List<Camera> renderingCameras = new List<Camera>(2);
        private readonly SpriteUprightDepthMaterialBinding spriteBinding = new SpriteUprightDepthMaterialBinding();
        private readonly List<Renderer> equippedRenderers = new List<Renderer>();
        private readonly HashSet<SkeletonRenderer> equippedSpines = new HashSet<SkeletonRenderer>();
        private readonly HashSet<SpriteRenderer> equippedSprites = new HashSet<SpriteRenderer>();
        private readonly List<SpriteRenderer> releasedSprites = new List<SpriteRenderer>();
        private readonly Dictionary<SpriteRenderer, SpriteUprightDepthMaterialBinding> weaponSpriteBindings =
            new Dictionary<SpriteRenderer, SpriteUprightDepthMaterialBinding>();
        private readonly SideViewSpineSampling sideViewSampling = new SideViewSpineSampling();
        private Transform actor;
        private CharacterEquipmentSpineView equipment;
        private CharacterEquipmentView spriteEquipment;
        private Camera gameplayCamera;
        private Shader sideViewAceSpine, sideViewAceSprite;
        private Texture2D sideViewAceStraightAtlas;
        private bool prepared, callbacksBound, disposed, statusDirty;
        private float nextStatusTime;
        private static readonly int Foot = Shader.PropertyToID("_VisualDepthFoot");
        private static readonly int Normal = Shader.PropertyToID("_VisualDepthNormal");
        private static readonly int Enabled = Shader.PropertyToID("_VisualDepthEnabled");
        private const string SideViewSpineShader = "Ossastra/Characters/SideViewSpine";
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");

        public string LastResult { get; private set; } = "未初始化";
        public int BoundSourceCount => sources.Count;
        public int OwnedVariantCount
        {
            get
            {
                int count = spriteBinding.OwnedMaterialCount;
                foreach (var binding in weaponSpriteBindings.Values) count += binding.OwnedMaterialCount;
                for (int i = 0; i < sources.Count; ++i) count += sources[i].entries.Count;
                return count;
            }
        }
        public int OwnedCoverageMaterialCount
        { get { int count=0; for(int i=0;i<sources.Count;++i)count+=sources[i].coverage.OwnedMaterialCount;return count; } }
        public Camera PreparedCamera => prepared ? gameplayCamera : null;
        internal string SideViewSamplingStatus => !sideViewSampling.Enabled ? "原始采样" :
            sideViewSampling.ActiveCount == 0 ? "原始采样 · 当前图集尚未就绪或不兼容" :
            $"候选 A · 三线性 {sideViewSampling.ActiveCount} 页 · LOD {sideViewSampling.Bias:0.##}";
        public bool OwnsRenderer(Renderer renderer)
        { for(int i=0;i<sources.Count;++i)if(sources[i].coverage.OwnsRenderer(renderer))return true;return false; }

        public void Initialize(Transform owner)
        {
            Dispose();
            if (owner == null || owner != transform)
                throw new ArgumentException("显示深度模块必须位于其CharacterRoot本体。", nameof(owner));
            actor = owner;
            equipment = owner.GetComponent<CharacterEquipmentSpineView>();
            spriteEquipment = owner.GetComponent<CharacterEquipmentView>();
            disposed = false;
            statusDirty = true;
            LastResult = "已初始化；等待根Prepare";
        }

        // Only the existing owner changes its materials. The camera calls this before freezing the MPB offset.
        internal void SetSideViewAceMaterial(bool useAce, Shader spine, Shader sprite, Texture2D verifiedStraightAtlas = null)
        {
            if (!sideViewTransparent && sideViewAceSpine == null) return;
            Shader selectedSpine = useAce && sideViewTransparent ? spine : null;
            Shader selectedSprite = useAce && sideViewTransparent ? sprite : null;
            Texture2D selectedAtlas = selectedSpine != null ? verifiedStraightAtlas : null;
            if (sideViewAceSpine == selectedSpine && sideViewAceSprite == selectedSprite &&
                sideViewAceStraightAtlas == selectedAtlas) return;
            sideViewAceSpine = selectedSpine;
            sideViewAceSprite = selectedSprite;
            sideViewAceStraightAtlas = selectedAtlas;

            foreach (var binding in sources)
            {
                CheckOwnership(binding);
                for (int index = binding.entries.Count - 1; index >= 0; --index)
                {
                    var entry = binding.entries[index];
                    Shader target = SelectShader(entry.effective);
                    if (target == null)
                    {
                        ReleaseEntry(binding, entry);
                        binding.entries.RemoveAt(index);
                    }
                    else if (entry.variant.shader != target) entry.variant.shader = target;
                }
                Reconcile(binding);
            }
            spriteBinding.SetRequestedShader(SelectedSpriteShader);
            foreach (var binding in weaponSpriteBindings.Values) binding.SetRequestedShader(SelectedSpriteShader);
            SetCameraMode(renderingCameras.Count == 0 ? null : renderingCameras[renderingCameras.Count - 1]);
        }

        private Shader SelectedSpriteShader => sideViewAceSprite != null ? sideViewAceSprite : spriteDepthShader;

        internal void SetSideViewSampling(bool enable, float lodBias)
        {
            enable &= sideViewTransparent;
            if (sideViewSampling.Enabled == enable && (!enable || sideViewSampling.Bias == lodBias)) return;
            sideViewSampling.Configure(enable, lodBias);
            SetCameraMode(renderingCameras.Count == 0 ? null : renderingCameras[renderingCameras.Count - 1]);
            if (!enable) sideViewSampling.Clear();
        }

        public void Prepare(Camera camera)
        {
            if (disposed || actor == null || !isActiveAndEnabled || !actor.gameObject.activeInHierarchy)
            { Suspend(); return; }
            if (camera == null || camera.cameraType != CameraType.Game || !camera.isActiveAndEnabled)
            { Suspend(); LastResult = "没有有效GameplayCamera；原深度"; return; }
            if (bodySkeleton == null || !bodySkeleton.transform.IsChildOf(actor))
            { Suspend(); LastResult = "需要本角色显式bodySkeleton；原深度"; return; }

            // 装备端口显式登记所属渲染器。常态复用缓存，不扫描任何场景或武器层级。
            equippedRenderers.Clear();
            equippedSpines.Clear();
            equippedSprites.Clear();
            equipment?.AppendRenderers(equippedRenderers);
            foreach (var member in equippedRenderers)
            {
                if (member == null) continue;
                if (member is SpriteRenderer weaponSprite) equippedSprites.Add(weaponSprite);
                if (member.TryGetComponent<SkeletonRenderer>(out var skeleton) && skeleton != bodySkeleton)
                    equippedSpines.Add(skeleton);
            }
            for (int i = sources.Count - 1; i >= 0; --i)
            {
                var source = sources[i].source;
                if (source == null || source != bodySkeleton && !equippedSpines.Contains(source))
                { Release(sources[i]); sources.RemoveAt(i); statusDirty = true; }
            }
            KeepSource(bodySkeleton);
            foreach (var skeleton in equippedSpines) KeepSource(skeleton);
            RefreshWeaponSpriteDepth();
            spriteBinding.Bind(spriteEquipment == null ? null : spriteEquipment.PresentedRenderer, actor, SelectedSpriteShader);
            statusDirty |= gameplayCamera != camera || !prepared;
            gameplayCamera = camera;
            prepared = true;
            BindCallbacks();
            SetCameraMode(null);
            RefreshStatus();
        }

        private void RefreshWeaponSpriteDepth()
        {
            releasedSprites.Clear();
            foreach (var pair in weaponSpriteBindings)
            {
                if (pair.Key != null && equippedSprites.Contains(pair.Key)) continue;
                pair.Value.Dispose();
                releasedSprites.Add(pair.Key);
            }
            foreach (var sprite in releasedSprites) weaponSpriteBindings.Remove(sprite);
            foreach (var sprite in equippedSprites)
            {
                if (!weaponSpriteBindings.TryGetValue(sprite, out var binding))
                    weaponSpriteBindings.Add(sprite, binding = new SpriteUprightDepthMaterialBinding());
                // 已被武器端口限定的实例可离手。其生命仍归当前 actor 的装备端口。
                binding.Bind(sprite, sprite.transform, SelectedSpriteShader);
            }
        }

        private SourceBinding FindSource(ISkeletonRenderer renderer)
        {
            for (int i = 0; i < sources.Count; ++i)
                if (ReferenceEquals(sources[i].source, renderer)) return sources[i];
            return null;
        }

        private void KeepSource(SkeletonRenderer source)
        {
            if (source == null || source.gameObject.scene != actor.gameObject.scene ||
                (source == bodySkeleton ? !source.transform.IsChildOf(actor) : !equippedSpines.Contains(source))) return;
            var binding = FindSource(source);
            if (binding == null)
            {
                var renderer = source.GetComponent<MeshRenderer>();
                if (renderer == null) return;
                binding = new SourceBinding { source = source, renderer = renderer, overrides = source.CustomMaterialOverride, meshReady = MeshReady };
                sources.Add(binding);
                source.OnMeshAndMaterialsUpdated += binding.meshReady;
                Reconcile(binding);
                statusDirty = true;
            }
            else
            {
                bool changed = CheckOwnership(binding);
                if (changed || binding.data != source.skeletonDataAsset) Reconcile(binding);
            }
            SyncOriginalProperties(binding, false);
            if(binding.coverageShader!=opaqueCoverageShader)
            {
                binding.coverage.Suspend();binding.coverageShader=opaqueCoverageShader;
                if(opaqueCoverageShader!=null)
                    binding.coverage.Bind(binding.renderer, source == bodySkeleton ? actor : source.transform, opaqueCoverageShader);
            }
            if(opaqueCoverageShader!=null)binding.coverage.Synchronize();
        }

        private void MeshReady(ISkeletonRenderer renderer)
        {
            if (!prepared || disposed) return;
            var binding = FindSource(renderer);
            if (binding == null || binding.source == null || binding.renderer == null) return;
            bool changed = CheckOwnership(binding) || binding.data != binding.source.skeletonDataAsset;
            // GetSharedMaterials(List)复用容量；仅正式hook/真实材质变化读写slot，不在Prepare每帧分配sharedMaterials数组。
            binding.renderer.GetSharedMaterials(binding.slots);
            for (int i = 0; i < binding.slots.Count && !changed; ++i)
            {
                var material = binding.slots[i];
                if (material == null || IsKnownSlot(binding, material)) continue;
                if (!binding.unsupported.Contains(material)) changed = true;
            }
            if (changed) Reconcile(binding);
            else AssignOwnedSlots(binding, true);
            if(binding.coverageShader!=null)binding.coverage.Synchronize();
            SetCameraMode(renderingCameras.Count == 0 ? null : renderingCameras[renderingCameras.Count - 1]);
        }

        private static bool IsKnownSlot(SourceBinding binding, Material material)
        {
            for (int i = 0; i < binding.entries.Count; ++i)
            {
                var entry = binding.entries[i];
                if (entry.variant == material || entry.effective == material || entry.original == material) return true;
            }
            if (binding.blocked.Contains(material)) return true;
            foreach (var original in binding.blocked)
                if (binding.overrides.TryGetValue(original, out var replacement) && replacement == material) return true;
            return false;
        }

        private bool CheckOwnership(SourceBinding binding)
        {
            bool changed = false;
            for (int i = binding.entries.Count - 1; i >= 0; --i)
            {
                var entry = binding.entries[i];
                bool foreign = !binding.overrides.TryGetValue(entry.original, out var current) || current != entry.variant;
                bool sourceShaderChanged = entry.effective == null || entry.effective.shader != entry.sourceShader;
                if (!foreign && !sourceShaderChanged) continue;
                if (foreign) binding.blocked.Add(entry.original);
                ReleaseEntry(binding, entry);
                binding.entries.RemoveAt(i);
                changed = true;
            }
            statusDirty |= changed;
            return changed;
        }

        private static void AddKey(SourceBinding binding, Material material)
        {
            if (material != null && binding.keySet.Add(material)) binding.keys.Add(material);
        }

        private static void CollectOriginalKeys(SourceBinding binding)
        {
            binding.keys.Clear(); binding.keySet.Clear();
            var data = binding.source.skeletonDataAsset;
            if (data != null)
            {
                for (int i = 0; i < data.atlasAssets.Length; ++i)
                {
                    var atlas = data.atlasAssets[i];
                    if (atlas != null) foreach (var material in atlas.Materials) AddKey(binding, material);
                }
                var blends = data.blendModeMaterials;
                if (blends != null)
                {
                    for (int i = 0; i < blends.additiveMaterials.Count; ++i) AddKey(binding, blends.additiveMaterials[i].material);
                    for (int i = 0; i < blends.multiplyMaterials.Count; ++i) AddKey(binding, blends.multiplyMaterials[i].material);
                    for (int i = 0; i < blends.screenMaterials.Count; ++i) AddKey(binding, blends.screenMaterials[i].material);
                }
            }
            // 先完成持久scratch收集，再改字典；不在字典枚举期间写入。
            foreach (var pair in binding.overrides) AddKey(binding, pair.Key);
        }

        private Shader SelectShader(Material source)
        {
            if (source == null || source.shader == null) return null;
            string name = source.shader.name;
            // 同一张 Spine 源材质可直接配置横版法线，运行时仍进入现有材质托管。
            if (sideViewTransparent && name == SideViewSpineShader)
                return sideViewAceSpine != null ? sideViewAceSpine : source.shader;
            if (sideViewAceSpine != null && (name == "Ossastra/MapResearch/DepthPlane" ||
                name == "Spine/Skeleton" || TryPmaSlotBlend(name, out _, out _)))
                return sideViewAceSpine;
            if (name == "Ossastra/MapResearch/DepthPlane")
                return depthPlaneShader != null && depthPlaneShader.isSupported ? depthPlaneShader : null;
            if (source.shader.name == "Spine/Skeleton")
                return spinePmaShader != null && spinePmaShader.isSupported ? spinePmaShader : null;
            return null;
        }

        private static bool TryPmaSlotBlend(string shader, out BlendMode source, out BlendMode destination)
        {
            source = BlendMode.One;
            destination = BlendMode.OneMinusSrcAlpha;
            switch (shader)
            {
                case "Spine/Blend Modes/Skeleton PMA Additive": destination = BlendMode.One; return true;
                case "Spine/Blend Modes/Skeleton PMA Multiply": source = BlendMode.DstColor; return true;
                case "Spine/Blend Modes/Skeleton PMA Screen": destination = BlendMode.OneMinusSrcColor; return true;
                default: return false;
            }
        }

        private static Entry FindEntry(SourceBinding binding, Material original)
        {
            for (int i = 0; i < binding.entries.Count; ++i)
                if (binding.entries[i].original == original) return binding.entries[i];
            return null;
        }

        private void Reconcile(SourceBinding binding)
        {
            CheckOwnership(binding);
            CollectOriginalKeys(binding);
            for (int i = 0; i < binding.keys.Count; ++i)
            {
                var original = binding.keys[i];
                if (binding.blocked.Contains(original) || FindEntry(binding, original) != null) continue;
                bool hadPrior = binding.overrides.TryGetValue(original, out var prior);
                var effective = hadPrior ? prior : original;
                var shader = SelectShader(effective);
                if (shader == null) { binding.unsupported.Add(original); if (effective != null) binding.unsupported.Add(effective); continue; }
                binding.unsupported.Remove(original); binding.unsupported.Remove(effective);
                var variant = new Material(shader) { name = effective.name + " [Actor visual depth]", hideFlags = HideFlags.HideAndDontSave };
                binding.entries.Add(new Entry { original = original, effective = effective, sourceShader = effective.shader, prior = prior, hadPrior = hadPrior, variant = variant });
                binding.overrides[original] = variant;
                var touched = binding.source.CustomMaterialOverride;
            }
            binding.data = binding.source.skeletonDataAsset;
            SyncOriginalProperties(binding, true);
            AssignOwnedSlots(binding, false);
            statusDirty = true;
        }

        private void SyncOriginalProperties(SourceBinding binding, bool force)
        {
            float now = Time.realtimeSinceStartup;
            if (!force && now < binding.nextPropertySync) return;
            binding.nextPropertySync = now + .25f;
            for (int i = 0; i < binding.entries.Count; ++i)
            {
                var entry = binding.entries[i];
                if (entry.effective == null || entry.variant == null) continue;
                entry.variant.CopyPropertiesFromMaterial(entry.effective);
                entry.variant.renderQueue = sideViewTransparent ? (int)RenderQueue.Transparent : entry.effective.renderQueue;
                if (sideViewTransparent && entry.variant.HasProperty("_SideViewCutout"))
                    entry.variant.SetFloat("_SideViewCutout", entry.sourceShader.name == "Ossastra/MapResearch/DepthPlane" ? 1 : 0);
                if (sideViewAceSpine != null && entry.variant.shader == sideViewAceSpine)
                {
                    bool hasSeparateSlotBlend = TryPmaSlotBlend(entry.sourceShader.name, out var src, out var dst);
                    entry.variant.SetFloat("_AceSlotTint", hasSeparateSlotBlend ? 1f : 0f);
                    entry.variant.SetFloat("_AceSourceBlend", (float)src);
                    entry.variant.SetFloat("_AceDestinationBlend", (float)dst);
                    // Match an author-verified atlas by identity, even if its old source metadata reports PMA.
                    bool verifiedStraight = sideViewAceStraightAtlas != null &&
                        entry.effective.GetTexture("_MainTex") == sideViewAceStraightAtlas;
                    if (verifiedStraight) entry.variant.SetFloat("_PmaInput", 0f);
                    if (verifiedStraight || entry.effective.IsKeywordEnabled("_STRAIGHT_ALPHA_INPUT")) entry.variant.EnableKeyword("_STRAIGHT_ALPHA_INPUT");
                    else entry.variant.DisableKeyword("_STRAIGHT_ALPHA_INPUT");
                }
                entry.variant.SetFloat(Enabled, 0);
            }
        }

        private static void AssignOwnedSlots(SourceBinding binding, bool alreadyRead)
        {
            AssignOwnedSlots(binding, binding.renderer, alreadyRead);
            var separator = binding.source != null ? binding.source.GetComponent<SkeletonRenderSeparator>() : null;
            if (separator == null || !separator.isActiveAndEnabled) return;
            foreach (var part in separator.partsRenderers)
                if (part != null) AssignOwnedSlots(binding, part.MeshRenderer, false);
        }

        private static void AssignOwnedSlots(SourceBinding binding, MeshRenderer renderer, bool alreadyRead)
        {
            if (renderer == null) return;
            if (!alreadyRead) renderer.GetSharedMaterials(binding.slots);
            bool changed = false;
            for (int i = 0; i < binding.slots.Count; ++i)
                for (int j = 0; j < binding.entries.Count; ++j)
                {
                    var entry = binding.entries[j];
                    if (binding.slots[i] != entry.effective && binding.slots[i] != entry.original) continue;
                    if (!binding.overrides.TryGetValue(entry.original, out var mapped) || mapped != entry.variant) continue;
                    binding.slots[i] = entry.variant; changed = true; break;
                }
            if (changed) renderer.SetSharedMaterials(binding.slots);
        }

        private void RefreshStatus()
        {
            float now = Time.realtimeSinceStartup;
            if (!statusDirty && now < nextStatusTime) return;
            nextStatusTime = now + .25f;
            statusDirty = false;
            int rejected = 0;
            for (int i = 0; i < sources.Count; ++i) rejected += sources[i].unsupported.Count + sources[i].blocked.Count;
            LastResult = "身体/装备源 " + sources.Count + "，自有变体 " + OwnedVariantCount +
                (rejected == 0 ? "；等待GameplayCamera" : "；保留原深度的未知/外部占用材质 " + rejected);
        }

        private void BindCallbacks()
        {
            if (callbacksBound) return;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            callbacksBound = true;
        }
        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        { renderingCameras.Add(camera); SetCameraMode(camera); }
        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            for(int i=0;i<sources.Count;++i)sources[i].coverage.EndCamera(camera);
            if (renderingCameras.Count > 0 && renderingCameras[renderingCameras.Count - 1] == camera)
                renderingCameras.RemoveAt(renderingCameras.Count - 1);
            else renderingCameras.Clear();
            SetCameraMode(renderingCameras.Count == 0 ? null : renderingCameras[renderingCameras.Count - 1]);
        }
        private void SetCameraMode(Camera camera)
        {
            bool active = prepared && actor != null && camera != null && camera == gameplayCamera;
            var normal = active ? Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up) : Vector3.forward;
            active &= normal.sqrMagnitude > .000001f;
            if (active) normal.Normalize();
            var foot = actor == null ? Vector3.zero : actor.position;
            bool sample = active && sideViewSampling.Enabled;
            if (sample) sideViewSampling.Begin();
            for (int i = 0; i < sources.Count; ++i)
                for (int j = 0; j < sources[i].entries.Count; ++j)
                {
                    var entry = sources[i].entries[j];
                    var variant = entry.variant;
                    if (variant == null) continue;
                    if (entry.samplingBound || sample && sources[i].source == bodySkeleton &&
                        entry.effective != null && entry.effective.HasProperty(MainTex) &&
                        variant.shader.name == SideViewSpineShader)
                    {
                        var original = entry.effective == null ? null : entry.effective.GetTexture(MainTex);
                        var selected = sample ? sideViewSampling.Resolve(original) : original;
                        if (variant.GetTexture(MainTex) != selected) variant.SetTexture(MainTex, selected);
                        entry.samplingBound = selected != original;
                    }
                    variant.SetVector(Foot, foot); variant.SetVector(Normal, normal); variant.SetFloat(Enabled, active ? 1 : 0);
                }
            if (sample) sideViewSampling.End();
            spriteBinding.SetCameraMode(active,foot,normal);
            foreach (var binding in weaponSpriteBindings.Values) binding.SetCameraMode(active, foot, normal);
            for(int i=0;i<sources.Count;++i)
                sources[i].coverage.BeginCamera(camera,active?gameplayCamera:null,foot,normal);
        }

        public void Suspend()
        {
            prepared = false; gameplayCamera = null;
            sideViewAceSpine = null; sideViewAceSprite = null;
            sideViewAceStraightAtlas = null;
            if (callbacksBound)
            {
                RenderPipelineManager.beginCameraRendering -= BeginCamera;
                RenderPipelineManager.endCameraRendering -= EndCamera;
                callbacksBound = false;
            }
            renderingCameras.Clear();
            for (int i = sources.Count - 1; i >= 0; --i) Release(sources[i]);
            sources.Clear();
            sideViewSampling.Configure(false, 0);
            sideViewSampling.Clear();
            spriteBinding.Suspend();
            foreach (var binding in weaponSpriteBindings.Values) binding.Dispose();
            weaponSpriteBindings.Clear();
            equippedRenderers.Clear();
            equippedSpines.Clear();
            equippedSprites.Clear();
            releasedSprites.Clear();
            LastResult = "已归还自有显示深度；原材质/原深度";
        }

        private static void ReleaseEntry(SourceBinding binding, Entry entry)
        {
            Material restore = entry.hadPrior ? entry.prior : entry.original;
            bool hasCurrent = binding.overrides.TryGetValue(entry.original, out var current);
            bool owns = entry.variant != null && hasCurrent && current == entry.variant;
            if (owns)
            {
                if (entry.hadPrior) binding.overrides[entry.original] = entry.prior;
                else binding.overrides.Remove(entry.original);
                if (binding.source != null) { var touched = binding.source.CustomMaterialOverride; }
            }
            else restore = hasCurrent ? current : entry.original;
            bool changed = RestoreOwnedSlots(binding, binding.renderer, entry.variant, restore);
            var separator = binding.source != null ? binding.source.GetComponent<SkeletonRenderSeparator>() : null;
            if (separator != null)
                foreach (var part in separator.partsRenderers)
                    if (part != null) changed |= RestoreOwnedSlots(binding, part.MeshRenderer, entry.variant, restore);
            if (changed && binding.source != null) { var touched = binding.source.CustomMaterialOverride; }
            if (entry.variant != null)
            {
                entry.variant.SetFloat(Enabled, 0);
                if (Application.isPlaying) Object.Destroy(entry.variant); else Object.DestroyImmediate(entry.variant);
            }
        }

        private static bool RestoreOwnedSlots(SourceBinding binding, MeshRenderer renderer, Material variant, Material restore)
        {
            if (renderer == null || variant == null) return false;
            renderer.GetSharedMaterials(binding.slots);
            bool changed = false;
            for (int i = 0; i < binding.slots.Count; ++i)
                if (binding.slots[i] == variant) { binding.slots[i] = restore; changed = true; }
            if (changed) renderer.SetSharedMaterials(binding.slots);
            return changed;
        }

        private static void Release(SourceBinding binding)
        {
            if (!ReferenceEquals(binding.source, null)) binding.source.OnMeshAndMaterialsUpdated -= binding.meshReady;
            binding.coverage.Dispose();
            for (int i = binding.entries.Count - 1; i >= 0; --i) ReleaseEntry(binding, binding.entries[i]);
            binding.entries.Clear();
        }
        public void Dispose() { Suspend(); spriteBinding.Dispose();actor = null; equipment = null; spriteEquipment=null;disposed = true; }
        private void OnDisable() { Suspend(); }
        private void OnDestroy() { Dispose(); }

        private sealed class SourceBinding
        {
            public SkeletonRenderer source;
            public MeshRenderer renderer;
            public SkeletonDataAsset data;
            public Dictionary<Material, Material> overrides;
            public SkeletonRendererDelegate meshReady;
            public float nextPropertySync;
            public Shader coverageShader;
            public readonly CharacterOpaqueCoverage coverage=new CharacterOpaqueCoverage();
            public readonly List<Entry> entries = new List<Entry>(4);
            public readonly List<Material> slots = new List<Material>(4);
            public readonly List<Material> keys = new List<Material>(8);
            public readonly HashSet<Material> keySet = new HashSet<Material>();
            public readonly HashSet<Material> blocked = new HashSet<Material>();
            public readonly HashSet<Material> unsupported = new HashSet<Material>();
        }
        private sealed class Entry
        {
            public Material original, effective, prior, variant;
            public Shader sourceShader;
            public bool hadPrior, samplingBound;
        }
    }
}

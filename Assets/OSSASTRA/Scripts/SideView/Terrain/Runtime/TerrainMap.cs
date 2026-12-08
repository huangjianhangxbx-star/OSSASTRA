/*
 * 可序列化的地图作者数据和程序编辑入口。
 * 占位格是实体权威，套件规则、图层及人工覆盖分别保存；实际网格与碰撞由场景适配生成。
 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainLayerKind { Far, Middle, Near, Body, Border, Decor, Foreground, Atmosphere, RearDecor, FrontDecor }
    public enum TerrainSpaceMode { LegacyParallax, GameplayPlane, TrueDepth }
    public enum TerrainFocusGroup { Sharp, Far, Near }
    public enum TerrainPresentation { Sprite2D, Mesh3D }

    [Serializable]
    public sealed class TerrainLayer
    {
        public TerrainLayerKind kind;
        public string id;
        public string Id => string.IsNullOrEmpty(id) ? TerrainMap.DefaultLayerId(kind) : id;
        public TerrainLayer Copy()
        {
            var clone = (TerrainLayer)MemberwiseClone();
            clone.orderDepths = orderDepths?.ToArray();
            clone.meshRules = CopyMeshRules(meshRules);
            return clone;
        }
        public void CopyDrawingFrom(TerrainLayer source)
        {
            order = source.order;
            light = source.light;
            spaceMode = source.spaceMode;
            localDepth = source.localDepth;
            orderDepths = source.orderDepths?.ToArray();
            focusGroup = source.focusGroup;
            blurRadius1080 = source.blurRadius1080;
            worldAmbientResponse = source.worldAmbientResponse;
            parallax = TerrainMap.IsDecorSide(kind) ? 0 : source.parallax;
            art = source.art;
            library = source.library;
            presentation = source.presentation;
            meshRules = CopyMeshRules(source.meshRules);
            meshAtmosphere = source.meshAtmosphere;
        }
        public static string SortingName(TerrainLayerKind kind) => kind switch
        {
            TerrainLayerKind.Far => "远景背景",
            TerrainLayerKind.Middle or TerrainLayerKind.Near => "场景结构",
            TerrainLayerKind.Foreground => "前景遮挡",
            TerrainLayerKind.Atmosphere => "画面氛围",
            _ => "地形表面"
        };
        public string label;
        public bool visible = true, locked, solo;
        public int order;
        public float parallax, light = 1;
        // Zero-valued LegacyParallax preserves serialized maps authored before depth settings.
        public TerrainSpaceMode spaceMode;
        public float localDepth;
        [Serializable]
        private struct OrderDepth
        {
            public int offset;
            public float z;
        }
        [SerializeField] private OrderDepth[] orderDepths = Array.Empty<OrderDepth>();
        public bool HasOrderDepth(int offset) =>
            orderDepths != null && Array.Exists(orderDepths, entry => entry.offset == offset);
        public float DecorationDepth(int offset)
        {
            if (orderDepths != null)
                foreach (var entry in orderDepths)
                    if (entry.offset == offset) return entry.z;
            return localDepth - offset * .5f;
        }
        public void SetOrderDepth(int offset, float? depth)
        {
            var entries = (orderDepths ?? Array.Empty<OrderDepth>()).Where(entry => entry.offset != offset);
            if (depth.HasValue) entries = entries.Append(new OrderDepth { offset = offset, z = depth.Value });
            orderDepths = entries.ToArray();
        }
        public TerrainFocusGroup focusGroup;
        [Range(0, 1)] public float worldAmbientResponse = 1f;
        public bool overrideFxLighting, lockFx;
        [Range(0,1)] public float fxLighting = 1;
        public float blurRadius1080 = -1f; // Existing maps inherit their authored focus until edited.
        public bool SupportsDepth => kind != TerrainLayerKind.Body && kind != TerrainLayerKind.Border;
        // A terrain decoration family's support determines its authored XY and survives re-solving.
        // The front/back decoration layers own its display plane, including their corner pieces.
        private bool UsesLayerDepth(bool attached) => spaceMode == TerrainSpaceMode.TrueDepth && SupportsDepth &&
            (!attached || TerrainMap.IsDecorSide(kind));
        public float DisplayDepth(bool attached) => UsesLayerDepth(attached) ? localDepth : 0;
        public TerrainFocusGroup DisplayFocus(bool attached) => UsesLayerDepth(attached) ? focusGroup : TerrainFocusGroup.Sharp;
        public TerrainLibrary library;
        public TerrainArt art;
        public TerrainPresentation presentation;
        public TerrainMeshRule[] meshRules = Array.Empty<TerrainMeshRule>();
        public bool meshAtmosphere = true;
        private static TerrainMeshRule[] CopyMeshRules(TerrainMeshRule[] rules) =>
            rules?.Where(rule => rule != null).Select(rule => rule.Copy()).ToArray() ?? Array.Empty<TerrainMeshRule>();
    }

    [Serializable]
    public sealed class TerrainOverride
    {
        public float jointLength, jointSource;
        public bool useStraight;
        public string key;
        public TerrainArt art;
        public bool locked;
        public TerrainRule rule;
    }

    [Serializable]
    public sealed class TerrainStamp
    {
        public string id;
        public TerrainArt art;
        public TerrainLayerKind layer;
        public string layerId;
        public Vector2 position, size;
        public string anchor;
        public bool locked;
    }

    public sealed class TerrainMap : ScriptableObject
    {
        [SerializeField] private int schemaVersion = 1;
        [HideInInspector] public Rect cameraBounds;
        public bool HasCameraBounds => cameraBounds.width > 0 && cameraBounds.height > 0;
        public float cellSize = 1, collisionDepth = 3;
        // Zero identifies maps created before scale presets. Their saved grid is authoritative.
        public int scalePresetVersion, referencePixelsPerCell;
        public List<TerrainTile> tiles = new List<TerrainTile>();
        [InspectorName("地形主题")] public TerrainMapTheme theme;
        public TerrainKit[] kits = Array.Empty<TerrainKit>();
        public List<TerrainOverride> overrides = new List<TerrainOverride>();
        public List<TerrainPieceEdit> pieceEdits = new List<TerrainPieceEdit>();
        public List<TerrainMeshEdit> meshEdits = new List<TerrainMeshEdit>();
        public List<TerrainStamp> stamps = new List<TerrainStamp>();
        [InspectorName("本图指定素材库")] public TerrainLibrary sourceLibraryOverride;
        public TerrainLayer[] layers = CreateLayers();
        public Ossastra.Characters.SideViewMapLens gameLens = new Ossastra.Characters.SideViewMapLens();
        public TerrainLibrary library;
        public List<TerrainDecorGroup> decorGroups = new List<TerrainDecorGroup>();
        public TerrainBackground background = new TerrainBackground();
        public TerrainAtmosphere atmosphere = new TerrainAtmosphere();
        public TerrainForeground foreground = new TerrainForeground();
        public TerrainModificationConfig modification = new TerrainModificationConfig();

        public int SchemaVersion => schemaVersion;
        public TerrainKit Kit(string id) => kits.FirstOrDefault(kit => kit != null && kit.Id == id);
        public TerrainGrid Read() => new TerrainGrid(tiles);
        public const string RearDecorId = "decor:rear", FrontDecorId = "decor:front";
        public static string DefaultLayerId(TerrainLayerKind kind) => kind switch
        {
            TerrainLayerKind.Far => "terrain:Far",
            TerrainLayerKind.Middle => "terrain:Middle",
            TerrainLayerKind.Near => "terrain:Near",
            TerrainLayerKind.Body => "terrain:Body",
            TerrainLayerKind.Border => "terrain:Border",
            TerrainLayerKind.Decor => "terrain:Decor",
            TerrainLayerKind.Foreground => "terrain:Foreground",
            TerrainLayerKind.Atmosphere => "terrain:Atmosphere",
            TerrainLayerKind.RearDecor => RearDecorId,
            TerrainLayerKind.FrontDecor => FrontDecorId,
            _ => "terrain:" + kind
        };

        public static bool IsDecorSide(TerrainLayerKind kind) => kind == TerrainLayerKind.RearDecor || kind == TerrainLayerKind.FrontDecor;
        public static bool BelowActors(TerrainLayerKind kind) => kind == TerrainLayerKind.Far || kind == TerrainLayerKind.Middle ||
            kind == TerrainLayerKind.Near || kind == TerrainLayerKind.Body || kind == TerrainLayerKind.Border ||
            kind == TerrainLayerKind.Decor || IsDecorSide(kind);

        public TerrainLayer Layer(string id)
        {
            if (layers == null || string.IsNullOrEmpty(id)) return null;
            foreach (var layer in layers)
                if (layer != null && layer.Id == id) return layer;
            return null;
        }
        public TerrainLayer Layer(TerrainLayerKind kind) => Layer(DefaultLayerId(kind));
        public TerrainLayer Layer(TerrainLayerKind kind, string id) => string.IsNullOrEmpty(id) ? Layer(kind) : Layer(id);
        public bool UsesMesh(TerrainLayerKind kind, string id = null) =>
            Layer(kind, id)?.presentation == TerrainPresentation.Mesh3D;
        public IEnumerable<IGrouping<string, TerrainLayer>> LayerIdConflicts() =>
            (layers ?? Array.Empty<TerrainLayer>()).Where(layer => layer != null).GroupBy(layer => layer.Id)
                .Where(group => group.Count() > 1);

        public TerrainLayer PreviewLayerDefault(TerrainLayer target) =>
            library?.LayerDefault(target.Id) ?? (target.Id == PropLayerId ? NewPropLayer() : null) ?? CreateLayers().First(layer => layer.kind == target.kind);

        // Only the new-map command imports missing theme sublayers. Existing maps opt in per layer.
        public void ApplyLayerDefaultsToNewMap(TerrainPresentation? presentation = null)
        {
            if (library == null) return;
            foreach (var preset in library.LayerDefaults)
            {
                if (presentation.HasValue && preset.presentation != presentation.Value) continue;
                var target = Layer(preset.Id);
                if (target != null) target.CopyDrawingFrom(preset);
                else layers = layers.Append(preset).ToArray();
            }
        }
        public TerrainLayer DecorLayer(TerrainDecorGroup group) => group == null ? null :
            Layer(group.Foreground ? TerrainLayerKind.Foreground : TerrainLayerKind.Decor, group.outputLayerId);
        public bool Visible(TerrainLayerKind kind) => Visible(Layer(kind));
        public bool Visible(TerrainLayer layer) => layer != null && layer.visible &&
            (layer.solo || !layers.Any(item => item != null && item.solo && item.visible));

        // Called inside an authoring transaction. Opening a map only reads the legacy slot.
        public bool EnsureDecorLayers()
        {
            bool changed = false;
            layers ??= Array.Empty<TerrainLayer>();
            var used = new HashSet<string>();
            foreach (var layer in layers)
            {
                if (layer == null) continue;
                // Earlier maps addressed the first occurrence of a kind. Keep that target
                // and give any additional legacy occurrence its own identity.
                string key = layer.Id;
                if (!used.Add(key)) { key = Guid.NewGuid().ToString("N"); used.Add(key); }
                if (key == layer.id) continue;
                layer.id = key;
                changed = true;
            }
            if (Layer(RearDecorId) == null || Layer(FrontDecorId) == null)
            {
                var missing = CreateLayers().Where(l => IsDecorSide(l.kind) && Layer(l.Id) == null);
                layers = layers.Concat(missing).ToArray();
                changed = true;
            }
            foreach (var stamp in stamps ?? Enumerable.Empty<TerrainStamp>())
                if (stamp != null && string.IsNullOrEmpty(stamp.layerId) && Layer(stamp.layer) is TerrainLayer target)
                { stamp.layerId = target.Id; changed = true; }
            foreach (var group in decorGroups ?? Enumerable.Empty<TerrainDecorGroup>())
                if (group != null && string.IsNullOrEmpty(group.outputLayerId) && DecorLayer(group) is TerrainLayer target)
                { group.outputLayerId = target.Id; changed = true; }
            return changed;
        }

        public TerrainLayer AddDecorSublayer(TerrainLayer source)
        {
            if (source == null || !IsDecorSide(source.kind) || !layers.Contains(source))
                throw new ArgumentException("请选择本地图的地形修饰层。", nameof(source));
            var created = source.Copy();
            created.id = Guid.NewGuid().ToString("N");
            created.label = source.label + " " + (layers.Count(l => l != null && l.kind == source.kind) + 1);
            created.visible = true;
            created.locked = created.solo = false;
            var siblings = layers.Where(l => l != null && l.kind == source.kind).ToArray();
            int last = siblings.Max(l => l.order);
            created.order = last < (source.kind == TerrainLayerKind.RearDecor ? -25 : -1) ? last + 1 : last;
            var list = layers.ToList();
            list.Insert(list.LastIndexOf(siblings.Last()) + 1, created);
            layers = list.ToArray();
            return created;
        }

        /// <summary>程序和画笔共享批量改格事务，成功后才替换原作者数据。</summary>
        public bool Edit(Func<TerrainGrid, bool> apply)
        {
            var draft = Read();
            if (!apply(draft)) return false;
            var next = draft.Tiles.OrderBy(tile => tile.point.y).ThenBy(tile => tile.point.x).ToList();
            tiles = next;
            return true;
        }

        public static TerrainLayer[] CreateLayers() => new[]
        {
            NewLayer(TerrainLayerKind.Far, "远景底层", -62, .04f, .30f),
            NewLayer(TerrainLayerKind.Middle, "中景结构", -48, .02f, .45f),
            NewLayer(TerrainLayerKind.Near, "近背景", -35, 0, .55f),
            NewLayer(TerrainLayerKind.RearDecor, "地形后装饰", -28, 0, .85f),
            NewLayer(TerrainLayerKind.Body, "地形主体", -24, 0, 0),
            NewLayer(TerrainLayerKind.Border, "轮廓饰边", -22, 0, 1),
            NewLayer(TerrainLayerKind.Decor, "附着装饰", -20, 0, .85f),
            NewLayer(TerrainLayerKind.FrontDecor, "地形前装饰", -18, 0, .85f),
            NewPropLayer(),
            NewLayer(TerrainLayerKind.Foreground, "前景遮挡", 12, 0, .8f),
            NewLayer(TerrainLayerKind.Atmosphere, "气氛", 14, 0, 0)
        };

        public const string PropLayerId = "gameplay-props";
        private static TerrainLayer NewPropLayer() => new TerrainLayer {
            id = PropLayerId, kind = TerrainLayerKind.Middle, label = "场景物件（角色平面）",
            order = -1, spaceMode = TerrainSpaceMode.GameplayPlane, light = 1
        };
        public void UpgradePropLayers()
        {
            if (Layer(PropLayerId) == null) layers = layers.Append(NewPropLayer()).ToArray();
            foreach (var layer in layers)
                if (layer != null) layer.label = layer.label switch {
                    "近背景墙" => "近背景", "石后修饰" => "地形后装饰", "石前修饰" => "地形前装饰",
                    "近镜垂根" => "近镜前景", _ => layer.label
                };
        }
        private static TerrainLayer NewLayer(TerrainLayerKind kind, string title, int order, float parallax, float light) =>
            new TerrainLayer { kind = kind, id = DefaultLayerId(kind), label = title, order = order, parallax = parallax, light = light };
    }
}

/* 深色主体、轮廓、背景和近镜头前景使用同一套求解结果。画笔预览、拾取和烘焙均消费这里的片段。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed class TerrainPart
    {
        public string Key, Kit, Reason;
        public TerrainDecorGroup DecorGroup;
        public Vector2 DecorAnchor;
        public Vector2Int DecorSupport;
        public TerrainSlot DecorSide;
        public float DecorSupportWidth;
        public bool DecorAttached;
        public TerrainArt HorizontalSource, VerticalSource;
        public TerrainArt StraightCandidate;
        public int AirQuadrant;
        public byte FadeVertices;
        internal TerrainPart Copy() => (TerrainPart)MemberwiseClone();
        internal TerrainPart BeforeOutset;
        public TerrainSlot Slot;
        public TerrainLayerKind Layer;
        public string LayerId;
        public string BackgroundRegionId, BackgroundLandmarkId;
        public string ForegroundRegionId, ForegroundStructureId;
        public TerrainForegroundCut ForegroundCutEdges;
        public TerrainForegroundRole ForegroundRole;
        public bool ForegroundSupport;
        // Unclipped source rectangle in author cells, shared by every visible fragment.
        public Rect BackgroundFullBounds;
        internal int backgroundSortOffset;
        internal int contactShadowOrder;
        public int SortOrder(TerrainMap map)
        {
            var target = map.Layer(Layer, LayerId);
            if (DecorGroup != null && !TerrainMap.IsDecorSide(Layer)) return DecorGroup.order + contactShadowOrder;
            int order = (target?.order ?? 0) + contactShadowOrder + backgroundSortOffset + (ForegroundSupport ? 1 : 0);
            return Layer == TerrainLayerKind.Border && (Slot == TerrainSlot.Convex || Slot == TerrainSlot.Concave) ? order + 1 : order;
        }
        public float Light(TerrainMap map) => DecorGroup != null && !TerrainMap.IsDecorSide(Layer) ?
            DecorGroup.light : map.Layer(Layer, LayerId)?.light ?? 0;
        public float DisplayDepth(TerrainMap map) => map.Layer(Layer, LayerId)?.DisplayDepth(DecorAttached) ?? 0;
        public TerrainFocusGroup DisplayFocus(TerrainMap map) => map.Layer(Layer, LayerId)?.DisplayFocus(DecorAttached) ?? TerrainFocusGroup.Sharp;
        public float Parallax(TerrainMap map)
        {
            var layer = map.Layer(Layer, LayerId);
            if (layer == null || layer.spaceMode != TerrainSpaceMode.LegacyParallax || TerrainMap.IsDecorSide(Layer) || DecorAttached)
                return 0;
            return DecorGroup?.parallax ?? layer.parallax;
        }
        public TerrainArt Art;
        public TerrainRule Rule;
        public bool Locked, Overridden, FlipX, FlipY;
        public Rect Bounds, UV;
        public Color Tint;
        public Vector2 A, B, C, D, Start, End;
    }

    public sealed class TerrainIssue
    {
        internal TerrainDecorGroup DecorGroup;
        public string BackgroundRegionId;
        public string ForegroundRegionId;
        public string Key, Kit, Message;
        public TerrainSlot Slot;
        public Vector2 Position;
    }

    public sealed class TerrainSolution
    {
        public IReadOnlyList<TerrainPart> Parts { get; }
        public IReadOnlyList<TerrainIssue> Issues { get; }
        internal readonly HashSet<TerrainPoint> blockCells;
        internal readonly TerrainGrid Grid;
        internal readonly TerrainMap Source;
        private readonly List<TerrainTile> sourceTiles;
        internal readonly (string region, string anchor)[] ForegroundAnchors;
        internal bool HasTerrain(TerrainMap map) => map!=null && Source==map && Grid!=null &&
            ReferenceEquals(sourceTiles,map.tiles) && Grid.Count==map.tiles.Count;
        private TerrainBox[] collisionBoxes;
        internal TerrainBox[] CollisionBoxes => collisionBoxes ??= Grid.CollisionBoxes().ToArray();
        public bool IsBlockCell(TerrainPoint point) => blockCells != null && blockCells.Contains(point);
        internal readonly TerrainDecorSurface decorSurface;

        public float DecorContactOffset(TerrainKit kit, TerrainSlot side, Vector2 point, float groupOffset)
        {
            var support = TerrainDecorGroup.SupportAt(point,side);
            return TerrainDecorGroup.ContactOffset(kit,side,IsBlockCell(new TerrainPoint(support.x,support.y)),groupOffset,
                decorSurface?.OffsetAt(kit,side,point));
        }

        internal TerrainSolution(List<TerrainPart> parts, List<TerrainIssue> issues, HashSet<TerrainPoint> blockCells = null,
            TerrainDecorSurface decorSurface = null, TerrainGrid grid = null, TerrainMap source = null, TerrainBox[] boxes = null)
        {
            Parts=parts.AsReadOnly(); Issues=issues.AsReadOnly();
            this.blockCells=blockCells; this.decorSurface=decorSurface; Grid=grid; Source=source; collisionBoxes=boxes;
            sourceTiles=source!=null ? source.tiles : null;
            ForegroundAnchors = TerrainAssembly.CollectForegroundAnchors(source).ToArray();
        }

        public TerrainPart Pick(Vector2 localPoint, float tolerance = .3f)
        {
            TerrainPart result = null;
            float chosen = float.PositiveInfinity;
            foreach (var part in Parts.Where(part => part.Layer == TerrainLayerKind.Border ||
                         part.Layer == TerrainLayerKind.Body || part.Layer == TerrainLayerKind.Decor ||
                         TerrainMap.IsDecorSide(part.Layer) || part.DecorGroup != null))
            {
                var bounds = part.Bounds;
                var closest = new Vector2(Mathf.Clamp(localPoint.x, bounds.xMin, bounds.xMax),
                    Mathf.Clamp(localPoint.y, bounds.yMin, bounds.yMax));
                float distance = (closest - localPoint).sqrMagnitude;
                if (distance > tolerance * tolerance) continue;
                Vector2 span = part.End - part.Start;
                float t = span.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(localPoint - part.Start, span) / span.sqrMagnitude) : 0;
                float centerBias = (localPoint - part.Start - span * t).sqrMagnitude * .01f;
                float score = distance + centerBias + (part.Layer == TerrainLayerKind.Body ? 10 : 0);
                if (score < chosen)
                {
                    chosen = score;
                    result = part;
                }
            }
            return result;
        }
    }

    public static partial class TerrainAssembly
    {
        // The caller owns the snapshot and invalidates it whenever terrain or shared inputs change.
        internal static TerrainSolution SolveFamily(TerrainMap map, TerrainDecorGroup group, TerrainSolution baseline)
        {
            var solver=new Solver(map,baseline.Grid,baseline);
            return solver.BuildFamily(group);
        }

        internal static TerrainSolution ReplaceFamily(TerrainMap map, TerrainDecorGroup group, TerrainSolution baseline)
        {
            if (baseline==null || !baseline.HasTerrain(map) || group?.family==null || string.IsNullOrEmpty(group.id) ||
                map.decorGroups.Count(g=>g!=null && g.id==group.id)!=1 || !map.decorGroups.Contains(group))
                return Solve(map);
            var changed=SolveFamily(map,group,baseline);
            var later=new HashSet<TerrainDecorGroup>(map.decorGroups.SkipWhile(g=>g!=group).Skip(1));
            List<T> Replace<T>(IReadOnlyList<T> previous,IReadOnlyList<T> updates,Func<T,TerrainDecorGroup> owner)
            {
                var values=new List<T>(previous.Count+updates.Count);
                bool inserted=false;
                foreach(var item in previous) {
                    var original=owner(item);
                    if(!inserted && original!=null && (original==group || later.Contains(original))) {
                        values.AddRange(updates);inserted=true;
                    }
                    if(original!=group)values.Add(item);
                }
                if(!inserted)values.AddRange(updates);
                return values;
            }
            return new TerrainSolution(Replace(baseline.Parts,changed.Parts,p=>p.DecorGroup),
                Replace(baseline.Issues,changed.Issues,i=>i.DecorGroup),baseline.blockCells,baseline.decorSurface,baseline.Grid,map,baseline.CollisionBoxes);
        }

        public static TerrainSolution Solve(TerrainMap map, TerrainGrid grid = null)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            grid ??= map.Read();
            return new Solver(map, grid).Build();
        }

        private sealed partial class Solver
        {
            private readonly TerrainMap map;
            private readonly TerrainGrid grid;
            private readonly float cell;
            private readonly List<TerrainPart> parts = new List<TerrainPart>();
            private readonly List<TerrainIssue> issues = new List<TerrainIssue>();
            private readonly Dictionary<string, TerrainOverride> overrides;
            private readonly HashSet<string> anchors = new HashSet<string>(StringComparer.Ordinal);
            private readonly TerrainDecorSurface decorSurface = new TerrainDecorSurface();

            public Solver(TerrainMap map, TerrainGrid grid, TerrainSolution baseline=null)
            {
                this.map = map;
                this.grid = grid;
                cell = TerrainScale.Cell(map);
                if (baseline!=null) {
                    blockCells=baseline.blockCells; decorSurface=baseline.decorSurface;
                    return;
                }
                overrides = map.overrides.Where(value => value != null && !string.IsNullOrWhiteSpace(value.key))
                    .GroupBy(value => value.key, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
            }

            public TerrainSolution Build()
            {
                var tiles = grid.Tiles.ToArray();
                if (map.Visible(TerrainLayerKind.Body))
                    foreach (var kit in tiles.Select(tile => tile.kit).Distinct(StringComparer.Ordinal))
                        Fill(kit);

                var corners = grid.Corners().ToArray();
                // 双端短台优先，保留两侧天然外角。
                foreach (var corner in corners.OrderByDescending(IsShortPlatform))
                    PlaceBlock(corner);
                foreach (var corner in corners)
                    if (map.Kit(corner.Kit)?.fitSolidBlocks != true) Corner(corner);
                foreach (var band in grid.Bands())
                {
                    var pair = map.Kit(band.Kit);
                    if (pair != null && pair.UsesLibrary && pair.themeLibrary.platformRule && band.Slot == TerrainSlot.Top)
                    {
                        Platform(band, pair);
                        Band(band, TerrainSlot.Attached, TerrainLayerKind.Decor);
                        continue;
                    }
                    foreach (var free in Remaining(band)) Band(free, free.Slot, TerrainLayerKind.Border);
                    Band(band, TerrainSlot.Attached, TerrainLayerKind.Decor);
                }
                foreach (var corner in corners) JoinWall(corner);
                ApplyPieceEdits();
                ApplyBorderOutsets();
                foreach (var row in overrides.Values)
                    if (!anchors.Contains(row.key))
                        AddIssue(row.key, TerrainSlot.Top, null, Vector2.zero,
                            "原边段已移动或失去支撑，保留人工记录，请重锚或解除覆盖。");
                PlaceLayers(tiles);
                PlaceBackground();
                PlaceStamps();
                PlaceDecorGroups();
                PlaceForeground();
                return new TerrainSolution(parts, issues, blockCells, decorSurface, grid, map);
            }

            // Warp only artwork. All touching pieces evaluate the same displacement at a grid vertex.
            private readonly Dictionary<TerrainPoint,Vector2> borderNormals = new Dictionary<TerrainPoint,Vector2>();

            private Vector2 BorderNormal(int x,int y)
            {
                var vertex=new TerrainPoint(x,y);
                if(borderNormals.TryGetValue(vertex,out var normal))return normal;
                int Solid(int i,int j)=>grid.TryGetKit(new TerrainPoint(i,j),out _)?1:0;
                int sw=Solid(x-1,y-1),se=Solid(x,y-1),nw=Solid(x-1,y),ne=Solid(x,y);
                normal=new Vector2(Math.Sign(sw+nw-se-ne),Math.Sign(sw+se-nw-ne));
                borderNormals.Add(vertex,normal);
                return normal;
            }

            private void ApplyBorderOutsets()
            {
                if (!map.kits.Any(k=>k!=null && k.borderOutset>0)) return;
                var expanded = new List<TerrainPart>(parts.Count);
                foreach(var part in parts)
                {
                    var kit=map.Kit(part.Kit);
                    if(part.Layer!=TerrainLayerKind.Border || kit==null || kit.borderOutset<=0 ||
                        kit.blockView==TerrainKit.BlockView.Original) {expanded.Add(part);continue;}
                    var working = part.Copy();
                    working.BeforeOutset = part;
                    foreach(var strip in SplitBorder(working,0))
                        foreach(var piece in SplitBorder(strip,1)) {
                            ExpandBorder(piece);
                            expanded.Add(piece);
                        }
                }
                parts.Clear();
                parts.AddRange(expanded);
            }

            private IEnumerable<TerrainPart> SplitBorder(TerrainPart part,int axis)
            {
                float low=part.Bounds.min[axis],high=part.Bounds.max[axis];
                // The small fade tail is a single vertex-alpha gradient.
                if(part.FadeVertices==0)
                for(int n=Mathf.FloorToInt(low/cell)+1;n*cell<high-cell*.00001f;n++) {
                    float cut=n*cell;
                    if(cut-low<cell*.00001f)continue;
                    var slice=part.Copy();
                    TrimEnd(slice,axis,cut,-1);
                    TrimEnd(part,axis,cut,1);
                    yield return slice;
                }
                yield return part;
            }

            private void ExpandBorder(TerrainPart part)
            {
                var kit=map.Kit(part.Kit);
                if(kit==null || kit.borderOutset<=0 || kit.blockView==TerrainKit.BlockView.Original)return;
                float distance=Mathf.Clamp(kit.borderOutset,0,.22f)*cell;
                Vector2 Shift(Vector2 p)
                {
                    var q=p/cell;
                    int x=Mathf.FloorToInt(q.x),y=Mathf.FloorToInt(q.y);
                    var low=Vector2.Lerp(BorderNormal(x,y),BorderNormal(x+1,y),q.x-x);
                    var high=Vector2.Lerp(BorderNormal(x,y+1),BorderNormal(x+1,y+1),q.x-x);
                    return p+distance*Vector2.Lerp(low,high,q.y-y);
                }
                part.A=Shift(part.A);part.B=Shift(part.B);part.C=Shift(part.C);part.D=Shift(part.D);
                var min=Vector2.Min(Vector2.Min(part.A,part.B),Vector2.Min(part.C,part.D));
                var max=Vector2.Max(Vector2.Max(part.A,part.B),Vector2.Max(part.C,part.D));
                part.Bounds=Rect.MinMaxRect(min.x,min.y,max.x,max.y);
            }

            private readonly HashSet<TerrainPoint> blockCells = new HashSet<TerrainPoint>();

            private bool IsShortPlatform(TerrainCorner corner)
            {
                var kit = map.Kit(corner.Kit);
                if (kit == null || !kit.fitSolidBlocks || corner.OutwardY != 1) return false;
                return grid.Bands().Any(b => b.Kit == corner.Kit && b.Slot == TerrainSlot.Top &&
                    b.Length == kit.blockCells.x && (b.Start.Equals(corner.Point) || b.End.Equals(corner.Point)));
            }

            private void PlaceBlock(TerrainCorner corner)
            {
                var kit = map.Kit(corner.Kit);
                if (kit == null || !kit.fitSolidBlocks || corner.Slot != TerrainSlot.Convex || corner.OutwardY != 1) return;
                var size = kit.blockCells;
                if (size.x < 1 || size.y < 1 || size.x > 64 || size.y > 64 || !HasArt(kit.blockArt)) {
                    AddIssue(corner.Key, corner.Slot, corner.Kit, new Vector2(corner.Point.x,corner.Point.y)*cell,"整块缺少有效图件或占格尺寸。");
                    return;
                }
                int x = corner.Point.x - (corner.OutwardX > 0 ? size.x : 0), y = corner.Point.y - size.y;
                var cells = TerrainGrid.Rectangle(new TerrainPoint(x,y),new TerrainPoint(x+size.x-1,y+size.y-1)).ToArray();
                if (cells.Any(p => blockCells.Contains(p) || !grid.TryGetKit(p,out var id) || id != corner.Kit)) return;
                string key = "block:" + corner.Key;
                var manual = Override(key);
                var art = manual?.art ?? kit.blockArt;
                if (!HasArt(art)) return;
                blockCells.UnionWith(cells);
                if (kit.blockView == TerrainKit.BlockView.Original)
                {
                    AddRectangle(key,corner.Kit,corner.Slot,TerrainLayerKind.Border,art,null,
                        new Rect(x,y,size.x,size.y),Color.white,manual,"原图对照：显示完整构件。");
                    return;
                }

                float width = Mathf.Clamp(kit.exposedWidth, .05f, .5f);
                bool mask = kit.blockView == TerrainKit.BlockView.Coverage;
                void Emit(float left, float bottom, float right, float top, TerrainSlot side, int line)
                {
                    if (right <= left || top <= bottom) return;
                    var rect = Rect.MinMaxRect(left,bottom,right,top);
                    var part = AddRectangle(key,corner.Kit,corner.Slot,TerrainLayerKind.Border,mask ? null : art,null,
                        rect,mask ? Color.cyan : Color.white,manual,"本件与空气相邻的外露区间。");
                    if (part == null) return;
                    RegisterWallEdge(part,side,line,art);
                    var uv = art.UV;
                    part.UV = new Rect(uv.x + (left-x)/size.x*uv.width, uv.y + (bottom-y)/size.y*uv.height,
                        rect.width/size.x*uv.width, rect.height/size.y*uv.height);
                }
                foreach (var p in cells)
                {
                    int i=p.x, j=p.y;
                    bool left=i==x && !grid.TryGetKit(p.Offset(-1,0),out _);
                    bool right=i+1==x+size.x && !grid.TryGetKit(p.Offset(1,0),out _);
                    bool bottom=j==y && !grid.TryGetKit(p.Offset(0,-1),out _);
                    bool top=j+1==y+size.y && !grid.TryGetKit(p.Offset(0,1),out _);
                    if (top) Emit(i,j+1-width,i+1,j+1,TerrainSlot.Top,j+1);
                    if (bottom) Emit(i,j,i+1,j+width,TerrainSlot.Ceiling,j);
                    // 横向条带拥有交集，竖向条带只提交剩余区域。
                    float lo = bottom ? j+width : j;
                    float hi = top ? j+1-width : j+1;
                    if (left) Emit(i,lo,i+width,hi,TerrainSlot.Left,i);
                    if (right) Emit(i+1-width,lo,i+1,hi,TerrainSlot.Right,i+1);
                }
            }

            private IEnumerable<TerrainBand> Remaining(TerrainBand band)
            {
                if (blockCells.Count == 0) { yield return band; yield break; }
                int dx = Math.Sign(band.End.x-band.Start.x), dy = Math.Sign(band.End.y-band.Start.y);
                TerrainPoint? start = null;
                for (int i=0; i<band.Length; i++) {
                    var a = band.Start.Offset(dx*i,dy*i);
                    var b = a.Offset(dx,dy);
                    var inside = new TerrainPoint(Math.Min(a.x,b.x)-(band.OutwardX>0?1:0),
                        Math.Min(a.y,b.y)-(band.OutwardY>0?1:0));
                    if (blockCells.Contains(inside)) {
                        if (start.HasValue) yield return new TerrainBand(start.Value,a,band.Slot,band.Kit);
                        start=null;
                    } else if (!start.HasValue) start=a;
                }
                if (start.HasValue) yield return new TerrainBand(start.Value,band.End,band.Slot,band.Kit);
            }

            private void Platform(TerrainBand band, TerrainKit pair)
            {
                var library = pair.themeLibrary;
                var error = library.platformRule.Missing(library);
                float x = Math.Min(band.Start.x, band.End.x);
                float y = band.Start.y;
                if (error != null)
                {
                    AddIssue(band.Key, band.Slot, band.Kit, new Vector2(x,y) * cell, error);
                    return;
                }
                Vector2 NaturalSize(TerrainArt art) => art.sprite != null
                    ? art.PixelSize / (art.sprite.pixelsPerUnit * cell)
                    : TerrainScale.StampCells(art, map);
                Rect Geometry(TerrainArt art, TerrainPlatformRule.Role role)
                {
                    var pixels = library.PlatformPixels(art, role);
                    var units = NaturalSize(art) / art.PixelSize;
                    return new Rect(pixels.position * units, pixels.size * units);
                }
                TerrainArt EndArt(bool isLeft)
                {
                    var options = library.EndChoices(isLeft);
                    return options[(int)(Stable01(pair.Id + band.Key + (isLeft ? ":left" : ":right")) * options.Length)];
                }
                var leftArt = EndArt(true);
                var rightArt = EndArt(false);
                var left = Geometry(leftArt, TerrainPlatformRule.Role.Left);
                var right = Geometry(rightArt, TerrainPlatformRule.Role.Right);
                float capFraction = Mathf.Min(1, band.Length / (left.width + right.width));
                int ordinal = 0;
                void Place(TerrainArt art, Rect geometry, float width, bool keepRight = false)
                {
                    string key = band.Key + ":platform:" + ordinal++;
                    var part = AddRectangle(key, band.Kit, band.Slot, TerrainLayerKind.Border, art, null,
                        new Rect(x, y + geometry.y - geometry.height, width, geometry.height), Color.white, null, "横向平台铺设");
                    if (part != null)
                    {
                        var uv = art.UV;
                        float factor = uv.width / NaturalSize(art).x;
                        float start = geometry.x + (keepRight ? geometry.width - width : 0);
                        part.UV = new Rect(uv.x + start * factor, uv.y, width * factor, uv.height);
                    }
                    x += width;
                }
                Place(leftArt, left, left.width * capFraction);
                float space = band.Length - left.width - right.width;
                int variant = 0;
                while (space > .00001f)
                {
                    var art = library.platformMiddle[variant];
                    var geometry = Geometry(art, TerrainPlatformRule.Role.Middle);
                    float width = Mathf.Min(space, geometry.width);
                    if (!(width > 0) || space - width == space) break;
                    Place(art, geometry, width);
                    space -= width;
                    if (library.platformRule.alternate) variant = (variant + 1) % library.platformMiddle.Length;
                }
                Place(rightArt, right, right.width * capFraction, true);
            }

            private void Fill(string kitId)
            {
                var kit = map.Kit(kitId);
                var rule = kit == null ? null : kit.Rule(TerrainSlot.Fill);
                foreach (var box in grid.CollisionBoxes(kitId))
                {
                    var rect = new Rect(box.X, box.Y, box.Width, box.Height);
                    string key = FormattableString.Invariant($"fill:{box.X}:{box.Y}");
                    if (kit != null && kit.UsesLibrary) rule = Choose(kit, TerrainSlot.Fill, kit.Rule(TerrainSlot.Fill), key);
                    if (kit != null && kit.UsesLibrary)
                    {
                        if (!HasArt(rule?.art))
                        {
                            AddIssue(key, TerrainSlot.Fill, kitId, rect.center * cell, "内部填充尚未配置图件。");
                            continue;
                        }
                    }
                    Color tint = kit != null && kit.UsesLibrary ? Color.white : kit == null ? new Color(.11f, .07f, .12f, 1) : kit.fill;
                    if (kit == null)
                        AddIssue(key, TerrainSlot.Fill, kitId, rect.center * cell, $"地图引用的套件不存在：{kitId}");
                    AddRectangle(key, kitId, TerrainSlot.Fill, TerrainLayerKind.Body, rule?.art, rule, rect,
                        tint, null, "实体占位合并后的主体。");
                }
            }

            private void Band(TerrainBand band, TerrainSlot slot, TerrainLayerKind layer)
            {
                var kit = map.Kit(band.Kit);
                var layerRule = map.Layer(layer);
                var basis = kit == null ? null : kit.Rule(slot);
                var fallback = kit != null && kit.UsesLibrary ? null : layerRule?.art;
                if (slot == TerrainSlot.Attached && (band.Slot != TerrainSlot.Top || basis == null))
                    return;
                bool vertical = band.Start.x == band.End.x;
                float low = vertical ? Math.Min(band.Start.y, band.End.y) : Math.Min(band.Start.x, band.End.x);
                float high = low + band.Length;
                var normal = new Vector2(band.OutwardX, band.OutwardY);
                Vector2 At(float along) => vertical ? new Vector2(band.Start.x, along) : new Vector2(along, band.Start.y);

                string bandKey = band.KeyAt(vertical ? new TerrainPoint(band.Start.x, (int)low) :
                    new TerrainPoint((int)low, band.Start.y));
                var rule = basis;
                var art = rule?.art == null ? fallback : rule.art;
                if (rule == null && fallback != null && slot != TerrainSlot.Attached)
                    rule = new TerrainRule { slot = slot, art = fallback };
                if (!HasArt(art) || rule == null)
                {
                    if (slot != TerrainSlot.Attached)
                        AddIssue(bandKey, slot, band.Kit, At((low + high) * .5f) * cell, TerrainLibrary.ShapeNames[(int)slot] + "尚未配置图件。");
                    return;
                }
                if (band.Length < rule.minLength)
                {
                    if (!TryCap(kit, band, bandKey, At((low + high) * .5f), normal))
                        AddIssue(bandKey, slot, band.Kit, At((low + high) * .5f) * cell, "边段短于规则要求，校准短边端头或最小长度。");
                    return;
                }

                float span = Mathf.Max(.05f, rule.span);
                if (rule.placement == TerrainPlacement.Scatter && slot == TerrainSlot.Attached)
                {
                    PlaceScatter(band, rule, art, normal, vertical, low, high);
                    return;
                }
                float step = Mathf.Max(.05f, span + rule.spacing - Mathf.Max(0, rule.overlap));
                if (span / step > 8)
                {
                    AddIssue(bandKey, slot, band.Kit, At(low) * cell, "重叠量过大，缩小重叠或增大间距。");
                    return;
                }
                if (step > span + .005f && slot != TerrainSlot.Attached)
                    AddIssue(bandKey, slot, band.Kit, At(low) * cell, "间距大于覆盖跨度，会在边带之间留下间隔。");
                bool whole = rule.placement == TerrainPlacement.Whole;
                var slices = TerrainStripPacking.Place(low, high, span, step, whole).ToArray();
                if (slices.Length == 0)
                {
                    if (!TryCap(kit, band, bandKey, At((low + high) * .5f), normal))
                        AddIssue(bandKey, slot, band.Kit, At((low + high) * .5f) * cell, "有效边长放不下完整构件，需短边端头。");
                    return;
                }
                if (whole && (slices[0].Low > low + .005f || slices[slices.Length - 1].High < high - .005f))
                    AddIssue(bandKey, slot, band.Kit, At(low) * cell, "完整构件未占满边段，剩余长度可另配短边。");

                TerrainArt lastArt = null;
                int streak = 0;
                foreach (var slice in slices)
                {
                    float rawAlong = slice.Origin;
                    string key = PieceKey(band, rawAlong, slot);
                    var manual = Override(key);
                    var selectedRule = manual?.rule ?? Choose(kit, slot, rule, key, kit != null && kit.varyRuns && layer == TerrainLayerKind.Border ? lastArt : null, streak);
                    var selectedArt = manual?.art ?? selectedRule.art ?? art;
                    if (!HasArt(selectedArt))
                    {
                        AddIssue(key, slot, band.Kit, At(slice.Low) * cell, "当前变体或手工裁片无效。");
                        continue;
                    }
                    streak = selectedArt == lastArt ? streak + 1 : 1;
                    lastArt = selectedArt;
                    float start = Mathf.Clamp01(selectedRule.start), end = Mathf.Clamp01(selectedRule.end);
                    if (end - start < .005f)
                    {
                        AddIssue(key, slot, band.Kit, At(slice.Low) * cell, "两个有效接点过近或顺序相反。");
                        continue;
                    }
                    float imageSpan = Mathf.Max(.05f, selectedRule.span);
                    // 已排好的占位槽使用固定有效宽度。替换可修改画片与法向位置，不能在邻段里产生第二条占位。
                    float sourceLow = Mathf.Lerp(start, end, (slice.Low - rawAlong) / imageSpan);
                    float sourceHigh = Mathf.Lerp(start, end, (slice.High - rawAlong) / imageSpan);
                    bool alongU = vertical == selectedRule.rotate;
                    var size = selectedArt.PixelSize;
                    float aspect = alongU ? size.y / size.x : size.x / size.y;
                    float cross = (vertical ? selectedRule.size.x : selectedRule.size.y);
                    if (cross <= 0) cross = Mathf.Clamp(imageSpan / (end - start) * aspect, .03f, 64);
                    float edge = (vertical ? band.Start.x : band.Start.y) +
                        (vertical ? normal.x : normal.y) * selectedRule.offset;
                    float crossLow = edge - Mathf.Clamp01(selectedRule.anchor) * cross;
                    float crossHigh = crossLow + cross;
                    var rect = vertical ? Rect.MinMaxRect(crossLow, slice.Low, crossHigh, slice.High) :
                        Rect.MinMaxRect(slice.Low, crossLow, slice.High, crossHigh);
                    var part = AddRectangle(key, band.Kit, slot, layer, selectedArt, selectedRule, rect,
                        Color.white, manual, whole ? "完整构件按有效跨度放置。" : "实体边界朝向匹配，重复相位固定在地图坐标。");
                    if (part == null) continue;
                    part.Start = At(slice.Low) * cell;
                    part.End = At(slice.High) * cell;
                    var uv = selectedArt.UV;
                    if (selectedRule.flip)
                        (sourceLow, sourceHigh) = (1 - sourceHigh, 1 - sourceLow);
                    part.UV = alongU ? new Rect(uv.x + uv.width * sourceLow, uv.y, uv.width * (sourceHigh - sourceLow), uv.height) :
                        new Rect(uv.x, uv.y + uv.height * sourceLow, uv.width, uv.height * (sourceHigh - sourceLow));
                    if (selectedRule.rotate)
                        RotateCard(part, vertical);
                    if (alongU) part.FlipX = selectedRule.flip;
                    else part.FlipY = selectedRule.flip;
                    if (layer == TerrainLayerKind.Border)
                    {
                        RegisterWallEdge(part,slot,vertical ? band.Start.x : band.Start.y,selectedArt);
                        if (basis != null && selectedRule.offset != basis.offset)
                            decorSurface.Add(band,slice.Low,slice.High,selectedRule.offset);
                    }
                }
            }

            private void PlaceScatter(TerrainBand band, TerrainRule rule, TerrainArt art, Vector2 normal,
                bool vertical, float low, float high)
            {
                float step = Mathf.Max(1, rule.span + rule.spacing);
                foreach (var slice in TerrainStripPacking.Place(low, high, step, step, true))
                {
                    string key = PieceKey(band, slice.Origin, TerrainSlot.Attached);
                    if (Stable01(key + band.Kit) > Mathf.Clamp01(rule.weight)) continue;
                    var manual = Override(key);
                    var selected = manual?.rule ?? (map.Kit(band.Kit)?.UsesLibrary == true ? Choose(map.Kit(band.Kit), TerrainSlot.Attached, rule, key) : rule);
                    var selectedArt = manual?.art ?? selected.art ?? art;
                    var size = Size(selectedArt, selected, .7f);
                    Vector2 point = vertical ? new Vector2(band.Start.x, slice.Origin + step * .5f) :
                        new Vector2(slice.Origin + step * .5f, band.Start.y);
                    point += normal * (selected.offset + size.y * .5f);
                    AddRectangle(key, band.Kit, TerrainSlot.Attached, TerrainLayerKind.Decor, selectedArt,
                        selected, new Rect(point - size * .5f, size), Color.white, manual, "装饰依附于有效外表面。");
                }
            }

            private bool TryCap(TerrainKit kit, TerrainBand band, string key, Vector2 position, Vector2 normal)
            {
                var rule = kit == null ? null : kit.Rule(TerrainSlot.Cap);
                if (kit != null && kit.UsesLibrary) rule = Choose(kit, TerrainSlot.Cap, rule, key);
                if (rule == null || !HasArt(rule.art) || band.Length < rule.minLength || rule.span > band.Length + .01f)
                    return false;
                key += ":cap";
                var manual = Override(key);
                var art = manual?.art ?? rule.art;
                var size = Size(art, rule, Mathf.Min(1, band.Length));
                position += normal * rule.offset;
                AddRectangle(key, band.Kit, TerrainSlot.Cap, TerrainLayerKind.Border, art, rule,
                    new Rect(position - size * .5f, size), Color.white, manual, "短边匹配到独立端头。");
                return true;
            }

            private void Corner(TerrainCorner corner)
            {
                var kit = map.Kit(corner.Kit);
                var manual = Override(corner.Key);
                var rule = manual?.rule ?? (kit == null ? null : Choose(kit, corner.Slot, kit.Rule(corner.Slot), corner.Key));
                var art = manual?.art ?? rule?.art;
                var pivot = new Vector2(corner.Point.x, corner.Point.y);
                if (rule == null || !HasArt(art))
                {
                    AddIssue(corner.Key, corner.Slot, corner.Kit, pivot * cell, TerrainLibrary.ShapeNames[(int)corner.Slot] + "尚未配置图件。");
                    return;
                }
                var size = Size(art, rule, 1);
                var signs = new Vector2(corner.OutwardX, corner.OutwardY);
                var location = pivot - size * .5f + signs * rule.offset;
                var part = AddRectangle(corner.Key, corner.Kit, corner.Slot, TerrainLayerKind.Border, art, rule,
                    new Rect(location, size), Color.white, manual,
                    corner.Slot == TerrainSlot.Convex ? "实体外转角使用独立凸角片。" : "空域内转角使用独立凹角片。");
                if (part != null)
                {
                    part.Start = part.End = pivot * cell;
                    part.FlipX = rule.flip && corner.OutwardX < 0;
                    part.FlipY = rule.flip && corner.OutwardY < 0;
                    if (rule.rotate) RotateCard(part, false);
                }
            }

            private void PlaceLayers(TerrainTile[] tiles)
            {
                float minX = tiles.Length == 0 ? -16 : tiles.Min(tile => tile.point.x) - 18;
                float maxX = tiles.Length == 0 ? 16 : tiles.Max(tile => tile.point.x) + 19;
                float minY = tiles.Length == 0 ? -10 : tiles.Min(tile => tile.point.y) - 12;
                float maxY = tiles.Length == 0 ? 10 : tiles.Max(tile => tile.point.y) + 13;
                foreach (var layer in map.layers)
                {
                    if (layer == null || map.background?.OwnsLegacyLayer(layer) == true || !HasArt(layer.art) || layer.kind == TerrainLayerKind.Body ||
                        layer.kind == TerrainLayerKind.Border || layer.kind == TerrainLayerKind.Decor || TerrainMap.IsDecorSide(layer.kind))
                        continue;
                    var art = layer.art;
                    var source = art.PixelSize;
                    float worldHeight = maxY - minY, worldWidth = worldHeight * source.x / source.y;
                    worldWidth = Mathf.Max(1, worldWidth);
                    int count = Mathf.CeilToInt((maxX - minX) / worldWidth);
                    if (count > 1024)
                    {
                        AddIssue("layer:" + layer.kind, TerrainSlot.Attached, null, Vector2.zero,
                            "背景素材过窄，无法按原比例覆盖整个地图，请使用较宽的图件。");
                        continue;
                    }
                    for (int i = 0; i < count; i++)
                        AddRectangle($"layer:{layer.kind}:{i}", null, TerrainSlot.Attached, layer.kind, art, null,
                            new Rect(minX + i * worldWidth, minY, worldWidth, worldHeight), Color.white, null,
                            "独立图层重复构件，不参与实体和碰撞。", layer.Id);
                }
            }

            private void PlaceStamps()
            {
                for (int index = 0; index < map.stamps.Count; index++)
                {
                    var stamp = map.stamps[index];
                    if (stamp == null) continue;
                    string key = "stamp:" + (string.IsNullOrEmpty(stamp.id) ? index.ToString() : stamp.id);
                    if (!string.IsNullOrEmpty(stamp.anchor) && !anchors.Contains(stamp.anchor))
                    {
                        AddIssue(key, TerrainSlot.Attached, null, stamp.position * cell, "装饰失去附着边，需要重新锚定。");
                        continue;
                    }
                    if (!HasArt(stamp.art))
                    {
                        AddIssue(key, TerrainSlot.Attached, null, stamp.position * cell, "装饰的素材引用已失效。");
                        continue;
                    }
                    var size = (stamp.size.x > 0 && stamp.size.y > 0) ? stamp.size : Size(stamp.art, null, 1);
                    var part = AddRectangle(key, null, TerrainSlot.Attached, stamp.layer, stamp.art, null,
                        new Rect(stamp.position - size * .5f, size), Color.white, null, "手工放置的装饰。", stamp.layerId);
                    if (part != null)
                    {
                        part.Locked = stamp.locked;
                        part.DecorAttached = !string.IsNullOrEmpty(stamp.anchor);
                    }
                }
            }

            private TerrainPart AddRectangle(string key, string kit, TerrainSlot slot, TerrainLayerKind layer,
                TerrainArt art, TerrainRule rule, Rect rect, Color tint, TerrainOverride manual, string reason, string layerId = null)
            {
                var target = map.Layer(layer, layerId);
                if (!map.Visible(target)) return null;
                var bounds = new Rect(rect.position * cell, rect.size * cell);
                var part = new TerrainPart
                {
                    Key = key, Kit = kit, Slot = slot, Layer = target.kind, LayerId = target.Id, Art = art, Rule = rule, Bounds = bounds,
                    Tint = tint, Locked = manual?.locked ?? false, Overridden = manual != null,
                    Reason = manual == null ? reason : "此片段使用人工记录。" + reason,
                    UV = HasArt(art) ? art.UV : new Rect(0, 0, 1, 1),
                    A = bounds.min, B = new Vector2(bounds.xMin, bounds.yMax), C = bounds.max,
                    D = new Vector2(bounds.xMax, bounds.yMin), Start = bounds.center, End = bounds.center
                };
                parts.Add(part);
                return part;
            }

            private TerrainOverride Override(string key)
            {
                anchors.Add(key);
                return overrides.TryGetValue(key, out var value) ? value : null;
            }

            private void AddIssue(string key, TerrainSlot slot, string kit, Vector2 position, string message)
                => issues.Add(new TerrainIssue { Key = key, Kit = kit, Slot = slot, Position = position, Message = message });
        }

        private static TerrainRule Choose(TerrainKit kit, TerrainSlot slot, TerrainRule reference, string key, TerrainArt lastArt = null, int streak = 0)
        {
            if (kit == null || reference == null) return reference;
            var matches = kit.ShapeRules.Where(rule => rule != null && rule.slot == slot && HasArt(rule.art) && rule.weight > 0 &&
                (kit.UsesLibrary || rule.placement == reference.placement && Mathf.Approximately(rule.span, reference.span) &&
                Mathf.Approximately(rule.spacing, reference.spacing) && Mathf.Approximately(rule.overlap, reference.overlap))).ToArray();
            if (matches.Length == 0) return reference;
            if (matches.Length == 1) return matches[0];
            bool alternatives = lastArt != null && matches.Any(r => r.art != lastArt);
            bool threeChoices = alternatives && matches.Select(r=>r.art).Distinct().Take(3).Count()==3;
            float Weight(TerrainRule candidate) => alternatives && candidate.art == lastArt ?
                (kit.maxConsecutive > 0 ? (streak >= kit.maxConsecutive ? 0 : candidate.weight) : (threeChoices || streak >= 2 ? 0 : candidate.weight * .25f)) : candidate.weight;
            float value = Stable01(kit.Id + "|" + key + (kit.sequenceSeed == 0 ? "" : "|" + kit.sequenceSeed)) * matches.Sum(Weight);
            foreach (var match in matches)
            {
                value -= Weight(match);
                if (Weight(match)>0 && value <= 0) return match;
            }
            return matches.Last(match=>Weight(match)>0);
        }

        internal static float Stable01(string text)
        {
            uint hash = 2166136261;
            foreach (char c in text) hash = unchecked((hash ^ c) * 16777619);
            return (hash & 0xFFFFFF) / 16777216f;
        }

        private static string PieceKey(TerrainBand band, float along, TerrainSlot slot)
        {
            int whole = Mathf.FloorToInt(along + .00005f);
            int fraction = Mathf.RoundToInt((along - whole) * 10000);
            var anchor = band.Start.x == band.End.x ? new TerrainPoint(band.Start.x, whole) : new TerrainPoint(whole, band.Start.y);
            return FormattableString.Invariant($"{band.KeyAt(anchor)}:{fraction}:{(int)slot}");
        }

        private static bool HasArt(TerrainArt art) => art != null && art.Image != null &&
            art.PixelSize.x > 0 && art.PixelSize.y > 0;

        private static Vector2 Size(TerrainArt art, TerrainRule rule, float fallback)
        {
            if (rule != null && rule.size.x > 0 && rule.size.y > 0) return rule.size;
            var source = HasArt(art) ? art.PixelSize : Vector2.one;
            float width = rule != null && rule.size.x > 0 ? rule.size.x : fallback;
            return new Vector2(width, Mathf.Clamp(width * source.y / source.x, .1f, 64));
        }

        private static void RotateCard(TerrainPart part, bool vertical)
        {
            (part.A, part.B, part.C, part.D) = vertical ? (part.D, part.A, part.B, part.C) :
                (part.B, part.C, part.D, part.A);
        }
    }
}





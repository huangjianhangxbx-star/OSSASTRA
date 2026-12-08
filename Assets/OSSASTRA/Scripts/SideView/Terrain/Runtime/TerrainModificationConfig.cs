/* 记录地图改造边界、挖掘资格与静态作者保护。显示对象的生命周期不参与权限判断。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [Serializable]
    public sealed class TerrainModificationConfig
    {
        public bool enabled;
        public string id;
        public int baseVersion = 1;
        public RectInt bounds;
        [Min(0)] public int boundaryWidth = 1;
        public string toolId = "terrain.test";
        public string placementKit;
        public List<RectInt> breakableAreas = new List<RectInt>();
        public List<TerrainPoint> breakableCells = new List<TerrainPoint>();
        public List<TerrainPoint> unbreakableCells = new List<TerrainPoint>();
        public List<TerrainProtectionSource> protections = new List<TerrainProtectionSource>();
        public List<TerrainInterestPoint> interests = new List<TerrainInterestPoint>();
        public TerrainInteriorStyle interior = new TerrainInteriorStyle();

        public bool Includes(TerrainPoint point) =>
            bounds.width > 0 && bounds.height > 0 &&
            (long)point.x >= bounds.x && (long)point.x < (long)bounds.x + bounds.width &&
            (long)point.y >= bounds.y && (long)point.y < (long)bounds.y + bounds.height &&
            point.x > int.MinValue && point.x < int.MaxValue && point.y > int.MinValue && point.y < int.MaxValue;

        public bool OnBoundary(TerrainPoint point)
        {
            if (boundaryWidth <= 0) return false;
            return (long)point.x < (long)bounds.x + boundaryWidth ||
                (long)point.x >= (long)bounds.x + bounds.width - boundaryWidth ||
                (long)point.y < (long)bounds.y + boundaryWidth ||
                (long)point.y >= (long)bounds.y + bounds.height - boundaryWidth;
        }

        public bool IsBreakable(TerrainPoint point) =>
            !unbreakableCells.Contains(point) &&
            (breakableCells.Contains(point) || breakableAreas.Any(area => area.Contains(new Vector2Int(point.x, point.y))));

        public IEnumerable<TerrainProtectionSource> ProtectionAt(TerrainPoint point, TerrainModifyOperation operation,
            Func<string, TerrainPoint?> resolveAnchor = null) =>
            protections.Where(source => source != null && (operation == TerrainModifyOperation.Dig ? source.blockDig : source.blockPlace) &&
                (resolveAnchor == null || !source.IsObject ? source.Contains(point) : source.Covers(point, resolveAnchor(source.objectId))));
    }

    public enum TerrainProtectionDirection { Custom, Ground, Ceiling, LeftWall, RightWall }

    [Serializable]
    public sealed class TerrainProtectionSource
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label = "保护范围";
        // 记录作者对象的稳定身份。关联范围由作者明确保存为相对接触点的格坐标。
        public string objectId;
        public TerrainProtectionDirection direction;
        public TerrainPoint anchor;
        public RectInt area;
        [Min(0)] public int padding;
        public bool blockDig = true;
        public bool blockPlace;
        public List<TerrainPoint> added = new List<TerrainPoint>();
        public List<TerrainPoint> removed = new List<TerrainPoint>();

        public bool IsObject => !string.IsNullOrWhiteSpace(objectId);

        public bool TryLocal(TerrainPoint point, out TerrainPoint local) => TryLocal(point, anchor, out local);

        public bool TryLocal(TerrainPoint point, TerrainPoint actualAnchor, out TerrainPoint local)
        {
            long x = (long)point.x - (IsObject ? actualAnchor.x : 0),
                y = (long)point.y - (IsObject ? actualAnchor.y : 0);
            local = new TerrainPoint(unchecked((int)x), unchecked((int)y));
            return local.x == x && local.y == y;
        }

        public bool Contains(TerrainPoint point) => Covers(point, anchor);

        public bool Covers(TerrainPoint point, TerrainPoint? actualAnchor)
        {
            if (IsObject && !actualAnchor.HasValue) return false;
            if (!TryLocal(point, actualAnchor.GetValueOrDefault(), out var local) || removed.Contains(local)) return false;
            if (added.Contains(local)) return true;
            if (area.width <= 0 || area.height <= 0) return false;
            int pad = Mathf.Max(0, padding);
            return local.x >= (long)area.x - pad && local.x < (long)area.x + area.width + pad &&
                local.y >= (long)area.y - pad && local.y < (long)area.y + area.height + pad;
        }
    }

    [Serializable]
    public sealed class TerrainInterestPoint
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label = "兴趣点";
        public string category = "物资";
        public TerrainPoint point;
        public bool active = true;
    }
}

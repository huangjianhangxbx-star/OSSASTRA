/* 修改服务裁决专用工具请求。碰撞和画片准备成功后，候选占格才成为当前状态。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainModifyOperation { Dig, Place }

    public enum TerrainModifyReason
    {
        Allowed, Disabled, OutsideMap, Boundary, Protected, Empty, NotBreakable, Occupied,
        ActorOverlap, OutOfRange, Obstructed, InvalidTool, Stale, Duplicate, UnknownPlacement,
        OutputFailed, InvalidRequest, BaselineMismatch, StorageError, NoSave, NoSupply
    }

    public sealed class TerrainModificationRequest
    {
        public string mapId, actionId, toolId;
        public int revision, effect;
        public TerrainModifyOperation operation;
        public TerrainPoint[] points;
    }

    public readonly struct TerrainModifyCellResult
    {
        public TerrainPoint Point { get; }
        public TerrainModifyReason Reason { get; }
        public bool Allowed => Reason == TerrainModifyReason.Allowed;

        public TerrainModifyCellResult(TerrainPoint point, TerrainModifyReason reason)
            => (Point, Reason) = (point, reason);
    }

    public sealed class TerrainModifyReceipt
    {
        public TerrainModifyReason Reason { get; }
        public bool Success => Reason == TerrainModifyReason.Allowed;
        public int Revision { get; }
        public IReadOnlyList<TerrainModifyCellResult> Results { get; }

        internal TerrainModifyReceipt(TerrainModifyReason reason, int revision,
            TerrainModifyCellResult[] cells = null)
        {
            Reason = reason;
            Revision = revision;
            Results = Array.AsReadOnly(cells ?? Array.Empty<TerrainModifyCellResult>());
        }
    }

    public sealed class TerrainModificationSnapshot
    {
        // 画片、碰撞及界面把快照当作只读输入。候选编辑只发生在服务内的独立 TerrainGrid 中。
        public TerrainGrid Original { get; }
        public TerrainGrid Current { get; }
        public IReadOnlyCollection<TerrainPoint> Changed { get; }
        public IReadOnlyCollection<TerrainPoint> DisplacedOriginals { get; }
        private readonly HashSet<TerrainPoint> changes;

        internal TerrainModificationSnapshot(TerrainGrid original, TerrainGrid current,
            IEnumerable<TerrainPoint> source)
        {
            Original = original;
            Current = current;
            changes = new HashSet<TerrainPoint>(source);
            Changed = Array.AsReadOnly(changes.OrderBy(point => point.y).ThenBy(point => point.x).ToArray());
            DisplacedOriginals = Array.AsReadOnly(Changed.Where(point => original.TryGetKit(point, out _)).ToArray());
        }

        public bool IsOriginal(TerrainPoint point) => !changes.Contains(point) && Original.TryGetKit(point, out _);
    }

    public sealed partial class TerrainModificationState
    {
        private readonly TerrainMap map;
        private readonly TerrainModificationConfig config;
        private readonly Func<TerrainModificationSnapshot, bool> publish;
        private readonly Func<string, TerrainPoint?> sourceAnchor;
        private readonly string fingerprint;
        private readonly HashSet<(string action, int effect)> attempted = new HashSet<(string, int)>();
        private bool publishing;

        public string MapId => config.id;
        public string ToolId => config.toolId;
        public int Revision { get; private set; }
        public bool CanModify => config.enabled && !string.IsNullOrWhiteSpace(MapId);
        public TerrainModificationSnapshot Snapshot { get; private set; }

        public TerrainModificationState(TerrainMap map, Func<TerrainModificationSnapshot, bool> publish,
            Func<string, TerrainPoint?> resolveAnchor = null)
        {
            this.map = map != null ? map : throw new ArgumentNullException(nameof(map));
            this.publish = publish ?? throw new ArgumentNullException(nameof(publish));
            config = map.modification ?? new TerrainModificationConfig();
            if (resolveAnchor != null)
            {
                var anchors = config.protections.Where(source => source?.IsObject == true)
                    .Select(source => source.objectId).Distinct(StringComparer.Ordinal)
                    .ToDictionary(id => id, resolveAnchor, StringComparer.Ordinal);
                sourceAnchor = id => anchors.TryGetValue(id, out var point) ? point : null;
            }
            var original = map.Read();
            Snapshot = new TerrainModificationSnapshot(original, original, Array.Empty<TerrainPoint>());
            fingerprint = BaselineFingerprint();
        }

        public TerrainModifyReason Check(TerrainPoint point, TerrainModifyOperation operation,
            Func<TerrainPoint, TerrainModifyReason> access = null)
        {
            if (operation != TerrainModifyOperation.Dig && operation != TerrainModifyOperation.Place)
                return TerrainModifyReason.InvalidRequest;
            var reason = Permission(point, operation);
            if (reason != TerrainModifyReason.Allowed) return reason;
            bool occupied = Snapshot.Current.TryGetKit(point, out _);
            if (operation == TerrainModifyOperation.Dig)
            {
                if (!occupied) return TerrainModifyReason.Empty;
                if (Snapshot.IsOriginal(point) && !config.IsBreakable(point)) return TerrainModifyReason.NotBreakable;
            }
            else
            {
                if (occupied) return TerrainModifyReason.Occupied;
                if (string.IsNullOrWhiteSpace(config.placementKit) || map.Kit(config.placementKit) == null)
                    return TerrainModifyReason.UnknownPlacement;
            }
            return access == null ? TerrainModifyReason.Allowed : access(point);
        }

        public TerrainModifyReceipt Submit(TerrainModificationRequest request,
            Func<TerrainPoint, TerrainModifyReason> access = null)
        {
            if (!CanModify) return Reply(TerrainModifyReason.Disabled);
            if (publishing || request == null || request.mapId != MapId || string.IsNullOrWhiteSpace(request.actionId) ||
                request.points == null || request.points.Length == 0 || request.effect < 0 ||
                (request.operation != TerrainModifyOperation.Dig && request.operation != TerrainModifyOperation.Place))
                return Reply(TerrainModifyReason.InvalidRequest);
            if (string.IsNullOrWhiteSpace(ToolId) || request.toolId != ToolId) return Reply(TerrainModifyReason.InvalidTool);
            if (attempted.Contains((request.actionId, request.effect))) return Reply(TerrainModifyReason.Duplicate);
            if (request.revision != Revision) return Reply(TerrainModifyReason.Stale);
            attempted.Add((request.actionId, request.effect));

            var results = request.points.Distinct().Select(point =>
                new TerrainModifyCellResult(point, Check(point, request.operation, access))).ToArray();
            var allowed = results.Where(result => result.Allowed).Select(result => result.Point).ToArray();
            if (allowed.Length == 0) return Reply(results[0].Reason, results);

            var original = Snapshot.Original;
            var current = new TerrainGrid(Snapshot.Current.Tiles);
            bool digging = request.operation == TerrainModifyOperation.Dig;
            current.Paint(allowed, digging ? null : config.placementKit);
            var changed = new HashSet<TerrainPoint>(Snapshot.Changed);
            foreach (var point in allowed)
            {
                if (digging && !original.TryGetKit(point, out _)) changed.Remove(point);
                else changed.Add(point);
            }
            if (!Publish(new TerrainModificationSnapshot(original, current, changed)))
            {
                results = results.Select(item => item.Allowed ?
                    new TerrainModifyCellResult(item.Point, TerrainModifyReason.OutputFailed) : item).ToArray();
                return Reply(TerrainModifyReason.OutputFailed, results);
            }
            return Reply(TerrainModifyReason.Allowed, results);
        }

        private TerrainModifyReason Permission(TerrainPoint point, TerrainModifyOperation operation)
        {
            if (!CanModify) return TerrainModifyReason.Disabled;
            if (!config.Includes(point)) return TerrainModifyReason.OutsideMap;
            if (config.OnBoundary(point)) return TerrainModifyReason.Boundary;
            return config.ProtectionAt(point, operation, sourceAnchor).Any() ? TerrainModifyReason.Protected : TerrainModifyReason.Allowed;
        }

        private bool Publish(TerrainModificationSnapshot candidate)
        {
            if (publishing) return false;
            publishing = true;
            try
            {
                if (!publish(candidate)) return false;
                Snapshot = candidate;
                Revision++;
                return true;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                return false;
            }
            finally
            {
                publishing = false;
            }
        }

        private TerrainModifyReceipt Reply(TerrainModifyReason reason, TerrainModifyCellResult[] parts = null) =>
            new TerrainModifyReceipt(reason, Revision, parts);

        public static string Explain(TerrainModifyReason reason) => reason switch
        {
            TerrainModifyReason.Allowed => "可以改造",
            TerrainModifyReason.Disabled => "此地图尚未启用地块改造",
            TerrainModifyReason.OutsideMap => "目标在地图范围外",
            TerrainModifyReason.Boundary => "地图边界受保护",
            TerrainModifyReason.Protected => "目标受作者保护",
            TerrainModifyReason.Empty => "这里没有可挖的地块",
            TerrainModifyReason.NotBreakable => "此地块未开放挖掘",
            TerrainModifyReason.Occupied => "这里已有实体地块",
            TerrainModifyReason.ActorOverlap => "目标格有角色或装置",
            TerrainModifyReason.OutOfRange => "超出工具范围",
            TerrainModifyReason.Obstructed => "工具与目标之间受到阻挡",
            TerrainModifyReason.InvalidTool => "此工具没有改造权限",
            TerrainModifyReason.Stale => "地形已经变化，请重新选格",
            TerrainModifyReason.Duplicate => "这次动作已处理",
            TerrainModifyReason.UnknownPlacement => "没有指定有效的放置地块",
            TerrainModifyReason.OutputFailed => "碰撞或显示无法同步更新",
            TerrainModifyReason.BaselineMismatch => "存档与当前地图基底不一致",
            TerrainModifyReason.StorageError => "无法读取或写入改造存档",
            TerrainModifyReason.NoSave => "尚无地块改造存档",
            TerrainModifyReason.NoSupply => "测试放置件已经用完",
            _ => "改造请求无效"
        };

        private readonly HashSet<string> completedInterests = new HashSet<string>(StringComparer.Ordinal);

        public TerrainInterestPoint FindInterest(string category, Vector2 originInCells) =>
            config.interests.Where(interest => interest != null && interest.active && !string.IsNullOrWhiteSpace(interest.id) &&
                !completedInterests.Contains(interest.id) &&
                (string.IsNullOrEmpty(category) || string.Equals(interest.category, category, StringComparison.Ordinal)))
                .OrderBy(interest => ((Vector2)new Vector2Int(interest.point.x, interest.point.y) + Vector2.one * .5f - originInCells).sqrMagnitude)
                .ThenBy(interest => interest.id, StringComparer.Ordinal).FirstOrDefault();

        public bool CompleteInterest(string id) =>
            CanModify && !string.IsNullOrWhiteSpace(id) &&
            config.interests.Any(interest => interest != null && interest.active && interest.id == id) &&
            completedInterests.Add(id);
    }
}

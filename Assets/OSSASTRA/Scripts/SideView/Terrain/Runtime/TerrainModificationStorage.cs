/* 只保存作者地图之上的增删格与兴趣点进度。存档与基底不符时保留原文件。 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public readonly struct TerrainStorageResult
    {
        public TerrainModifyReason Reason { get; }
        public bool Success => Reason == TerrainModifyReason.Allowed;
        public string Detail { get; }

        internal TerrainStorageResult(TerrainModifyReason reason, string detail = null)
        {
            Reason = reason;
            Detail = string.IsNullOrEmpty(detail) ? TerrainModificationState.Explain(reason) : detail;
        }
    }

    public sealed partial class TerrainModificationState
    {
        private const int SaveFormat = 1;
        public string SampleSavePath => Path.Combine(Application.persistentDataPath, "TerrainWorkshop",
            "Samples", Hash(Encoding.UTF8.GetBytes(MapId ?? "")) + ".json");

        [Serializable]
        private sealed class Delta
        {
            public int format, baseVersion;
            public string mapId, fingerprint;
            public CellEdit[] cells;
            public string[] interests;
        }

        [Serializable]
        private struct CellEdit
        {
            public TerrainPoint point;
            // 空字符串代表清除实体，同材质新放置也保有一条明确的记录。
            public string kit;
        }

        public TerrainStorageResult Save(string path)
        {
            if (!CanModify) return new TerrainStorageResult(TerrainModifyReason.Disabled);
            if (publishing || string.IsNullOrWhiteSpace(path)) return new TerrainStorageResult(TerrainModifyReason.InvalidRequest);
            string temporary = null;
            try
            {
                var destination = Path.GetFullPath(path);
                if (File.Exists(destination))
                {
                    var prior = ReadDelta(destination, out _);
                    if (!prior.Success) return prior;
                }
                var delta = new Delta
                {
                    format = SaveFormat,
                    baseVersion = config.baseVersion,
                    mapId = MapId,
                    fingerprint = fingerprint,
                    cells = Snapshot.Changed.Select(point =>
                    {
                        Snapshot.Current.TryGetKit(point, out string kit);
                        return new CellEdit { point = point, kit = kit ?? "" };
                    }).ToArray(),
                    interests = completedInterests.OrderBy(id => id, StringComparer.Ordinal).ToArray()
                };
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(delta), new UTF8Encoding(false));
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
                return new TerrainStorageResult(TerrainModifyReason.Allowed, "已保存改造结果。");
            }
            catch (Exception error) when (StorageException(error))
            {
                return new TerrainStorageResult(TerrainModifyReason.StorageError, error.Message);
            }
            finally
            {
                if (temporary != null && File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (Exception error) when (StorageException(error)) { Debug.LogWarning(error.Message); }
                }
            }
        }

        public TerrainStorageResult Load(string path, Func<TerrainPoint, TerrainModifyReason> blocking = null)
        {
            if (!CanModify) return new TerrainStorageResult(TerrainModifyReason.Disabled);
            if (publishing || string.IsNullOrWhiteSpace(path)) return new TerrainStorageResult(TerrainModifyReason.InvalidRequest);
            var checkedFile = ReadDelta(path, out Delta delta);
            if (!checkedFile.Success) return checkedFile;

            var original = Snapshot.Original;
            var candidate = new TerrainGrid(original.Tiles);
            var removed = delta.cells.Where(edit => string.IsNullOrEmpty(edit.kit)).Select(edit => edit.point);
            candidate.Paint(removed, null);
            foreach (var added in delta.cells.Where(edit => !string.IsNullOrEmpty(edit.kit)).GroupBy(edit => edit.kit))
                candidate.Paint(added.Select(edit => edit.point), added.Key);
            return Restore(candidate, delta.cells.Select(cell => cell.point), delta.interests, blocking,
                "已重载改造结果。");
        }

        public TerrainStorageResult Reset(Func<TerrainPoint, TerrainModifyReason> blocking = null)
        {
            if (!CanModify) return new TerrainStorageResult(TerrainModifyReason.Disabled);
            if (publishing) return new TerrainStorageResult(TerrainModifyReason.InvalidRequest);
            return Restore(Snapshot.Original, Array.Empty<TerrainPoint>(), Array.Empty<string>(), blocking,
                "已恢复作者地图。");
        }

        private TerrainStorageResult Restore(TerrainGrid candidate, IEnumerable<TerrainPoint> changed,
            IEnumerable<string> interests, Func<TerrainPoint, TerrainModifyReason> blocking, string message)
        {
            if (blocking != null)
            {
                foreach (var cell in candidate.Tiles.Where(cell => !Snapshot.Current.TryGetKit(cell.point, out _)))
                {
                    var reason = blocking(cell.point);
                    if (reason != TerrainModifyReason.Allowed) return new TerrainStorageResult(reason);
                }
            }
            if (!Publish(new TerrainModificationSnapshot(Snapshot.Original, candidate, changed)))
                return new TerrainStorageResult(TerrainModifyReason.OutputFailed);
            completedInterests.Clear();
            completedInterests.UnionWith(interests);
            return new TerrainStorageResult(TerrainModifyReason.Allowed, message);
        }

        private TerrainStorageResult ReadDelta(string path, out Delta delta)
        {
            delta = null;
            try
            {
                if (!File.Exists(path)) return new TerrainStorageResult(TerrainModifyReason.NoSave);
                var stored = JsonUtility.FromJson<Delta>(File.ReadAllText(path));
                if (stored == null || stored.cells == null || stored.interests == null)
                    return new TerrainStorageResult(TerrainModifyReason.StorageError, "地块改造存档不完整，原文件已保留。");
                if (stored.format != SaveFormat || stored.mapId != MapId ||
                    stored.baseVersion != config.baseVersion || stored.fingerprint != fingerprint)
                    return new TerrainStorageResult(TerrainModifyReason.BaselineMismatch);
                if (stored.cells.Select(cell => cell.point).Distinct().Count() != stored.cells.Length ||
                    stored.cells.Any(cell => !ValidStoredCell(cell)))
                    return new TerrainStorageResult(TerrainModifyReason.StorageError, "地块存档含无效变化，原文件已保留。");
                if (stored.interests.Any(id => !config.interests.Any(point => point != null && point.id == id)))
                    return new TerrainStorageResult(TerrainModifyReason.StorageError, "地块存档含未知兴趣点，原文件已保留。");
                delta = stored;
                return new TerrainStorageResult(TerrainModifyReason.Allowed);
            }
            catch (Exception error) when (StorageException(error))
            {
                return new TerrainStorageResult(TerrainModifyReason.StorageError, error.Message);
            }
        }

        private bool ValidStoredCell(CellEdit edit)
        {
            bool originallySolid = Snapshot.Original.TryGetKit(edit.point, out _);
            if (originallySolid && (!config.IsBreakable(edit.point) ||
                Permission(edit.point, TerrainModifyOperation.Dig) != TerrainModifyReason.Allowed)) return false;
            if (string.IsNullOrEmpty(edit.kit)) return originallySolid;
            return edit.kit == config.placementKit && map.Kit(edit.kit) != null &&
                Permission(edit.point, TerrainModifyOperation.Place) == TerrainModifyReason.Allowed;
        }

        private string BaselineFingerprint()
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(map.cellSize);
                writer.Write(config.boundaryWidth);
                writer.Write(config.placementKit ?? "");
                WriteArea(writer, config.bounds);
                var tiles = Snapshot.Original.Tiles.ToArray();
                writer.Write(tiles.Length);
                foreach (var tile in tiles)
                {
                    WritePoint(writer, tile.point);
                    writer.Write(tile.kit);
                }
                var areas = config.breakableAreas.OrderBy(area => area.y).ThenBy(area => area.x)
                    .ThenBy(area => area.width).ThenBy(area => area.height).ToArray();
                writer.Write(areas.Length);
                foreach (var area in areas) WriteArea(writer, area);
                WritePoints(writer, config.breakableCells);
                WritePoints(writer, config.unbreakableCells);
                var sources = config.protections.Where(source => source != null)
                    .OrderBy(source => source.id, StringComparer.Ordinal).ToArray();
                writer.Write(sources.Length);
                foreach (var source in sources)
                {
                    writer.Write(source.id ?? "");
                    writer.Write(source.objectId ?? "");
                    writer.Write(source.blockDig);
                    writer.Write(source.blockPlace);
                    writer.Write(source.padding);
                    WriteArea(writer, source.area);
                    if (source.IsObject)
                    {
                        var contact = sourceAnchor == null ? source.anchor : sourceAnchor(source.objectId);
                        writer.Write(contact.HasValue);
                        if (contact.HasValue) WritePoint(writer, contact.Value);
                    }
                    WritePoints(writer, source.added);
                    WritePoints(writer, source.removed);
                }
                var interests = config.interests.Where(interest => interest != null)
                    .OrderBy(interest => interest.id, StringComparer.Ordinal).ToArray();
                writer.Write(interests.Length);
                foreach (var interest in interests)
                {
                    writer.Write(interest.id ?? "");
                    writer.Write(interest.active);
                    WritePoint(writer, interest.point);
                    writer.Write(interest.category ?? "");
                }
            }
            return Hash(bytes.ToArray());
        }

        private static void WriteArea(BinaryWriter writer, RectInt area)
        {
            writer.Write(area.x);
            writer.Write(area.y);
            writer.Write(area.width);
            writer.Write(area.height);
        }

        private static void WritePoints(BinaryWriter writer, IEnumerable<TerrainPoint> points)
        {
            var sorted = points.Distinct().OrderBy(point => point.y).ThenBy(point => point.x).ToArray();
            writer.Write(sorted.Length);
            foreach (var point in sorted) WritePoint(writer, point);
        }

        private static void WritePoint(BinaryWriter writer, TerrainPoint point)
        {
            writer.Write(point.x);
            writer.Write(point.y);
        }

        private static string Hash(byte[] input)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }

        private static bool StorageException(Exception error) =>
            error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
            error is NotSupportedException;
    }
}

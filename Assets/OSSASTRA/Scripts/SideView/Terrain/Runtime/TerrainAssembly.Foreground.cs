/* 将地图拥有的近镜构图区装入同一份地形解算。重算单区时保留无关分块和碰撞缓存。 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainAssembly
    {
        public static TerrainSolution SolveForegroundRegion(TerrainMap map, TerrainSolution baseline, string regionId)
        {
            if (baseline == null || !baseline.HasTerrain(map) || map.foreground?.enabled != true ||
                string.IsNullOrWhiteSpace(regionId) ||
                map.foreground.regions?.Count(region => region != null && region.id == regionId) != 1)
                return Solve(map);

            // 同一个侧向锚点可供多个构图区引用。旧身份用于处理删除或改名后的所有权移交。
            var links = baseline.ForegroundAnchors.Concat(CollectForegroundAnchors(map)).ToArray();
            var anchors = links.Where(link => link.region == regionId).Select(link => link.anchor).ToHashSet(StringComparer.Ordinal);
            var changed = links.Where(link => anchors.Contains(link.anchor)).Select(link => link.region).ToHashSet(StringComparer.Ordinal);
            changed.Add(regionId);
            return new Solver(map, baseline.Grid, baseline).ReplaceForegroundRegions(baseline, changed);
        }

        internal static IEnumerable<(string region, string anchor)> CollectForegroundAnchors(TerrainMap map)
        {
            if (map?.foreground?.enabled != true || map.foreground.regions == null) yield break;
            foreach (var region in map.foreground.regions)
            {
                if (region == null || string.IsNullOrWhiteSpace(region.id)) continue;
                if (region.preset == TerrainForegroundPreset.Structure && region.anchors != null)
                    foreach (var anchor in region.anchors)
                        if (anchor != null && !string.IsNullOrWhiteSpace(anchor.id))
                            yield return (region.id, TerrainForegroundLayout.StructurePrefix + anchor.id);
                if (region.edits == null) continue;
                foreach (var edit in region.edits)
                    if (edit?.key?.StartsWith(TerrainForegroundLayout.StructurePrefix, StringComparison.Ordinal) == true &&
                        (edit.deleted || edit.locked || edit.rebound))
                        yield return (region.id, edit.key);
            }
        }

        private sealed partial class Solver
        {
            public TerrainSolution ReplaceForegroundRegions(TerrainSolution baseline, HashSet<string> changed)
            {
                PlaceForeground(changed);
                var kept = baseline.Parts.Where(part => part.ForegroundRegionId == null).ToList();
                var composed = baseline.Parts.Where(part => part.ForegroundRegionId != null &&
                    !changed.Contains(part.ForegroundRegionId)).Concat(parts).ToLookup(part => part.ForegroundRegionId);
                foreach (var id in map.foreground.regions.Where(region => region != null).Select(region => region.id).Distinct())
                    kept.AddRange(composed[id]);
                return new TerrainSolution(kept,
                    baseline.Issues.Where(issue => !changed.Contains(issue.ForegroundRegionId)).Concat(issues).ToList(),
                    baseline.blockCells, baseline.decorSurface, baseline.Grid, map, baseline.CollisionBoxes);
            }

            private void PlaceForeground(HashSet<string> onlyRegions = null)
            {
                var composition = map.foreground;
                if (composition?.enabled != true || composition.regions == null) return;

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var region in composition.regions)
                {
                    if (region == null || (onlyRegions != null && !onlyRegions.Contains(region.id))) continue;
                    if (string.IsNullOrWhiteSpace(region.id) || !seen.Add(region.id))
                    {
                        issues.Add(new TerrainIssue
                        {
                            ForegroundRegionId = region.id,
                            Key = "fg:region:" + region.id, Slot = TerrainSlot.Attached,
                            Position = region.bounds.center * cell,
                            Message = "构图区身份为空或重复，请为它分配独立身份。"
                        });
                        continue;
                    }
                    var solved = TerrainForegroundLayout.Solve(map, region);
                    parts.AddRange(solved.Parts);
                    issues.AddRange(solved.Issues);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal enum TerrainFamilyTrialMode { Current, SelectedOnly, Empty, Custom }

    // Detached fixtures use the same rectangle permissions and solver as the Scene brush.
    internal sealed class TerrainFamilyTrial : IDisposable
    {
        internal TerrainMap Map { get; private set; }
        internal TerrainSolution Solution { get; private set; }
        internal TerrainDecorGroup Group { get; private set; }
        internal Rect Frame { get; private set; }
        internal Vector2 Marker { get; private set; }
        internal int CandidateCount { get; private set; }
        internal int SlotHits { get; private set; }
        internal string[] Messages { get; private set; }
        private TerrainFamily family;
        private TerrainKit fallback;

        internal static TerrainFamilyTrial Build(TerrainMap source, TerrainKit kit, TerrainDecorGroup application,
            TerrainFamilyRole role, TerrainSlot side, TerrainSlot other, TerrainFamilyMember selected,
            TerrainFamilyTrialMode mode, int seed, TerrainArt[] choices = null)
        {
            if (source == null || application?.family == null)
                throw new ArgumentException("试铺需要地图与素材族。");
            var trial = new TerrainFamilyTrial();
            try
            {
                trial.Map = Create<TerrainMap>();
                trial.Map.cellSize = float.IsNaN(source.cellSize) || float.IsInfinity(source.cellSize) ? 1f : source.cellSize;
                trial.Map.referencePixelsPerCell = source.referencePixelsPerCell;
                trial.Map.scalePresetVersion = source.scalePresetVersion;
                var layers = source.layers?.Where(l=>l!=null).Select(l=>l.Copy()).ToArray();
                if (layers != null && layers.Length != 0) trial.Map.layers = layers;
                trial.Map.EnsureDecorLayers();
                // The fixture uses only the terrain and the chosen decor layer. A scene background
                // assigned to another layer should never obscure the sample.
                foreach (var layer in trial.Map.layers)
                {
                    layer.solo = false;
                    layer.visible = layer.kind == TerrainLayerKind.Body || layer.kind == TerrainLayerKind.Border ||
                        layer.Id == application.outputLayerId;
                }
                var matchingKit = source.kits?.FirstOrDefault(k=>k!=null && k.Id==application.kit);
                kit = matchingKit ?? kit ?? source.kits?.FirstOrDefault(k=>k!=null);
                if (kit == null || string.IsNullOrWhiteSpace(kit.Id))
                {
                    trial.fallback = Create<TerrainKit>();
                    trial.fallback.SetAuthoringId(string.IsNullOrWhiteSpace(application.kit) ? "trial-terrain" : application.kit);
                    kit = trial.fallback;
                }
                trial.Map.kits = new[] {kit};
                trial.family = Object.Instantiate(application.family);
                trial.family.hideFlags = HideFlags.HideAndDontSave;
                var sourceMembers = application.FamilyMembers;
                trial.family.members = sourceMembers?.Select(m => m?.CopyMember()).ToList() ?? new List<TerrainFamilyMember>();
                trial.Group = application.ForNewMap();
                trial.Group.id = "family-trial";
                trial.Group.family = trial.family;
                trial.Group.useLocalFamilyMembers = false;
                trial.Group.enabled = true;
                // The solver hashes decimal seeds. Adjacent small integers often give visually
                // identical sequences; space trial rerolls apart while preserving the authored first seed.
                trial.Group.seed = unchecked(application.seed + seed * 15485863);
                trial.Map.decorGroups.Add(trial.Group);

                trial.MakeFixture(role, side, other, kit.Id);
                trial.ConfigureCandidates(sourceMembers, role, side, other, selected, mode, choices);
                trial.Solution = TerrainAssembly.Solve(trial.Map);
                var matches = trial.family.members.Where(m=>m!=null && m.enabled &&
                    m.Matches(role,side,other) && TerrainFamilySlots.CanEnable(trial.family,m)).ToArray();
                trial.CandidateCount = matches.Length;
                var hits = trial.Solution.Parts.Where(p=>p.DecorGroup == trial.Group &&
                    matches.Any(m=>m.art==p.Art && TerrainFamily.MatchesPart(p,m))).ToArray();
                trial.SlotHits = hits.Length;
                if (TerrainFamilySlots.IsCorner(role))
                {
                    // Fit the joint itself, independent of the longer runs needed for solving.
                    // A temporary very large library image still fits in the shared comparison view.
                    float cell = TerrainScale.Cell(trial.Map);
                    var halfView = Vector2.one * (2.4f * cell);
                    foreach (var piece in hits)
                    {
                        var bounds = piece.Bounds;
                        var reach = Vector2.Max(trial.Marker-bounds.min,bounds.max-trial.Marker);
                        halfView = Vector2.Max(halfView,reach + Vector2.one * (.45f*cell));
                    }
                    trial.Frame = new Rect(trial.Marker-halfView,2*halfView);
                }
                trial.Messages = trial.Solution.Issues.Where(i=>i.Key == trial.Group.id || 
                    i.Key?.StartsWith(trial.Group.id+":",StringComparison.Ordinal)==true)
                    .OrderBy(i=>(i.Position-trial.Marker).sqrMagnitude).Select(i=>i.Message).Distinct().ToArray();
                return trial;
            }
            catch { trial.Dispose(); throw; }
        }

        private static T Create<T>() where T : ScriptableObject
        {
            var obj = ScriptableObject.CreateInstance<T>();
            obj.hideFlags = HideFlags.HideAndDontSave;
            return obj;
        }

        private void ConfigureCandidates(List<TerrainFamilyMember> original,TerrainFamilyRole role,TerrainSlot side,
            TerrainSlot other,TerrainFamilyMember selected,TerrainFamilyTrialMode mode,TerrainArt[] choices)
        {
            if (mode == TerrainFamilyTrialMode.Current) return;
            var custom = new HashSet<TerrainArt>((choices ?? Array.Empty<TerrainArt>()).Where(a=>a!=null));
            if (mode == TerrainFamilyTrialMode.Custom)
            {
                // Share the authoring calibration for previously unassigned images, using the
                // original slot as the reference even when all its current images are unchecked.
                foreach (var art in (choices ?? Array.Empty<TerrainArt>()).Distinct())
                {
                    var member = TerrainFamilySlots.CreateMember(family,role,side,other,art,Map);
                    if (member == null) continue;
                    family.members.Add(member);
                    member.enabled = TerrainFamilySlots.CanEnable(family,member);
                }
            }
            int selectedIndex = original?.IndexOf(selected) ?? -1;
            var requested = new List<TerrainFamilyMember>();
            for(int i = 0; i < family.members.Count; i++)
            {
                var member = family.members[i];
                if (member == null || !member.Matches(role,side,other)) continue;
                bool include = mode == TerrainFamilyTrialMode.SelectedOnly && i == selectedIndex ||
                    mode == TerrainFamilyTrialMode.Custom && custom.Contains(member.art);
                member.enabled = false;
                if (include) requested.Add(member);
            }
            // Re-evaluate the profile with the trial selection. Unchecked straights must
            // not veto its first member, and an explicitly picked disabled image can be tried.
            foreach (var member in requested)
                member.enabled = TerrainFamilySlots.CanEnable(family,member);
        }

        private void MakeFixture(TerrainFamilyRole role,TerrainSlot side,TerrainSlot other,string kitId)
        {
            bool corner = TerrainFamilySlots.IsCorner(role);
            bool vertical = side == TerrainSlot.Left || side == TerrainSlot.Right;
            int axis = vertical ? 1 : 0;
            float longest = 1;
            foreach (var m in family.members)
                if (m != null && !float.IsNaN(m.size.x) && !float.IsNaN(m.size.y) &&
                    (m.coverSide == side || corner && m.coverSide == other))
                    longest = Mathf.Max(longest,m.size.x,m.size.y);
            // Cap only the synthetic room dimensions. Oversized pieces keep their authored scale
            // and may correctly fail to fit, just as they would on a real short ledge.
            float half = Mathf.Clamp(longest * 2.7f,4.5f,16f);
            Vector2 size;
            Vector2 marker = Vector2.zero;
            Rect allow;
            if (corner)
            {
                allow = Rect.MinMaxRect(-half,-half,half,half);
                size = Vector2.one*(2*half+1);
            }
            else
            {
                float length = 2*half;
                if (role == TerrainFamilyRole.Short) length = ShortRunLength(side,axis);
                var strip = vertical ? new Vector2(.3f,length) : new Vector2(length,.3f);
                allow = new Rect(-.5f*strip,strip);
                if (role == TerrainFamilyRole.LowEnd) marker[axis] = -.5f*length;
                if (role == TerrainFamilyRole.HighEnd) marker[axis] = .5f*length;
                float cross = Mathf.Clamp(longest+1.5f,3,8);
                float along = Mathf.Max(4,length+1.5f);
                size = vertical ? new Vector2(cross,along) : new Vector2(along,cross);
            }
            Group.regions.Add(new TerrainDecorRegion {kind=TerrainDecorRegionKind.Allow,rect=allow});
            // Leave all uninteresting outside edges beyond the crop. The two signs select
            // solid quadrants relative to the requested outward normals.
            int xExtent = Mathf.CeilToInt(size.x*.5f)+2, yExtent = Mathf.CeilToInt(size.y*.5f)+2;
            for (int y=-yExtent; y<yExtent; y++)
                for (int x=-xExtent; x<xExtent; x++)
                {
                    bool filled = Behind(side,x,y);
                    if (corner)
                        filled = role==TerrainFamilyRole.Convex ? filled && Behind(other,x,y) : filled || Behind(other,x,y);
                    if (filled) Map.tiles.Add(new TerrainTile(new TerrainPoint(x,y),kitId));
                }
            float cell = TerrainScale.Cell(Map);
            Frame = new Rect(-.5f*size*cell,size*cell);
            Marker = marker*cell;
        }

        private float ShortRunLength(TerrainSlot side,int axis)
        {
            // FamilyStraight substitutes a whole clump once a straight or both natural
            // ends no longer fit. The fixture approaches that threshold from below,
            // independent of the short images being compared (including an empty slot).
            var neighbors = family.members.Where(m=>m!=null && m.enabled && m.coverSide==side &&
                TerrainFamilySlots.CanEnable(family,m)).ToArray();
            float straight = neighbors.Where(m=>m.role==TerrainFamilyRole.Straight)
                .Select(m=>(m.span.y-m.span.x)*m.size[axis]).Where(length=>length>.05f).DefaultIfEmpty(.86f).Min();
            float low = neighbors.Where(m=>m.role==TerrainFamilyRole.LowEnd)
                .Select(m=>m.span.y*m.size[axis]).DefaultIfEmpty(0).Min();
            float high = neighbors.Where(m=>m.role==TerrainFamilyRole.HighEnd)
                .Select(m=>(1-m.span.x)*m.size[axis]).DefaultIfEmpty(0).Min();
            return Mathf.Clamp(Mathf.Max(straight,low+high)-.001f,.05f,30f);
        }

        private static bool Behind(TerrainSlot face,int x,int y)
        {
            switch (face)
            {
                case TerrainSlot.Left: return x>=0;
                case TerrainSlot.Right: return x<0;
                case TerrainSlot.Ceiling: return y>=0;
                default: return y<0;
            }
        }

        public void Dispose()
        {
            if (Map != null) Object.DestroyImmediate(Map);
            if (family != null) Object.DestroyImmediate(family);
            if (fallback != null) Object.DestroyImmediate(fallback);
            Solution = null;
            Group = null;
        }
    }
}

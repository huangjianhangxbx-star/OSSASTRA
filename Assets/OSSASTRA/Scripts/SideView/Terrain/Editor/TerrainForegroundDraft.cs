using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed class TerrainForegroundDraft
    {
        public readonly Rect Area;
        public readonly TerrainSolution Preview;
        private readonly List<TerrainDecorEdit> instances;

        public TerrainForegroundDraft(TerrainMap map,TerrainDecorGroup group,Rect selection)
        {
            Area=selection;
            var copy=UnityEngine.Object.Instantiate(map);
            try{
                var g=copy.decorGroups.Single(x=>x.id==group.id);
                copy.decorGroups=new List<TerrainDecorGroup>{g};
                g.draftForeground=false;
                var existing=g.regions.Where(r=>r.kind==TerrainDecorRegionKind.Allow).ToArray();
                g.regions.RemoveAll(r=>r.kind==TerrainDecorRegionKind.Allow);
                IEnumerable<Rect> areas=existing.Length==0?new[]{selection}:existing.Select(r=>Rect.MinMaxRect(
                    Mathf.Max(selection.xMin,r.rect.xMin),Mathf.Max(selection.yMin,r.rect.yMin),
                    Mathf.Min(selection.xMax,r.rect.xMax),Mathf.Min(selection.yMax,r.rect.yMax)));
                foreach(var area in areas.Where(r=>r.width>0 && r.height>0))
                    g.regions.Add(new TerrainDecorRegion{kind=TerrainDecorRegionKind.Allow,rect=area});
                var parts=TerrainAssembly.Solve(copy).Parts.Where(p=>p.DecorGroup==g &&
                    g.edits.All(e=>e.key!=p.Key) && selection.Contains(p.DecorAnchor)).ToList();
                instances=parts.Select(p=>TerrainDecorEdit.From(p,map.cellSize)).ToList();
                foreach(var p in parts)p.DecorGroup=group;
                Preview=new TerrainSolution(parts,new List<TerrainIssue>());
            }finally{UnityEngine.Object.DestroyImmediate(copy);}
        }

        public void Apply(TerrainDecorGroup group)
        {
            if(!group.draftForeground || !group.Foreground)throw new InvalidOperationException("仅能采用当前前景组的草案");
            var touched=new HashSet<string>(group.edits.Select(e=>e.key));
            group.accepted.RemoveAll(e=>Area.Contains(e.position) && !touched.Contains(e.key));
            group.accepted.AddRange(instances.Where(e=>!touched.Contains(e.key)).Select(e=>e.Copy()));
        }
    }
}

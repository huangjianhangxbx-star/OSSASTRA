using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private int pieceControl;
        private Vector2 pieceDown,piecePointer,lastPick;
        private TerrainPieceEdit dragPiece;
        private TerrainStamp dragStamp;
        private Vector2 stampStart;
        private bool sizeGesture,pieceDragged,haveLastPick,showPieceRecords;
        private int overlapIndex;

        // Use the same two triangles, UV orientation and vertex alpha as NgTerrainPatch.
        internal static bool PieceUV(TerrainPart p,Vector2 point,out Vector2 uv,out float alpha)
        {
            float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            bool InTriangle(Vector2 a,Vector2 b,Vector2 c,out Vector3 w) {
                Vector2 ab=b-a,ac=c-a,rel=point-a;
                float det=Cross(ab,ac); w=default;
                if(Mathf.Abs(det)<1e-9f)return false;
                float y=Cross(rel,ac)/det,z=Cross(ab,rel)/det;
                w=new Vector3(1-y-z,y,z);
                return w.x>=-.00001f && y>=-.00001f && z>=-.00001f;
            }
            float Opacity(int i)=>(p.FadeVertices&(1<<i))!=0?0f:1f;
            uv=default; alpha=0;
            Vector2 t;
            if(InTriangle(p.A,p.B,p.C,out var w)) {
                t=new Vector2(w.z,w.y+w.z);
                alpha=(w.x*Opacity(0)+w.y*Opacity(1)+w.z*Opacity(2))*p.Tint.a;
            } else if(InTriangle(p.A,p.C,p.D,out w)) {
                t=new Vector2(w.y+w.z,w.y);
                alpha=(w.x*Opacity(0)+w.y*Opacity(2)+w.z*Opacity(3))*p.Tint.a;
            } else return false;
            if(p.FlipX)t.x=1-t.x;
            if(p.FlipY)t.y=1-t.y;
            uv=Rect.NormalizedToPoint(p.UV,t);
            return true;
        }

        internal static TerrainPart[] VisibleRayHits(TerrainMap map, TerrainSolution solution, Transform mapRoot, Ray ray,
            Func<TerrainPart,bool> eligible)
        {
            if (solution == null) return Array.Empty<TerrainPart>();
            var points = new System.Collections.Generic.Dictionary<Matrix4x4, Vector2?>();
            bool Hit(TerrainPart part)
            {
                if (!eligible(part)) return false;
                var display = TerrainWorkshopBake.DisplayPlane(mapRoot, map, part);
                if (!points.TryGetValue(display, out var local))
                {
                    local = TerrainLayerSpace.TryAuthorPoint(display, ray, out var xy)
                        ? xy : (Vector2?)null;
                    points.Add(display, local);
                }
                return local.HasValue && part.Bounds.Contains(local.Value) && DecorPixelVisible(part, local.Value);
            }
            return solution.Parts.Where(Hit).Reverse().OrderByDescending(p => p.SortOrder(map))
                .GroupBy(p=>(p.Layer,p.LayerId,p.DecorGroup?.id,p.Kit,p.Key)).Select(g=>g.First()).ToArray();
        }

        private TerrainPart PickVisiblePiece(Ray ray)
        {
            var hits = VisibleRayHits(map,result,root.transform,ray,p => IsLayerShown(p.Layer,p.LayerId) &&
                (!InspectingFocusedLayer || map.Layer(p.Layer,p.LayerId)?.Id == focusedLayerId));
            var ev=Event.current;
            Vector2 cursor = ev?.mousePosition ?? Vector2.zero;
            overlapIndex=ev!=null && (ev.control || ev.command) && haveLastPick && (lastPick-cursor).sqrMagnitude<4f?
                overlapIndex+1:0;
            haveLastPick=true;lastPick=cursor;
            if(hits.Length==0)return null;
            overlapIndex%=hits.Length;
            var hit=hits[overlapIndex];
            status=$"选中 {map.Layer(hit.Layer,hit.LayerId)?.label} · {overlapIndex+1}/{hits.Length}，Ctrl / Cmd 点击切换重叠件";
            return hit;
        }

        private TerrainPieceEdit RecordFor(TerrainPart part)=>map?.pieceEdits?.LastOrDefault(e=>e!=null && e.key==part.Key && e.kit==part.Kit);

        private TerrainPieceEdit EditableSnapshot(TerrainPart part)
        {
            var existing=RecordFor(part);
            return existing!=null?existing.Copy():TerrainPieceEdit.Capture(result,part,TerrainScale.Cell(map));
        }

        private void StorePiece(TerrainPieceEdit edit,string label)
        {
            Edit(label,()=>{
                map.pieceEdits.RemoveAll(e=>e!=null && e.key==edit.key && e.kit==edit.kit);
                map.pieceEdits.Add(edit);
            });
            picked=result?.Parts.FirstOrDefault(p=>p.Key==edit.key && p.Kit==edit.kit);
            issue=result?.Issues.FirstOrDefault(i=>i.Key==edit.key && i.Kit==edit.kit);
            if(issue!=null)status=issue.Message;
            if(edit.deleted || issue!=null)showPieceRecords=true;
            SceneView.RepaintAll();Repaint();
        }

        private void RestorePiece(TerrainPieceEdit edit)
        {
            Edit("恢复自动石边",()=>{
                map.pieceEdits.RemoveAll(e=>e!=null && e.key==edit.key && e.kit==edit.kit);
                map.overrides.RemoveAll(e=>e!=null && e.key==edit.key);
            });
            picked=result?.Parts.FirstOrDefault(p=>p.Key==edit.key && p.Kit==edit.kit);issue=null;
        }

        private TerrainArt[] LegalPieceArt(TerrainPart p)
        {
            var owner=map.Kit(p.Kit);
            if(owner==null)return Array.Empty<TerrainArt>();
            if(p.Key.StartsWith("block:",StringComparison.Ordinal))return new[]{owner.blockArt}.Where(a=>a!=null).ToArray();
            if(p.HorizontalSource!=null)return Array.Empty<TerrainArt>(); // Dedicated joint controls use direction and both source edges.
            return owner.rules.Where(r=>r!=null && r.slot==p.Slot && r.art!=null && r.art.Image!=null &&
                (p.Rule==null || (r.placement==p.Rule.placement && Mathf.Approximately(r.span,p.Rule.span) &&
                 Mathf.Approximately(r.spacing,p.Rule.spacing) && Mathf.Approximately(r.overlap,p.Rule.overlap) &&
                 r.rotate==p.Rule.rotate))).Select(r=>r.art).Distinct().ToArray();
        }

        private bool ApplyShelfToPiece(TerrainArt art)
        {
            if(!CanEdit || picked==null || art==null || art.Image==null || map.Layer(picked.Layer,picked.LayerId)?.locked==true)return false;
            if(picked.DecorGroup!=null) {
                var g=picked.DecorGroup;
                if(g.locked || picked.Locked || !CanWriteDecorTarget(g))return false;
                TerrainFamilyMember member=null;
                if(g.family!=null){
                    member=g.FamilyMembers.FirstOrDefault(m=>m!=null && m.enabled && m.art==art && TerrainFamily.MatchesPart(picked,m));
                    if(member==null)return false;
                }else if(!g.candidates.Any(c=>c!=null && c.art==art && c.status==TerrainDecorStatus.Ready))return false;
                string key=picked.Key;
                var old=g.edits.Find(e=>e!=null && e.key==key);
                var item=old!=null?old.Copy():TerrainDecorEdit.From(picked,map.cellSize);
                CommitDecorTransform(g,item,art,item.position,item.size,member);
                picked=result?.Parts.FirstOrDefault(p=>p.DecorGroup==g && p.Key==key);
                return true;
            }
            if(picked.Key.StartsWith("stamp:",StringComparison.Ordinal)) {
                var stamp=StampFor(picked);
                if(stamp==null || stamp.locked)return false;
                Edit("替换手摆图件",()=>stamp.art=art);
                picked=result?.Parts.FirstOrDefault(p=>p.Key=="stamp:"+stamp.id);return true;
            }
            if(picked.Layer!=TerrainLayerKind.Border || picked.Locked || !LegalPieceArt(picked).Contains(art)){
                status="该图件未获准用于此处。可在对应主题槽设定候选，或选自由摆放。";return false;
            }
            var edit=EditableSnapshot(picked);
            var chosen=map.Kit(picked.Kit)?.rules.FirstOrDefault(r=>r!=null && r.slot==picked.Slot && r.art==art);
            return ReplaceBorder(edit,chosen,art);
        }

        private bool ReplaceBorder(TerrainPieceEdit edit,TerrainRule chosen,TerrainArt art)
        {
            if(chosen!=null){
                // Resolve the selected rule's own span, anchor, rotation, UVs and adjoining
                // wall trim, using a transient map. Commit only this item's resulting art.
                var probe=Instantiate(map);
                try {
                    probe.hideFlags=HideFlags.HideAndDontSave;
                    probe.pieceEdits.RemoveAll(e=>e!=null && e.key==edit.key && e.kit==edit.kit);
                    probe.overrides.RemoveAll(e=>e!=null && e.key==edit.key);
                    probe.overrides.Add(new TerrainOverride{key=edit.key,art=art,rule=chosen});
                    var solved=TerrainAssembly.Solve(probe);
                    var match=solved.Parts.FirstOrDefault(p=>p.Key==edit.key && p.Kit==edit.kit && p.Art==art);
                    if(match==null){status="当前轮廓无法装配该候选，请恢复自动或选择其他图件。";return false;}
                    var snapshot=TerrainPieceEdit.Capture(solved,match,TerrainScale.Cell(map));
                    edit.fragments=snapshot.fragments;edit.rule=snapshot.rule;edit.replacement=null;
                } finally {DestroyImmediate(probe);}
            } else edit.replacement=art;
            StorePiece(edit,"替换基础石边单件");return true;
        }

        private void RerollPiece(TerrainPart part,TerrainArt[] allowed,int seed)
        {
            var owner=map.Kit(part.Kit);
            var rules=owner.rules.Where(r=>r!=null && r.weight>0 && r.slot==part.Slot && allowed.Contains(r.art) &&
                (part.Rule==null || (r.placement==part.Rule.placement && Mathf.Approximately(r.span,part.Rule.span) &&
                Mathf.Approximately(r.spacing,part.Rule.spacing) && Mathf.Approximately(r.overlap,part.Rule.overlap) && r.rotate==part.Rule.rotate))).ToArray();
            if(rules.Length==0){status="当前槽位没有启用的加权候选。";return;}
            uint hash=2166136261;
            foreach(char c in FormattableString.Invariant($"{owner.Id}|{part.Key}|{seed}")) hash=unchecked((hash^c)*16777619);
            float remaining=(hash&0xffffff)/16777216f*rules.Sum(r=>r.weight);
            var chosen=rules[rules.Length-1];
            foreach(var r in rules){remaining-=r.weight;if(remaining<=0){chosen=r;break;}}
            var edit=EditableSnapshot(part);edit.localSeed=seed;
            ReplaceBorder(edit,chosen,chosen.art);
        }

        private bool DrawPieceInspection()
        {
            if(picked==null || picked.DecorGroup!=null)return false;
            if(picked.Key.StartsWith("stamp:",StringComparison.Ordinal)) {
                string key=picked.Key;
                var stamp=StampFor(picked);
                if(stamp==null)return false;
                using(new EditorGUI.DisabledScope(!CanEdit || map.Layer(stamp.layer,stamp.layerId)?.locked==true)) {
                    bool locked=EditorGUILayout.Toggle("锁定手摆件",stamp.locked);
                    if(locked!=stamp.locked)Edit("修改手摆锁定",()=>stamp.locked=locked);
                    using(new EditorGUI.DisabledScope(stamp.locked)) {
                        var position=EditorGUILayout.Vector2Field("位置（格）",stamp.position);
                        var size=EditorGUILayout.Vector2Field("尺寸（格）",stamp.size);
                        if(size.x>0 && size.y>0 && (size!=stamp.size || position!=stamp.position)){
                            if(!string.IsNullOrEmpty(stamp.anchor) && position!=stamp.position)status="此件固定于支撑，改变位置请重新手摆。";
                            else Edit("调整手摆件",()=>{stamp.position=position;stamp.size=size;});
                        }
                        if(GUILayout.Button("删除手摆件")){Edit("删除手摆件",()=>map.stamps.Remove(stamp));picked=null;return true;}
                    }
                }
                picked=result?.Parts.FirstOrDefault(p=>p.Key==key);return true;
            }
            if(picked.Layer!=TerrainLayerKind.Border)return false;
            var part=picked;
            var record=RecordFor(part);
            string kind=part.Key.StartsWith("block:",StringComparison.Ordinal)?"完整石台 · 外露裁片":
                part.HorizontalSource!=null?"接墙构件":part.Start!=part.End?"轮廓带单件":"角部单件";
            EditorGUILayout.LabelField(kind+" · "+map.name+" / "+map.Layer(part.Layer)?.label,EditorStyles.boldLabel);
            DrawPieceSource(part);
            var bounds=result.Parts.Where(p=>p.Key==part.Key && p.Kit==part.Kit).Select(p=>p.Bounds).ToArray();
            if(bounds.Length>0)EditorGUILayout.LabelField("可见跨度",string.Format("{0:0.##} × {1:0.##} 世界单位",
                bounds.Max(b=>b.xMax)-bounds.Min(b=>b.xMin),bounds.Max(b=>b.yMax)-bounds.Min(b=>b.yMin)));
            using(new EditorGUI.DisabledScope(!CanEdit || map.Layer(part.Layer)?.locked==true)){
                if(part.HorizontalSource!=null && record==null)DrawJointInspection();
                bool locked=record?.locked??part.Locked;
                if(GUILayout.Button(locked?"解除单件锁定":"锁定当前结果")){
                    var edit=EditableSnapshot(part);edit.locked=!locked;StorePiece(edit,"修改石边单件锁定");return true;
                }
                using(new EditorGUI.DisabledScope(locked)){
                    var allowed=LegalPieceArt(part);
                    if(allowed.Length>0) {
                        int cur=Array.IndexOf(allowed,part.Art)+1;
                        var labels=(new[]{"选择合法候选"}).Concat(allowed.Select(a=>a.name)).ToArray();
                        int next=EditorGUILayout.Popup("本件候选",cur,labels);
                        if(next>0 && next!=cur){ApplyShelfToPiece(allowed[next-1]);return true;}
                        if(allowed.Length>1) {
                            int oldSeed=record?.localSeed??0;
                            int seed=EditorGUILayout.DelayedIntField("本件换样种子",oldSeed);
                            if(seed!=oldSeed){RerollPiece(part,allowed,seed);return true;}
                            if(GUILayout.Button("按权重只换这一件")){RerollPiece(part,allowed,unchecked(oldSeed+1));return true;}
                        }
                    }
                    bool linear=part.Start!=part.End && !part.Key.StartsWith("block:",StringComparison.Ordinal);
                    float along=record?.slide??0f,scale=record?.scale??1f;
                    float newAlong=linear?EditorGUILayout.DelayedFloatField("沿边移动（格）",along):along;
                    float newScale=Mathf.Clamp(EditorGUILayout.DelayedFloatField("单件倍率",scale),.5f,2f);
                    if(!Mathf.Approximately(newAlong,along)||!Mathf.Approximately(newScale,scale)){
                        var edit=EditableSnapshot(part);edit.slide=newAlong;edit.scale=newScale;
                        StorePiece(edit,"调整石边单件");return true;
                    }
                    if(GUILayout.Button("删除石边并留白")){
                        var edit=EditableSnapshot(part);edit.deleted=true;StorePiece(edit,"保留石边留白");return true;
                    }
                }
                if(record!=null && GUILayout.Button("恢复本件自动布置"))RestorePiece(record);
            }
            return true;
        }

        private void DrawPieceSource(TerrainPart part)
        {
            if(part.Art==null || part.Art.Image==null)return;
            var art=part.Art;
            var image=art.Image;
            var rect=GUILayoutUtility.GetRect(1,96,GUILayout.ExpandWidth(true));
            if(Event.current.type==EventType.Repaint){
                EditorGUI.DrawRect(rect,new Color(.09f,.11f,.12f));
                float ratio=Mathf.Min((rect.width-8)/image.width,(rect.height-4)/image.height);
                var frame=new Rect(rect.center.x-image.width*ratio*.5f,rect.center.y-image.height*ratio*.5f,image.width*ratio,image.height*ratio);
                GUI.DrawTexture(frame,image,ScaleMode.StretchToFill,true);
                foreach(var p in result.Parts.Where(p=>p.Layer==part.Layer && p.Key==part.Key && p.Kit==part.Kit && p.Art==art)){
                    var uv=p.UV;var r=new Rect(frame.x+uv.xMin*frame.width,frame.y+(1-uv.yMax)*frame.height,uv.width*frame.width,uv.height*frame.height);
                    var color=new Color(.45f,.91f,.85f);
                    EditorGUI.DrawRect(new Rect(r.x,r.y,r.width,1),color);
                    EditorGUI.DrawRect(new Rect(r.x,r.yMax-1,r.width,1),color);
                    EditorGUI.DrawRect(new Rect(r.x,r.y,1,r.height),color);
                    EditorGUI.DrawRect(new Rect(r.xMax-1,r.y,1,r.height),color);
                }
            }
            EditorGUILayout.LabelField($"{art.name} · 原图 {image.width} × {image.height} px  /  登记裁区 {art.Pixels.ToString("F0")}",EditorStyles.wordWrappedMiniLabel);
            if(GUILayout.Button("定位本件原图",EditorStyles.miniButton))Ping(art.sprite!=null?(UnityEngine.Object)art.sprite:image);
        }

        private void DrawPieceRecords()
        {
            if(map?.pieceEdits==null || map.pieceEdits.Count==0)return;
            showPieceRecords=EditorGUILayout.Foldout(showPieceRecords,$"石边人工记录与留白（{map.pieceEdits.Count}）",true);
            if(!showPieceRecords)return;
            foreach(var edit in map.pieceEdits.ToArray()){
                if(edit==null)continue;
                using(new EditorGUILayout.HorizontalScope()){
                    var missing=result?.Issues.Any(v=>v.Key==edit.key && v.Kit==edit.kit)??false;
                    GUILayout.Label((missing?"支撑失效":edit.deleted?"留白":edit.locked?"锁定":"手调")+" · "+TerrainWorkshopShelf.Label(edit.slot)+" "+edit.pivot.ToString("F1"));
                    if(GUILayout.Button("定位",GUILayout.Width(42)))FrameDecor(edit.TransformPoint(edit.pivot));
                    using(new EditorGUI.DisabledScope(!CanEdit || map.Layer(TerrainLayerKind.Border)?.locked==true))
                        if(GUILayout.Button("恢复自动",GUILayout.Width(76))){RestorePiece(edit);return;}
                }
            }
        }

        private TerrainStamp StampFor(TerrainPart part)
        {
            if (part?.Key == null || !part.Key.StartsWith("stamp:", StringComparison.Ordinal)) return null;
            string key = part.Key.Substring(6);
            return map.stamps.Find(s => s != null && !string.IsNullOrEmpty(s.id) && s.id == key) ??
                (int.TryParse(key, out int index) && index >= 0 && index < map.stamps.Count &&
                string.IsNullOrEmpty(map.stamps[index]?.id) ? map.stamps[index] : null);
        }

        private bool HandlePieceGesture(SceneView view,Event e,int id,Ray ray)
        {
            if(e.type==EventType.MouseDown && e.button==0 && !e.alt && HandleUtility.nearestControl==id) {
                if (InspectingFocusedLayer && SelectFocusedScenePiece(e.mousePosition, map.Layer(focusedLayerId)))
                {
                    e.Use();
                    view.Repaint();
                    return true;
                }
                Inspect(ray);
                var layer = picked == null ? null : map.Layer(picked.Layer,picked.LayerId);
                if (picked != null && !picked.Locked && layer != null && !layer.locked) {
                    var display = EditingPlane(layer, picked.DecorAttached);
                    if (TryPointer(display, ray, out var down)) {
                        dragStamp = StampFor(picked);
                        if (dragStamp != null && !string.IsNullOrEmpty(dragStamp.anchor)) dragStamp = null;
                        if (dragStamp != null) stampStart = dragStamp.position;
                        if (picked.Layer == TerrainLayerKind.Border) dragPiece = EditableSnapshot(picked);
                        if (dragPiece != null || dragStamp != null) {
                            RememberGesture(view, display, layer.Id);
                            sizeGesture=e.shift && dragPiece!=null;
                            pieceControl=id;GUIUtility.hotControl=id;pieceDown=piecePointer=down;pieceDragged=false;
                        }
                    }
                }
                e.Use();view.Repaint();return true;
            }
            if(pieceControl==0 || GUIUtility.hotControl!=pieceControl)return false;
            var owner = picked == null ? null : map.Layer(picked.Layer,picked.LayerId);
            if (owner == null || owner.locked || !GestureMatches(view, EditingPlane(owner,picked.DecorAttached),owner.Id))
            { CancelDepthGesture(); return true; }
            if (!TryPointer(gestureDisplay, ray, out var local)) return true;
            if(e.type==EventType.KeyDown && e.keyCode==KeyCode.Escape || e.type==EventType.Ignore || e.type==EventType.MouseLeaveWindow){
                CancelPieceGesture();if(e.type==EventType.KeyDown)e.Use();view.Repaint();return true;
            }
            if(e.type==EventType.MouseDrag){
                piecePointer=local;pieceDragged|=(local-pieceDown).magnitude>.02f*map.cellSize;
                e.Use();view.Repaint();return true;
            }
            if(e.type==EventType.MouseUp && e.button==0){
                piecePointer=local;
                var stamp=dragStamp;
                var position=stampStart+(local-pieceDown)/TerrainScale.Cell(map);
                var adjusted=dragPiece==null?null:PiecePreview();
                bool commit=pieceDragged && (stamp!=null || sizeGesture || dragPiece.Linear);
                CancelPieceGesture();
                if(commit && stamp!=null) {
                    string key=picked.Key;
                    Edit("拖动本层手摆件",()=>stamp.position=position);
                    picked=result?.Parts.FirstOrDefault(p=>p.Key==key && map.Layer(p.Layer,p.LayerId)==owner);
                }
                else if(commit)StorePiece(adjusted,"拖动石边单件");
                e.Use();view.Repaint();return true;
            }
            return false;
        }

        private TerrainPieceEdit PiecePreview()
        {
            var edit=dragPiece.Copy();
            var delta=(piecePointer-pieceDown)/TerrainScale.Cell(map);
            if(sizeGesture)edit.scale=Mathf.Clamp(edit.scale*Mathf.Exp(delta.y*.35f),.5f,2f);
            else if(edit.Linear)edit.slide+=delta[edit.Axis];
            return edit;
        }

        private void CancelPieceGesture()
        {
            if(pieceControl!=0 && GUIUtility.hotControl==pieceControl)GUIUtility.hotControl=0;
            pieceControl=0;dragPiece=null;dragStamp=null;pieceDragged=false;
        }

        private void OutlinePiece(TerrainPart p,Color color)
        {
            Color fill=color;fill.a=.07f;
            var matrix = TerrainWorkshopBake.DisplayPlane(root.transform, map, p);
            Handles.DrawSolidRectangleWithOutline(new[]{ p.A,p.B,p.C,p.D }
                .Select(v=>matrix.MultiplyPoint3x4(v)).ToArray(),fill,color);
        }

        private void DrawPickedOutline()
        {
            if(result==null || !IsLayerShown(picked.Layer,picked.LayerId))return;
            foreach(var p in result.Parts.Where(p=>p.Key==picked.Key && p.Kit==picked.Kit && p.Layer==picked.Layer && p.LayerId==picked.LayerId))
                OutlinePiece(p,Color.yellow);
            if (dragStamp != null && pieceDragged)
                DrawBounds(new Rect(picked.Bounds.position+piecePointer-pieceDown,picked.Bounds.size), new Color(0,1,1,.06f), Color.cyan, gestureDisplay);
            if(!pieceDragged || dragPiece==null)return;
            var previewEdit=PiecePreview();
            foreach(var f in previewEdit.fragments)OutlinePiece(previewEdit.Render(f,TerrainScale.Cell(map)),Color.cyan);
        }

        private void DrawMissingPieceGuides()
        {
            if(result==null || map?.pieceEdits==null || !IsLayerShown(TerrainLayerKind.Border))return;
            foreach(var edit in map.pieceEdits.Where(e=>e!=null && result.Issues.Any(i=>i.Key==e.key && i.Kit==e.kit)))
                foreach(var f in edit.fragments)OutlinePiece(edit.Render(f,TerrainScale.Cell(map)),Color.red);
        }
    }
}

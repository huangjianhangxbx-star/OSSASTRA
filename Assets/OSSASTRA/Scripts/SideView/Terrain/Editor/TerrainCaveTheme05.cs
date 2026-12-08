using System;
using System.Collections.Generic;
using System.Linq;
using Ossastra.Characters;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainCaveTheme05
    {
        public const string Folder="Assets/OSSASTRA/SideView/PrivateValidation/OS-TERRAIN-03B";
        public const string SamplePath=Folder+"/岩洞尺度样板.asset";
        public const string LegacyPath=Folder+"/接墙样板.asset";
        private const string Config=Folder+"/岩洞尺度配置";
        private const string Media="Assets/OSSASTRA/SideView/LocalMedia/NG-TERRAIN-01/";
        private const string Shrub="MvSpr_Env_Ruin_bush_2", Shadow="MvSpr_Env_Ruin_bush_Shadow_2";

        public static TerrainMap EnsureSample()
        {
            var existing=AssetDatabase.LoadAssetAtPath<TerrainMap>(SamplePath);
            if(existing!=null)return existing;
            var legacy=AssetDatabase.LoadAssetAtPath<TerrainMap>(LegacyPath);
            if(legacy==null || legacy.kits.Length!=1 || legacy.library==null)
                throw new InvalidOperationException("缺少 03B 接墙样板或已标定的岩洞套件。");
            if(!AssetDatabase.IsValidFolder(Config))AssetDatabase.CreateFolder(Folder,"岩洞尺度配置");
            var kit=BuildTheme(legacy);
            var map=ScriptableObject.CreateInstance<TerrainMap>();
            try{
                TerrainScale.ApplyNewMap(map);
                ApplyTheme(map,kit);
                Shape(map,kit.Id);
                Compose(map);
                AssetDatabase.CreateAsset(map,SamplePath);
                AssetDatabase.SaveAssetIfDirty(map);
                return map;
            }catch{
                if(!EditorUtility.IsPersistent(map))UnityEngine.Object.DestroyImmediate(map);
                throw;
            }
        }

        // New maps share the rule assets, while candidate weights and area overrides live on the map.
        public static void ApplyTheme(TerrainMap map,TerrainKit kit)
        {
            if(map==null || kit==null || kit.themeLibrary==null)throw new ArgumentException("缺少主题标定");
            map.kits=new[]{kit};
            map.library=kit.themeLibrary;
            map.decorGroups=kit.defaultDecor.Select(g=>g.ForNewMap()).ToList();
        }

        private static TerrainKit BuildTheme(TerrainMap legacy)
        {
            string path=Config+"/遗迹岩洞.asset";
            var kit=AssetDatabase.LoadAssetAtPath<TerrainKit>(path);
            if(kit!=null && kit.themeLibrary!=null && kit.defaultDecor.Length>0)return kit;
            if(kit==null){
                kit=UnityEngine.Object.Instantiate(legacy.kits[0]);
                AssetDatabase.CreateAsset(kit,path);
            }
            kit.SetAuthoringId(AssetDatabase.AssetPathToGUID(path));
            kit.blockCells=new Vector2Int(3,4);
            // Derive from the source every time a partial first installation is resumed.
            for(int i=0;i<kit.rules.Length;i++){
                var dst=kit.rules[i];var src=legacy.kits[0].rules[i];
                dst.span=src.span*1.55f;dst.size=src.size*1.55f;
                if(dst.slot==TerrainSlot.Top)dst.placement=TerrainPlacement.Repeat;
            }
            kit.defaultDecor=legacy.decorGroups.Select(g=>g.ForNewMap()).ToArray();
            foreach(var g in kit.defaultDecor){
                g.kit=kit.Id;g.draftForeground=g.Foreground;
                foreach(var c in g.candidates){
                    c.size*=1.42f;c.support*=1.42f;
                }
                g.spacing*=1.55f;
                if(g.mode==TerrainDecorMode.Scatter)g.density=g.side==TerrainSlot.Ceiling?.25f:.36f;
            }
            var cover=kit.defaultDecor.Single(g=>g.mode==TerrainDecorMode.Cover);
            cover.label="苔叶覆盖 · 天然端头";cover.naturalCover=true;cover.requireCoverRegion=true;
            cover.cornerClearance=.12f;cover.offset=-.08f;cover.candidates.Clear();
            var additions=new List<TerrainArt>();
            void Piece(string label,string source,int x,int w,float ppc,TerrainCoverRole role){
                string asset=Config+"/"+label+".asset";
                var art=AssetDatabase.LoadAssetAtPath<TerrainArt>(asset);
                if(art==null){
                    var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Media+source+".png");
                    if(texture==null || x+w>texture.width || texture.height<84)throw new InvalidOperationException("缺少草带来源 "+source);
                    art=ScriptableObject.CreateInstance<TerrainArt>();art.texture=texture;art.origin=source;
                    art.theme="遗迹岩洞";art.purpose=label+" · 工坊接点标定";
                    art.crop=new Rect(x,texture.height-84,w,84);
                    AssetDatabase.CreateAsset(art,asset);
                }
                additions.Add(art);
                cover.candidates.Add(new TerrainDecorCandidate{art=art,status=TerrainDecorStatus.Ready,
                    size=new Vector2(w,84)/ppc,pivot=new Vector2(.5f,.12f),support=w/ppc*.75f,
                    span=new Vector2(0,1),coverSide=TerrainSlot.Top,coverRole=role,coverJoin="岩洞低叶 84",weight=1});
            }
            const float pixelsPerGrid=89f;
            Piece("苔叶左端",Shrub,0,100,pixelsPerGrid,TerrainCoverRole.LeftEnd);
            Piece("苔叶起伏中段",Shrub,100,80,pixelsPerGrid,TerrainCoverRole.Middle);
            Piece("苔叶疏密中段",Shadow,91,81,pixelsPerGrid,TerrainCoverRole.Middle);
            Piece("苔叶右端",Shrub,180,59,pixelsPerGrid,TerrainCoverRole.RightEnd);
            Piece("苔叶短整丛",Shrub,0,239,190f,TerrainCoverRole.ShortClump);
            string libraryPath=Config+"/岩洞原始素材.asset";
            var library=AssetDatabase.LoadAssetAtPath<TerrainLibrary>(libraryPath);
            if(library==null){
                library=ScriptableObject.CreateInstance<TerrainLibrary>();
                library.items=legacy.library.items.Where(a=>a!=null).Concat(additions).Distinct().ToArray();
                AssetDatabase.CreateAsset(library,libraryPath);
            }
            kit.themeLibrary=library;
            AddCoverVariation(cover,library);
            EditorUtility.SetDirty(kit);AssetDatabase.SaveAssetIfDirty(kit);
            return kit;
        }

        // Upgrade the first 05 sample in place until the artist has replaced its original cover rule.
        public static void CompleteCoverCalibration(TerrainMap map)
        {
            if(map==null || AssetDatabase.GetAssetPath(map)!=SamplePath)
                throw new ArgumentException("请只对早期 05 尺度样板运行校准。");
            var kit=map.kits.Single(k=>k!=null);
            foreach(var cover in kit.defaultDecor.Concat(map.decorGroups).Where(g=>g!=null && g.naturalCover))
                if(cover.candidates.Any(c=>c.art!=null && c.art.name=="苔叶起伏中段"))
                    AddCoverVariation(cover,kit.themeLibrary);
            EditorUtility.SetDirty(kit);AssetDatabase.SaveAssetIfDirty(kit);
            EditorUtility.SetDirty(map);AssetDatabase.SaveAssetIfDirty(map);
        }

        private static void AddCoverVariation(TerrainDecorGroup cover,TerrainLibrary library)
        {
            void Add(string label,string source,int x,int width,int height,float weight){
                var path=Config+"/"+label+".asset";
                var art=AssetDatabase.LoadAssetAtPath<TerrainArt>(path);
                if(art==null){
                    var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Media+source+".png");
                    if(texture==null)throw new InvalidOperationException("缺少灌丛原图 "+source);
                    art=ScriptableObject.CreateInstance<TerrainArt>();art.texture=texture;art.origin=source;
                    art.theme="遗迹岩洞";art.purpose=label+" · 工坊接点标定";
                    art.crop=new Rect(x,texture.height-height,width,height);AssetDatabase.CreateAsset(art,path);
                }
                if(!library.items.Contains(art)){
                    library.items=library.items.Concat(new[]{art}).ToArray();
                    EditorUtility.SetDirty(library);AssetDatabase.SaveAssetIfDirty(library);
                }
                if(cover.candidates.Any(c=>c.art==art))return;
                cover.candidates.Add(new TerrainDecorCandidate{art=art,status=TerrainDecorStatus.Ready,
                    size=new Vector2(width,height)/89f,pivot=new Vector2(.5f,.12f),support=width/89f*.75f,
                    span=new Vector2(0,1),coverSide=TerrainSlot.Top,coverRole=TerrainCoverRole.Middle,
                    coverJoin="岩洞低叶 84",weight=weight});
            }
            Add("苔叶双峰长段","MvSpr_Env_Ruin_bush_Shadow_1",39,155,84,2.5f);
            Add("苔叶低伏短段","MvSpr_Env_Ruin_bush_Shadow_0",254,36,79,1.7f);
        }

        private static void Shape(TerrainMap map,string id)
        {
            map.Edit(g=>{
                void Fill(int x0,int y0,int x1,int y1,string material){
                    g.Paint(TerrainGrid.Rectangle(new TerrainPoint(x0,y0),new TerrainPoint(x1,y1)),material);
                }
                Fill(-22,-8,137,-1,id);
                Fill(-17,0,-12,1,id);Fill(-11,0,-5,3,id);
                Fill(13,0,20,1,id);Fill(21,-3,26,-1,null);
                Fill(33,0,43,1,id);Fill(37,2,43,3,id);Fill(44,0,56,4,id);
                Fill(52,8,68,10,id);Fill(64,6,70,7,id);Fill(68,0,70,5,id);
                Fill(65,0,67,1,id);Fill(62,0,64,0,id);Fill(71,0,74,2,id);
                // An arch over an actual, traversable passage keeps ceiling and concave joins in the study.
                Fill(68,0,70,4,null);
                Fill(82,-4,90,-1,null);Fill(84,-2,86,-1,id);Fill(91,0,102,1,id);
                Fill(103,0,114,3,id);Fill(109,4,117,5,id);Fill(118,0,126,2,id);
                Fill(125,9,136,11,id);
                return true;
            });
        }

        private static void Compose(TerrainMap map)
        {
            void Zone(TerrainDecorGroup g,float x,float y,float w,float h,TerrainDecorRegionKind kind=TerrainDecorRegionKind.Allow){
                g.regions.Add(new TerrainDecorRegion{rect=new Rect(x,y,w,h),kind=kind});
            }
            var cover=map.decorGroups.Single(g=>g.mode==TerrainDecorMode.Cover);
            Zone(cover,-11,3.8f,5.2f,.9f);Zone(cover,-3.2f,-.2f,1.45f,.6f);Zone(cover,1.4f,-.2f,10.6f,.6f);
            Zone(cover,6.7f,-.3f,1.4f,2,TerrainDecorRegionKind.Exclude);
            Zone(cover,33,1.8f,4,.6f);Zone(cover,44,4.8f,12.8f,.6f);Zone(cover,74,-.2f,8,.6f);
            Zone(cover,91,1.8f,10.9f,.6f);Zone(cover,108,5.8f,10,.6f);Zone(cover,129,-.2f,5.7f,.6f);
            var dots=map.decorGroups.Single(g=>g.mode==TerrainDecorMode.Scatter && g.side==TerrainSlot.Top);
            Zone(dots,-1,-1,2.8f,2.5f,TerrainDecorRegionKind.Exclude);
            foreach(var g in map.decorGroups.Where(g=>g.Foreground)){
                if(g.side==TerrainSlot.Ceiling){ Zone(g,52,7.6f,15,1);Zone(g,125,8.5f,11,1.25f); }
                else if(g.attached){
                    Zone(g,-17,-.5f,12,5);Zone(g,14,-.5f,8,4);Zone(g,42,-.6f,15,6);Zone(g,92,-.5f,22,7);
                }else{
                    Zone(g,-19,-2.8f,14,2.8f);Zone(g,8,-2.8f,11,2.8f);
                    Zone(g,47,-3,19,3);Zone(g,97,-3,14,3);Zone(g,125,-3,10,3);
                }
                var initial=new TerrainForegroundDraft(map,g,new Rect(-22,-8,160,25));
                initial.Apply(g);
            }
            var near=map.decorGroups.Single(g=>g.Foreground && !g.attached);
            var pillar=near.candidates.Single(c=>c.art.name=="前景断石柱");
            var pos=new Vector2(-12.6f,-.8f);
            near.edits.Add(new TerrainDecorEdit{key="hand:岩洞入口断柱",art=pillar.art,position=pos,size=pillar.size,
                pivot=pillar.pivot,uv=pillar.art.UV,locked=true,footprint=new Rect(pos-Vector2.Scale(pillar.size,pillar.pivot),pillar.size)});
        }

        public static void FitSampleCamera(TerrainWorkshopRoot root)
        {
            var follow=root.gameObject.scene.GetRootGameObjects()
                .SelectMany(go=>go.GetComponentsInChildren<SideViewCameraFollow>(true)).FirstOrDefault();
            if(follow==null)throw new InvalidOperationException("样板缺少横版镜头");
            var component=new SerializedObject(follow);
            var profile=component.FindProperty("profile");
            if(profile?.objectReferenceValue==null)throw new InvalidOperationException("横版镜头缺少配置");
            string path=Config+"/岩洞活动范围.asset";
            var copy=AssetDatabase.LoadAssetAtPath<SideViewCameraProfile>(path);
            if(copy==null){
                copy=UnityEngine.Object.Instantiate((SideViewCameraProfile)profile.objectReferenceValue);
                var data=new SerializedObject(copy);
                data.FindProperty("worldBounds").rectValue=new Rect(-22*root.map.cellSize,-8,160*root.map.cellSize,26);
                data.FindProperty("roomFraming").arraySize=0;data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(copy,path);
            }
            profile.objectReferenceValue=copy;component.ApplyModifiedProperties();
        }
    }
}

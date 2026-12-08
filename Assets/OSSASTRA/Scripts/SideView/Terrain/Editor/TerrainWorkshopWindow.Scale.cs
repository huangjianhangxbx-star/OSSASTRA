using System.Linq;
using Ossastra.Characters;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private readonly TerrainScalePortrait[] scalePoses = new TerrainScalePortrait[2];
        private CharacterMovement[] scaleActors;
        private TerrainWorkshopRoot scaleRoot;
        private int scaleActor;
        private bool scaleScene=true, scaleCamera, scaleMeasured=true;
        private Vector3 scaleFeet;

        private void ClearScaleCache()
        {
            foreach(var pose in scalePoses) pose?.Release();
            scalePoses[0]=scalePoses[1]=null;
            scaleActors=null; scaleRoot=null;
        }
        private CharacterMovement ScaleActor()
        {
            if(root==null) return null;
            if(scaleRoot!=root || scaleActors==null || scaleActors.Any(a=>a==null))
            {
                ClearScaleCache();
                scaleRoot=root;
                scaleActors=root.gameObject.scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<CharacterMovement>(true))
                    .Where(m=>m.JumpProfile!=null && m.GetComponent<Ossastra.Characters.CharacterRoot>()!=null)
                    .OrderBy(m=>m.name.Contains("BlueFiveFace")?0:1).ThenBy(m=>m.name).Take(2).ToArray();
                if(scaleActors.Length>0) scaleFeet=TerrainScalePortrait.Feet(scaleActors[0].GetComponent<CharacterController>());
            }
            if(scaleActors.Length==0)return null;
            scaleActor=Mathf.Clamp(scaleActor,0,scaleActors.Length-1);
            return scaleActors[scaleActor];
        }
        private TerrainScalePortrait Pose(CharacterMovement actor)
        {
            if(scalePoses[scaleActor]==null && Event.current.type==EventType.Repaint)
                scalePoses[scaleActor]=TerrainScalePortrait.Build(actor);
            return scalePoses[scaleActor];
        }
        private Camera ScaleCamera()
        {
            var camera=Camera.main;
            if(camera!=null && camera.gameObject.scene==root.gameObject.scene)return camera;
            return root.gameObject.scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<Camera>(true))
                .FirstOrDefault(c=>c.enabled && c.cameraType==CameraType.Game && c.targetTexture==null);
        }

        private void DrawScalePanel()
        {
            if(map==null)return;
            float cell=TerrainScale.Cell(map);
            EditorGUILayout.LabelField("比例与参照",EditorStyles.boldLabel);
            string preset=map.scalePresetVersion==0?"地图保存的原有尺度":"丝之歌尺度参照 v"+map.scalePresetVersion;
            EditorGUILayout.LabelField(preset,$"1 格 = {cell:F4} 世界单位");
            EditorGUILayout.LabelField("制作标尺",$"{TerrainScale.PixelsPerCell(map)} 参考像素／格  ·  等效 {TerrainScale.PixelsPerCell(map)/cell:F2} px/u");
            EditorGUILayout.LabelField("固定标定角色 A",$"站立碰撞高 {TerrainScale.BaselineBodyHeight:F2}　每格 {cell/TerrainScale.BaselineBodyHeight:F2} 身高");
            var part=picked;
            var art=shelf?.Item;
            if(part!=null)
                EditorGUILayout.LabelField("选中单件外框",$"{part.Bounds.size/cell:F2} 格  ·  {part.Bounds.size:F2} 世界单位");
            if(art!=null && art.Image!=null)
                EditorGUILayout.LabelField("待用素材",$"{art.Image.width}×{art.Image.height} px　裁区 {art.PixelSize:F0} px　手摆 {TerrainScale.StampCells(art,map):F2} 格",EditorStyles.wordWrappedLabel);
            if(kit!=null)
            {
                var top=kit.Rule(TerrainSlot.Top);
                if(top!=null) EditorGUILayout.LabelField("主题顶面有效跨度",$"{top.span:F2} 格 / {cell*top.span:F2} 世界单位　接点 {top.start:F2}–{top.end:F2}　外扩 {kit.borderOutset:F2} 格");
            }
            var actor=ScaleActor();
            if(actor==null){EditorGUILayout.HelpBox("连接含正式横版角色的地图场景以查看站姿与运动参照。",MessageType.Info);return;}
            var next=GUILayout.Toolbar(scaleActor,scaleActors.Select((a,i)=>i==0?"角色 A":"角色 B").ToArray());
            if(next!=scaleActor){scaleActor=next;actor=ScaleActor();SceneView.RepaintAll();}
            var body=actor.GetComponent<CharacterController>();
            var pose=Pose(actor);
            EditorGUILayout.LabelField(actor.name,EditorStyles.boldLabel);
            EditorGUILayout.LabelField("实测碰撞",$"{TerrainScalePortrait.Height(body):F3} 世界单位　父级累计缩放 {body.transform.lossyScale:F2}");
            using(new EditorGUILayout.HorizontalScope())
            {
                var rect=GUILayoutUtility.GetRect(86,86,GUILayout.Width(86),GUILayout.Height(86));
                if(pose?.texture!=null) GUI.DrawTexture(rect,pose.texture,ScaleMode.ScaleToFit);
                string caption=pose?.texture==null ? pose?.reason??"等待站姿采样" :
                    $"待机 {pose.clip} · t=0\n可见高 {pose.relativeToFeet.height:F2} 世界单位\n1 格 ≈ {cell/pose.relativeToFeet.height:F2} 个可见身高";
                EditorGUILayout.LabelField(caption,EditorStyles.wordWrappedLabel);
            }
            EditorGUI.BeginChangeCheck();
            scaleScene=EditorGUILayout.ToggleLeft("在 Scene 拖动参照尺，比较同一处净空",scaleScene);
            scaleCamera=EditorGUILayout.ToggleLeft("叠加游戏机位在地形平面的范围",scaleCamera);
            var camera=ScaleCamera();
            if(camera!=null) EditorGUILayout.LabelField(camera.name,(camera.orthographic?$"正交 {camera.orthographicSize:F2}":$"透视 FOV {camera.fieldOfView:F1}°")+$"　位置 {camera.transform.position:F2}");
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button("参照尺回到角色脚下")) scaleFeet=TerrainScalePortrait.Feet(body);
                if(GUILayout.Button("查看游戏机位")) EditorApplication.ExecuteMenuItem("Window/General/Game");
            }
            var measured=TerrainScaleJump.Measured(actor,map);
            if(measured!=null)scaleMeasured=EditorGUILayout.ToggleLeft("显示最近一次实际落地的轨迹",scaleMeasured);
            var trace=scaleMeasured && measured!=null?measured:TerrainScaleJump.Estimate(actor.JumpProfile);
            if(trace!=null)
            {
                bool real=trace==measured;
                var land=trace.points[trace.points.Length-1];
                EditorGUILayout.LabelField(real?"实测 · 角色控制器步后位置":"估计 · 平地全速向右持续按跳",
                    $"最高 {trace.Apex.y:F2}　落点横移 {land.x:F2}　用时 {trace.seconds:F2}s",EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("最高处所需净空",$"{trace.Apex.y+TerrainScalePortrait.Height(body):F2} 世界单位（自起跳面起）");
                if(!real)EditorGUILayout.HelpBox("在该图试玩时从地面普通起跳并落地，会记录该角色的实走路径。估计曲线仅供空场比较。",MessageType.None);
            }
            if(EditorGUI.EndChangeCheck())SceneView.RepaintAll();
        }

        private void DrawScaleScene(SceneView scene)
        {
            if(tab!=5 || map==null || root==null || !scaleScene)return;
            var actor=ScaleActor();
            if(actor==null)return;
            scaleFeet=Handles.PositionHandle(scaleFeet,Quaternion.identity);
            if(Event.current.type!=EventType.Repaint)return;
            float c=TerrainScale.Cell(map);
            var origin=scaleFeet;
            using(new Handles.DrawingScope(new Color(.43f,.78f,.86f,.64f)))
                for(int i=0;i<=5;i++)
                {
                    Handles.DrawLine(origin+new Vector3(i*c,0),origin+new Vector3(i*c,5*c));
                    Handles.DrawLine(origin+new Vector3(0,i*c),origin+new Vector3(5*c,i*c));
                }
            var pose=Pose(actor);
            if(pose?.texture!=null)
            {
                var bounds=pose.relativeToFeet;
                var a=HandleUtility.WorldToGUIPoint(origin+new Vector3(bounds.xMin,bounds.yMax));
                var b=HandleUtility.WorldToGUIPoint(origin+new Vector3(bounds.xMax,bounds.yMin));
                Handles.BeginGUI();
                var tint=GUI.color;
                GUI.color=new Color(.68f,.94f,1,.75f);
                GUI.DrawTexture(Rect.MinMaxRect(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Max(a.x,b.x),Mathf.Max(a.y,b.y)),pose.texture);
                GUI.color=tint;
                Handles.EndGUI();
            }
            var body=actor.GetComponent<CharacterController>();
            float height=TerrainScalePortrait.Height(body);
            float radius=body.radius*Mathf.Max(Mathf.Abs(body.transform.lossyScale.x),Mathf.Abs(body.transform.lossyScale.z));
            using(new Handles.DrawingScope(new Color(1,.81f,.33f)))
            {
                var lower=origin+Vector3.up*radius;
                var upper=origin+Vector3.up*(height-radius);
                Handles.DrawWireArc(lower,Vector3.forward,Vector3.left,180,radius);
                Handles.DrawWireArc(upper,Vector3.forward,Vector3.right,180,radius);
                Handles.DrawLine(lower+Vector3.left*radius,upper+Vector3.left*radius);
                Handles.DrawLine(lower+Vector3.right*radius,upper+Vector3.right*radius);
            }
            var measured=scaleMeasured?TerrainScaleJump.Measured(actor,map):null;
            var trace=measured??TerrainScaleJump.Estimate(actor.JumpProfile);
            if(trace!=null)
            {
                var points=trace.points.Select(p=>origin+(Vector3)p).ToArray();
                using(new Handles.DrawingScope(new Color(.64f,1,.68f)))
                {
                    Handles.DrawAAPolyLine(2,points);
                    Handles.Label(origin,"起跳");
                    Handles.Label(origin+(Vector3)trace.Apex,measured!=null?"最高点 · 实测":"最高点 · 估计");
                    Handles.Label(points[points.Length-1],"落点");
                }
            }
            if(scaleCamera && ScaleCamera() is Camera camera)
            {
                var plane=new Plane(root.transform.forward,root.transform.position);
                Vector3[] corners={Vector3.zero,Vector3.up,new Vector3(1,1),Vector3.right,Vector3.zero};
                for(int i=0;i<corners.Length;i++)
                {
                    var ray=camera.ViewportPointToRay(corners[i]);
                    if(!plane.Raycast(ray,out float distance))return;
                    corners[i]=ray.GetPoint(distance);
                }
                using(new Handles.DrawingScope(new Color(.95f,.74f,.63f)))Handles.DrawAAPolyLine(2,corners);
            }
        }
    }
}

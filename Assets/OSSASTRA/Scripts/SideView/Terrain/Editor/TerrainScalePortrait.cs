using System;
using System.Linq;
using Ossastra.AnimationCore;
using ActorAnimation = Ossastra.CharacterAnimation;
using Ossastra.Characters;
using Spine.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    /// <summary>Rasterize the actor's real idle body at t=0 in a preview scene; retain only covered pixels.</summary>
    internal sealed class TerrainScalePortrait
    {
        public Texture2D texture;
        public Rect relativeToFeet;
        public string clip, reason;

        internal static Vector3 Feet(CharacterController body)
        {
            return body.transform.TransformPoint(body.center) - Vector3.up * Height(body) * .5f;
        }
        internal static float Height(CharacterController body)
        {
            var scale=body.transform.lossyScale;
            return Mathf.Max(Mathf.Abs(scale.y)*body.height,2*body.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.z)));
        }
        internal void Release() { if (texture != null) Object.DestroyImmediate(texture); }

        public static TerrainScalePortrait Build(CharacterMovement motor)
        {
            var pose = new TerrainScalePortrait();
            var role = motor.GetComponent<Ossastra.Characters.CharacterRoot>();
            var view = role == null ? null : new SerializedObject(role).FindProperty("view").objectReferenceValue as MonoBehaviour;
            SkeletonAnimation skeleton;
            if (view is ActorAnimation.CharacterAnimationController controller)
            {
                skeleton = controller.Skeleton;
                var config = controller.GetComponent<ActorAnimation.CharacterAnimationConfigManager>();
                var idle = config?.baseMap?.GetDefault(ActorAnimation.EAnimationLogicState.Idle);
                pose.clip = idle?.clips?.FirstOrDefault(c => c != null && c.track == 0)?.animaName;
            }
            else if (view is CharacterSpineView legacy)
            {
                skeleton = legacy.Skeleton;
                var props = new SerializedObject(legacy);
                var profile = props.FindProperty("profile").objectReferenceValue as CharacterAnimationProfileSO;
                if (profile == null) profile = role.Definition?.animationProfile;
                pose.clip = profile?.FindSemantic(AnimationSemantic.Idle)?.clip ?? props.FindProperty("idle").stringValue;
            }
            else { pose.reason = "角色未连接已知身体表现"; return pose; }
            if(skeleton == null || string.IsNullOrEmpty(pose.clip)){pose.reason="身体表现缺少骨架或待机主轨";return pose;}
            var source = skeleton.GetComponent<SkeletonRenderer>();
            var data = source.SkeletonDataAsset;
            if (data == null) { pose.reason = "未找到角色骨架资产"; return pose; }
            if (data.GetSkeletonData(false)?.FindAnimation(pose.clip) == null)
            { pose.reason = "未找到待机动作 " + pose.clip; return pose; }

            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var go=EditorUtility.CreateGameObjectWithHideFlags("地形标尺待机预览", HideFlags.HideAndDontSave);
                SceneManager.MoveGameObjectToScene(go,scene);
                go.SetActive(false);
                var renderer=go.AddComponent<SkeletonRenderer>();
                var actor=go.AddComponent<SkeletonAnimation>();
                var settings=new SerializedObject(actor);
                var migrated=settings.FindProperty("wasDeprecatedTransferred");
                if(migrated!=null){migrated.boolValue=true;settings.ApplyModifiedPropertiesWithoutUndo();}
                renderer.SkeletonDataAsset=data;
                renderer.Animation=actor;
                go.SetActive(true);
                actor.Initialize(true,true);
                if (!string.IsNullOrEmpty(source.InitialSkinName))
                {
                    renderer.Skeleton.SetSkin(source.InitialSkinName);
                    renderer.Skeleton.SetupPoseSlots();
                }
                actor.AnimationState.SetAnimation(0,pose.clip,false);
                var directions=role.Definition?.directionProfile;
                if(directions != null && directions.Enabled && view is ActorAnimation.CharacterAnimationController formal)
                {
                    var selected=directions.Select(Vector3.right,default);
                    var mapping=formal.GetComponent<ActorAnimation.CharacterAnimationConfigManager>().baseMap;
                    var structure=mapping.GetDefault(selected.LogicId).clips.Single();
                    actor.AnimationState.SetAnimation(structure.track,structure.animaName,false);
                    actor.Skeleton.ScaleX=Mathf.Abs(actor.Skeleton.ScaleX)*(selected.Mirrored?-1:1);
                    bool branches=directions.visibilityMode==CharacterDirectionVisibilityMode.FaceBranches;
                    var visible=branches
                        ?new CharacterSlotVisibility(actor.Skeleton,directions.faces.Select(item=>item.rootBone).ToArray(),directions.builtInWeaponSlots)
                        :new CharacterSlotVisibility(actor.Skeleton,directions.boundarySlot,directions.builtInWeaponSlots);
                    if(branches)visible.SelectFace(directions.faces.Single(item=>item.faceId==selected.FaceId).rootBone);
                    actor.UpdateLocal+=_=>{
                        foreach(var item in directions.faces)
                        {
                            var bone=actor.Skeleton.FindBone(item.rootBone);
                            bone.Pose.X+=item.alignmentOffset.x;
                            bone.Pose.Y+=item.alignmentOffset.y;
                        }
                    };
                    var display=formal.GetComponent<CharacterDirectionPresentation>();
                    bool independent=display!=null && new SerializedObject(display).FindProperty("weaponDisplayMode").enumValueIndex==(int)CharacterWeaponDisplayMode.IndependentEquipment;
                    actor.UpdateComplete+=_=>visible.Apply(independent,false);
                }
                actor.Update(0f);
                renderer.LateUpdate();
                var mesh=go.GetComponent<MeshFilter>().sharedMesh;
                if (mesh==null || mesh.vertexCount==0) { pose.reason="待机网格为空"; return pose; }
                var localToFeet=Matrix4x4.Translate(-Feet(motor.GetComponent<CharacterController>()))*source.transform.localToWorldMatrix;
                pose.Rasterize(mesh,go.GetComponent<MeshRenderer>().sharedMaterials,localToFeet);
            }
            catch (Exception ex) { pose.reason=ex.Message; }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            return pose;
        }

        private void Rasterize(Mesh mesh, Material[] materials, Matrix4x4 matrix)
        {
            var colors=mesh.colors32;
            var positions=mesh.vertices.Where((p,i)=>colors.Length==0 || colors[i].a>0).Select(matrix.MultiplyPoint3x4).ToArray();
            if(positions.Length==0){reason="所选方向没有可见网格";return;}
            float minX=positions.Min(p=>p.x), maxX=positions.Max(p=>p.x);
            float minY=positions.Min(p=>p.y), maxY=positions.Max(p=>p.y);
            if(maxX<=minX || maxY<=minY) { reason="待机网格无范围"; return; }
            float density=240f/Mathf.Max(maxX-minX,maxY-minY);
            int w=Mathf.CeilToInt((maxX-minX)*density)+2, h=Mathf.CeilToInt((maxY-minY)*density)+2;
            var target=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32);
            var old=RenderTexture.active;
            var shader=Shader.Find("Sprites/Default");
            if(shader==null){RenderTexture.ReleaseTemporary(target);reason="缺少剪影采样材质";return;}
            var mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Texture2D(w,h,TextureFormat.RGBA32,false);
            GL.PushMatrix();
            try
            {
                RenderTexture.active=target;
                GL.Clear(true,true,Color.clear);
                GL.LoadPixelMatrix(0,w,0,h);
                GL.modelview=Matrix4x4.identity;
                var scale=Matrix4x4.Scale(new Vector3(density,density,0));
                var origin=Matrix4x4.Translate(new Vector3(1-minX*density,1-minY*density,0));
                for(int i=0;i<mesh.subMeshCount && i<materials.Length;i++)
                {
                    if(materials[i]==null || materials[i].mainTexture==null)continue;
                    mat.mainTexture=materials[i].mainTexture;
                    if(mat.SetPass(0)) Graphics.DrawMeshNow(mesh,origin*scale*matrix,i);
                }
                pixels.ReadPixels(new Rect(0,0,w,h),0,0);
                pixels.Apply();
                var color=pixels.GetPixels32();
                int left=w, right=-1, bottom=h, top=-1;
                for(int y=0;y<h;y++)
                    for(int x=0;x<w;x++) if(color[x+y*w].a>=32)
                    {left=Math.Min(left,x);right=Math.Max(right,x);bottom=Math.Min(bottom,y);top=Math.Max(top,y);}
                if(right<left){reason="未采样到可见待机像素";return;}
                int width=right-left+1,height=top-bottom+1;
                var mask=new Color32[width*height];
                for(int y=0;y<height;y++)
                    for(int x=0;x<width;x++) mask[x+y*width]=new Color32(255,255,255,color[(y+bottom)*w+x+left].a);
                texture=new Texture2D(width,height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
                texture.SetPixels32(mask);texture.Apply(false);
                relativeToFeet=new Rect(minX+(left-1)/density,minY+(bottom-1)/density,width/density,height/density);
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active=old;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);Object.DestroyImmediate(mat);
            }
        }
    }
}

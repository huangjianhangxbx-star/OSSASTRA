using System;
using System.Collections.Generic;
using System.Linq;
using Ossastra.CharacterCore;
using Ossastra.Characters;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    // Motion events arrive after the actual controller sweep. Sampling never takes over the controls.
    [InitializeOnLoad]
    internal static class TerrainScaleJump
    {
        [Serializable] internal sealed class Trace
        {
            public Vector2[] points;
            public float seconds;
            public Vector2 Apex => points.Aggregate((a,b) => a.y >= b.y ? a : b);
        }
        private const string Prefix = "TerrainWorkshop.Scale.Jump.1.";
        private static readonly List<Recorder> listeners = new List<Recorder>();

        static TerrainScaleJump()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode) Attach();
                if (state == PlayModeStateChange.ExitingPlayMode) Detach();
            };
            SceneManager.sceneLoaded += (_,__) => { if (Application.isPlaying) Attach(); };
            AssemblyReloadEvents.beforeAssemblyReload += Detach;
            if (EditorApplication.isPlaying) EditorApplication.delayCall += Attach;
        }

        private static void Attach()
        {
            Detach();
            var scene = SceneManager.GetActiveScene();
            var workshop = TerrainWorkshopScenes.Find(scene);
            if (workshop == null) return;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var motor in root.GetComponentsInChildren<CharacterMovement>(true))
                    if (motor.GetComponent<Ossastra.Characters.CharacterRoot>() != null && motor.JumpProfile != null)
                        listeners.Add(new Recorder(motor,workshop.map));
        }

        private static void Detach() { foreach (var item in listeners) item.Dispose(); listeners.Clear(); }
        private static string Key(CharacterMovement motor, TerrainMap map)
        {
            var identity = Application.dataPath + "|" + motor.gameObject.scene.path + "|" +
                AssetDatabase.GetAssetPath(map) + "|" +
                motor.name + "|" + JsonUtility.ToJson(motor.JumpProfile);
            return Prefix + Hash128.Compute(identity);
        }

        public static Trace Measured(CharacterMovement motor, TerrainMap map)
        {
            var json = EditorPrefs.GetString(Key(motor,map), "");
            return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<Trace>(json);
        }

        private sealed class Recorder
        {
            private readonly CharacterMovement motor;
            private readonly string key;
            private readonly List<Vector2> samples = new List<Vector2>();
            private Vector2 previous, start;
            private float elapsed;
            public Recorder(CharacterMovement motor,TerrainMap map)
            {
                this.motor = motor;
                key = Key(motor,map);
                previous = motor.transform.position;
                motor.SideStepCompleted += Step;
            }
            public void Dispose() { if (motor != null) motor.SideStepCompleted -= Step; }
            private void Step(SideMovementStep s)
            {
                Vector2 pos = s.WorldPosition;
                if (s.Launched && s.GroundedBefore)
                {
                    start = previous;
                    samples.Clear();
                    samples.Add(Vector2.zero);
                    elapsed = 0f;
                }
                previous = pos;
                if (samples.Count == 0) return;
                if (elapsed > 6) { samples.Clear(); return; }
                samples.Add(pos-start);
                elapsed += s.SimulatedSeconds;
                if (!s.GroundedAfter) return;
                EditorPrefs.SetString(key, JsonUtility.ToJson(new Trace { points = samples.ToArray(), seconds = elapsed }));
                samples.Clear();
            }
        }

        // An explicit empty-room estimate. Geometry, abilities, and collision responses require a Play trace.
        internal static Trace Estimate(CharacterJumpProfile profile)
        {
            var cycle = new OrdinaryJumpCycle();
            cycle.Launch();
            float velocity=0, dt=Mathf.Max(.001f,profile.stepSeconds);
            var points=new List<Vector2>{Vector2.zero};
            for (int i=1;i<=Mathf.CeilToInt(10f/dt);i++)
            {
                if (cycle.Step(profile.sustainSteps,profile.minimumSustainSteps)==JumpVerticalCommand.Sustain)
                    velocity=profile.jumpSpeed;
                float gravity=cycle.GravityScale(dt,true,profile.hangInitialGravity,profile.hangGravityRamp);
                velocity=Mathf.Max(-profile.fallSpeed,velocity-profile.gravity*gravity*dt);
                var pos=points[points.Count-1]+new Vector2(profile.runSpeed,velocity)*dt;
                cycle.Observe(velocity>0,false,false,velocity>0,profile.headLockSteps);
                if (pos.y<=0 && i>1)
                {
                    var prev=points[points.Count-1];
                    var fraction=prev.y/Mathf.Max(.000001f,prev.y-pos.y);
                    points.Add(Vector2.Lerp(prev,pos,fraction));
                    return new Trace{points=points.ToArray(),seconds=(i-1+fraction)*dt};
                }
                points.Add(pos);
            }
            return null;
        }
    }
}

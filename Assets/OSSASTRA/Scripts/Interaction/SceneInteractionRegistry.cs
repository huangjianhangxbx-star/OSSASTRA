using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.Interaction
{
    // 登记限于组件所属场景。对象与根可按任意顺序启用，无需扫描场景。
    public static class SceneInteractionRegistry
    {
        private sealed class Entries
        {
            internal readonly HashSet<ISceneInteractionProvider> Providers = new HashSet<ISceneInteractionProvider>();
            internal readonly HashSet<InteractionRoot> Roots = new HashSet<InteractionRoot>();
        }

        private static readonly Dictionary<int, Entries> scenes = new Dictionary<int, Entries>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            scenes.Clear();
            SceneManager.sceneUnloaded -= Forget;
            SceneManager.sceneUnloaded += Forget;
        }

        private static void Forget(Scene scene) => scenes.Remove(scene.handle);

        private static Entries For(Scene scene)
        {
            if (!scenes.TryGetValue(scene.handle, out var entries))
                scenes.Add(scene.handle, entries = new Entries());
            return entries;
        }

        public static void Register(ISceneInteractionProvider provider)
        {
            if (provider is MonoBehaviour host && host != null && host.isActiveAndEnabled)
                For(host.gameObject.scene).Providers.Add(provider);
        }

        public static void Unregister(ISceneInteractionProvider provider)
        {
            if (provider is MonoBehaviour host && host != null && scenes.TryGetValue(host.gameObject.scene.handle, out var entries))
                entries.Providers.Remove(provider);
        }

        public static int RegisteredCount(Scene scene) => scenes.TryGetValue(scene.handle, out var entries) ? entries.Providers.Count : 0;

        internal static void Attach(InteractionRoot root) => For(root.gameObject.scene).Roots.Add(root);
        internal static void Detach(InteractionRoot root)
        {
            if (scenes.TryGetValue(root.gameObject.scene.handle, out var entries)) entries.Roots.Remove(root);
        }

        internal static InteractionRoot Owner(Scene scene)
        {
            if (scenes.TryGetValue(scene.handle, out var entries) && entries.Roots.Count == 1)
                foreach (var root in entries.Roots) return root;
            return null;
        }

        internal static void Collect(InteractionContext context, InteractionCandidates candidates)
        {
            if (!scenes.TryGetValue(context.Scene.handle, out var entries)) return;
            foreach (var provider in entries.Providers)
                if (provider is MonoBehaviour component && component != null && component.isActiveAndEnabled &&
                    component.gameObject.scene == context.Scene) provider.Collect(context, candidates);
        }
    }
}

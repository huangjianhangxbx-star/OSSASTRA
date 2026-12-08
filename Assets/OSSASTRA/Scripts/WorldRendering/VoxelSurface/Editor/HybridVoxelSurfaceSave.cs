/* 给既有候选保存器增加混合场景的独立所有权和目标验证。 */
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ossastra.WorldRendering.VoxelSurface
{
    internal static class HybridVoxelSurfaceSave
    {
        internal static bool TryScope(VoxelSurfaceComparison comparison, HybridVoxelSurfaceSession session, out string identity)
        {
            identity = "";
            if (comparison == null || session == null || !session.OwnsActiveScene || comparison != session.comparison) return false;
            var scene = comparison.gameObject.scene;
            string sceneGuid = session.managedSceneGuid;
            if (scene.isDirty || string.IsNullOrEmpty(sceneGuid) || AssetDatabase.GUIDToAssetPath(sceneGuid) != scene.path ||
                !scene.path.EndsWith("/SC_SideViewHybridValidation.unity", StringComparison.Ordinal)) return false;

            string folder = Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/";
            var looks = new[] { session.referenceLook, comparison.saveLookTarget, session.defaultTarget };
            var uniqueGuids = new HashSet<string>(StringComparer.Ordinal);
            var ids = new List<string> { sceneGuid, GlobalObjectId.GetGlobalObjectIdSlow(comparison).ToString() };
            foreach (var look in looks)
            {
                if (look == null || look.responseProfile == null) return false;
                foreach (var asset in new Object[] { look, look.responseProfile })
                {
                    string path = AssetDatabase.GetAssetPath(asset);
                    string guid = AssetDatabase.AssetPathToGUID(path);
                    if (string.IsNullOrEmpty(guid) || !uniqueGuids.Add(guid) || !path.StartsWith(folder, StringComparison.Ordinal) ||
                        !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || AssetDatabase.LoadMainAssetAtPath(path) != asset)
                        return false;
                    ids.Add(guid);
                }
            }
            foreach (var profile in new[] { comparison.originalCLiveProfile, comparison.shapedBaselineProfile, comparison.calibratedProfile, comparison.shapedProfile })
                if (profile != null && (profile == comparison.saveLookTarget.responseProfile || profile == session.defaultTarget.responseProfile))
                    return false;
            identity = string.Join("|", ids);
            return true;
        }

        internal static bool StoreDefault(VoxelSurfaceComparison comparison, HybridVoxelSurfaceSession session, VoxelSurfaceLookSO candidate)
        {
            if (!TryScope(comparison, session, out _) || candidate != comparison.saveLookTarget ||
                candidate.hybridLighting?.dayCycle == null ||
                !VoxelSurfaceLookSave.TryFingerprint(VoxelSurfaceLookSave.Snapshot(candidate), out _, out _)) return false;
            var target = session.defaultTarget;
            var profile = target.responseProfile;
            if (EditorUtility.IsDirty(target) || EditorUtility.IsDirty(profile)) return false;

            Undo.RecordObjects(new Object[] { target, profile }, "保存混合岩洞三维受光默认");
            target.label = "混合岩洞三维受光默认";
            target.developmentOnly = false;
            target.materials = VoxelSurfaceLookSave.CopyMappings(candidate.materials);
            target.hybridLighting = candidate.hybridLighting.Clone();
            profile.settings = candidate.responseProfile.settings.Clone();
            target.hybridIsDefault = true;
            EditorUtility.SetDirty(target);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssetIfDirty(profile);
            AssetDatabase.SaveAssetIfDirty(target);
            string path = AssetDatabase.GetAssetPath(target);
            comparison.ReportLookSaveResult("已设本场三维受光默认 · " + path, path, target, true);
            return true;
        }
    }
}
#endif

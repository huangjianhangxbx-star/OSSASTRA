/*
 * 脚本：GameMenuPresentationAuthoring
 * 功能：用独立原画创建舞台配置，接入成套的分层详情并核对素材。
 * 边界：只保存菜单舞台配置和对应贴图导入设置。
 */
using System;
using Ossastra.UI.GameMenu;
using UnityEditor;
using UnityEngine;

namespace Ossastra.Development.Editor
{
    public static class GameMenuPresentationAuthoring
    {
        public const string AssetRoot = "Assets/OSSASTRA/SideView/GameMenu/CharacterPresentation";
        public const string ProfilePath = AssetRoot + "/Resources/GameMenu/CharacterPresentation.asset";
        private const string Art = AssetRoot + "/Art/";
        private const string MotionArt = Art + "MotionLight/";

        [MenuItem("OSSASTRA/横版/打开菜单角色舞台配置")]
        public static void OpenProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<MenuCharacterPresentationProfile>(ProfilePath);
            if (profile == null)
            {
                Debug.LogWarning("找不到菜单舞台配置 " + ProfilePath);
                return;
            }
            Selection.activeObject = profile;
            EditorGUIUtility.PingObject(profile);
        }

        public static void ImportProfileForBatch()
        {
            var profile = EnsureProfile();
            Debug.Log("菜单角色舞台配置已导入 " + AssetDatabase.GetAssetPath(profile));
        }

        [MenuItem("OSSASTRA/横版/核对并接入菜单分层详情")]
        public static void ImportMotionLightForBatch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var profile = AssetDatabase.LoadAssetAtPath<MenuCharacterPresentationProfile>(ProfilePath);
            if (profile == null) return;
            if (EditorUtility.IsDirty(profile))
            {
                Debug.LogWarning("菜单舞台配置有未保存的编辑，保存后可重新核对分层详情。", profile);
                return;
            }
            bool changed = BindMotionLook(profile.hero, "hero");
            changed |= BindMotionLook(profile.partner, "freycia");
            if (changed)
            {
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
            }
            Debug.Log("菜单分层详情：主角「" + DescribeLook(profile.hero) + "」，芙蕾「" +
                DescribeLook(profile.partner) + "」。", profile);
        }

        private static bool BindMotionLook(MenuCharacterPresentationProfile.CharacterLook look, string name)
        {
            if (look.layeredBackdrop != null) return false;
            string[] parts =
            {
                "_detail_rear", "_middle_wall", "_foreground_wall", "_detail_portrait",
                "_rear_seam_mask", "_rim_mask"
            };
            var paths = Array.ConvertAll(parts, part => MotionArt + name + part + ".png");
            if (!Array.TrueForAll(paths, path => AssetImporter.GetAtPath(path) is TextureImporter))
                return false;
            look.layeredBackdrop = LoadMotionArt(paths[0], alpha: false);
            look.middleWall = LoadMotionArt(paths[1], alpha: true);
            look.foregroundWall = LoadMotionArt(paths[2], alpha: true);
            look.detailPortrait = LoadMotionArt(paths[3], alpha: true);
            look.seamMask = LoadMotionArt(paths[4], alpha: true);
            look.rimMask = LoadMotionArt(paths[5], alpha: true);
            look.detailPortraitUsesCanvas = true;
            look.detailMode = MenuCharacterPresentationProfile.DetailMode.Layered;
            return true;
        }

        private static string DescribeLook(MenuCharacterPresentationProfile.CharacterLook look)
        {
            string mode = look.detailMode == MenuCharacterPresentationProfile.DetailMode.Layered ? "分层" : "整图";
            string missing = (look.layeredBackdrop == null ? " 远景" : "") +
                (look.middleWall == null ? " 中景石壁" : "") +
                (look.foregroundWall == null ? " 近景石壁" : "") +
                (!look.detailPortraitUsesCanvas || look.detailPortrait == null ? " 对齐肖像" : "") +
                (look.seamMask == null ? " 缝隙光罩" : "") +
                (look.rimMask == null ? " 边光罩" : "");
            return missing.Length == 0 ? mode + "，素材齐全" : mode + "，分层缺少" + missing;
        }

        public static MenuCharacterPresentationProfile EnsureProfile()
        {
            var wall = Load("OverviewWall");
            var protagonist = Load("Protagonist");
            var partner = Load("Freycia");
            var exactProtagonistDetail = LoadPreferredDetail("ProtagonistDetail");
            var exactPartnerDetail = LoadPreferredDetail("FreyciaDetail");
            var far = Load("WallFar");
            var midFar = Load("WallMidFar");
            var midNear = Load("WallMidNear");
            var near = Load("WallNear");
            var flowersFar = Load("FlowersFar");
            var flowersMid = Load("FlowersMid");

            EnsureFolder(AssetRoot, "Resources");
            EnsureFolder(AssetRoot + "/Resources", "GameMenu");
            var profile = AssetDatabase.LoadAssetAtPath<MenuCharacterPresentationProfile>(ProfilePath);
            bool created = profile == null;
            if (created) profile = ScriptableObject.CreateInstance<MenuCharacterPresentationProfile>();
            bool changed = Fill(ref profile.overviewWall, wall);
            changed |= Fill(ref profile.hero.overviewPortrait, protagonist);
            changed |= Fill(ref profile.hero.detailPortrait, protagonist);
            changed |= Fill(ref profile.hero.preferredDetail, exactProtagonistDetail);
            changed |= Fill(ref profile.partner.overviewPortrait, partner);
            changed |= Fill(ref profile.partner.detailPortrait, partner);
            bool addedPreferredDetail = Fill(ref profile.partner.preferredDetail, exactPartnerDetail);
            changed |= addedPreferredDetail;
            if (addedPreferredDetail && !created && profile.hero.preferredDetail == null &&
                profile.hero.detailPortrait == protagonist)
                changed |= MigrateProtagonistFraming(profile.hero);
            changed |= Fill(ref profile.wallFar, far);
            changed |= Fill(ref profile.wallMidFar, midFar);
            changed |= Fill(ref profile.wallMidNear, midNear);
            changed |= Fill(ref profile.wallNear, near);
            changed |= Fill(ref profile.flowersFar, flowersFar);
            changed |= Fill(ref profile.flowersMid, flowersMid);
            if (created) AssetDatabase.CreateAsset(profile, ProfilePath);
            if (changed)
            {
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssetIfDirty(profile);
            }
            return profile;
        }

        private static bool MigrateProtagonistFraming(MenuCharacterPresentationProfile.CharacterLook look)
        {
            // 仅迁移首版默认及正式样板的旧右侧取景，保留其他已保存的构图。
            if (!Mathf.Approximately(look.detailAnchor.y, .005f)) return false;
            bool formerDefault = Mathf.Approximately(look.detailAnchor.x, .715f) && Mathf.Approximately(look.detailHeight, .92f);
            bool formerAdventure = Mathf.Approximately(look.detailAnchor.x, .6f) && Mathf.Approximately(look.detailHeight, .8f);
            if (!formerDefault && !formerAdventure) return false;
            look.detailAnchor = MenuCharacterPresentationProfile.ProtagonistDetailAnchor;
            look.detailHeight = MenuCharacterPresentationProfile.ProtagonistDetailHeight;
            return true;
        }

        private static Texture2D LoadPreferredDetail(string name)
        {
            string path = Art + name + ".png";
            return LoadMotionArt(path, alpha: false);
        }

        private static Texture2D LoadMotionArt(string path, bool alpha)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return null;
            if (importer.maxTextureSize < 2048 || importer.npotScale != TextureImporterNPOTScale.None ||
                importer.textureCompression != TextureImporterCompression.Uncompressed || !importer.sRGBTexture ||
                importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Clamp || importer.alphaIsTransparency != alpha ||
                importer.textureType != TextureImporterType.Default)
            {
                importer.maxTextureSize = Mathf.Max(importer.maxTextureSize, 2048);
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.sRGBTexture = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.alphaIsTransparency = alpha;
                importer.textureType = TextureImporterType.Default;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D Load(string name)
        {
            string path = Art + name + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("缺少菜单舞台素材 " + path);
            if (importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Clamp || !importer.alphaIsTransparency)
            {
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.alphaIsTransparency = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
        }

        private static bool Fill(ref Texture2D slot, Texture2D texture)
        {
            if (slot != null || texture == null) return false;
            slot = texture;
            return true;
        }
    }
}

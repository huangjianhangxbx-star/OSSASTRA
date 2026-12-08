using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainFamilyRole { Straight, LowEnd, HighEnd, Short, Convex, Concave }

    [Serializable]
    public sealed class TerrainFamilyMember : TerrainDecorCandidate
    {
        public TerrainFamilyRole role;
        // Fixed image orientation in this slot. Pivot, span and corner lengths use the placed orientation.
        public bool flipX, flipY;
        public TerrainSlot otherSide = TerrainSlot.Right;
        public string otherJoin;
        public Vector2 cornerLengths = new Vector2(.4f, .4f);

        public TerrainFamilyMember CopyMember() => (TerrainFamilyMember)MemberwiseClone();

        public bool Matches(TerrainFamilyRole position, TerrainSlot side, TerrainSlot other)
        {
            if (role != position) return false;
            if (role != TerrainFamilyRole.Convex && role != TerrainFamilyRole.Concave) return coverSide == side;
            return coverSide == side && otherSide == other || coverSide == other && otherSide == side;
        }
    }

    [CreateAssetMenu(menuName = "星骸/地形/轮廓素材族")]
    public sealed class TerrainFamily : ScriptableObject
    {
        public string label;
        public bool sparse;
        public List<TerrainFamilyMember> members = new List<TerrainFamilyMember>();

        // Each side has one seam profile per family. It is taken from its first enabled straight
        // variant; explicitly different seam profiles belong in a separate family.
        public bool Compatible(TerrainFamilyMember member) => Compatible(member,members);

        public static bool Compatible(TerrainFamilyMember member, List<TerrainFamilyMember> members)
        {
            if (member==null || members==null) return false;
            string Profile(TerrainSlot side) => members.FirstOrDefault(m=>m!=null && m.enabled &&
                m.role==TerrainFamilyRole.Straight && m.coverSide==side)?.coverJoin ?? "";
            if (Profile(member.coverSide)!=(member.coverJoin ?? "")) return false;
            return member.role!=TerrainFamilyRole.Convex && member.role!=TerrainFamilyRole.Concave ||
                Profile(member.otherSide)==(member.otherJoin ?? "");
        }

        // Metadata lives in the placement identity so a saved manual replacement retains its original role.
        private static bool ReadRole(TerrainPart part, out TerrainFamilyRole role, out TerrainSlot side, out TerrainSlot other)
        {
            role = default; side = default; other = default;
            var group = part?.DecorGroup;
            if (group == null || group.family == null || string.IsNullOrEmpty(part.Key)) return false;
            var prefix = group.id + ":family:";
            if (!part.Key.StartsWith(prefix,StringComparison.Ordinal)) return false;
            var fields = part.Key.Substring(prefix.Length).Split(':');
            return fields.Length >= 3 && Enum.TryParse(fields[0],out role) &&
                Enum.TryParse(fields[1],out side) && Enum.TryParse(fields[2],out other);
        }

        public static TerrainFamilyRole? RoleOf(TerrainPart part)
            => ReadRole(part,out var role,out _,out _) ? role : (TerrainFamilyRole?)null;

        public static bool MatchesPart(TerrainPart part, TerrainFamilyMember member)
            => member != null && ReadRole(part,out var role,out var side,out var other) &&
                member.Matches(role,side,other) && Compatible(member,part.DecorGroup.FamilyMembers);
    }
}

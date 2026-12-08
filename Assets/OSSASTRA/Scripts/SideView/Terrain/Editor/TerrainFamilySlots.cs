using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal static class TerrainFamilySlots
    {
        internal static bool IsCorner(TerrainFamilyRole role)
            => role == TerrainFamilyRole.Convex || role == TerrainFamilyRole.Concave;

        private static bool Horizontal(TerrainSlot side) => side == TerrainSlot.Top || side == TerrainSlot.Ceiling;
        private static bool IsFace(TerrainSlot side) => Horizontal(side) || side == TerrainSlot.Left || side == TerrainSlot.Right;

        private static bool ValidSlot(TerrainFamily family, TerrainFamilyRole role, TerrainSlot side, TerrainSlot other)
        {
            if (family == null || !IsFace(side) || family.sparse && role != TerrainFamilyRole.Straight) return false;
            if (IsCorner(role)) return IsFace(other) && Horizontal(side) != Horizontal(other);
            return role == TerrainFamilyRole.Straight || role == TerrainFamilyRole.Short ||
                role == TerrainFamilyRole.LowEnd || role == TerrainFamilyRole.HighEnd;
        }

        private static bool HasImage(TerrainArt art)
            => art != null && art.Image != null && art.PixelSize.x > 0 && art.PixelSize.y > 0;

        // Keep seam names identical to the first enabled straight in TerrainFamily.Compatible.
        // A disabled straight being enabled has to be considered at its real list position.
        private static string Profile(List<TerrainFamilyMember> members, TerrainSlot side, TerrainFamilyMember enabling = null)
            => members?.FirstOrDefault(m => m != null && (m.enabled || m == enabling) &&
                m.role == TerrainFamilyRole.Straight && m.coverSide == side)?.coverJoin ?? "";

        private static string StraightProfile(List<TerrainFamilyMember> members, TerrainSlot side)
        {
            if (members == null) return "";
            var active = members.FirstOrDefault(m => m != null && m.enabled &&
                m.role == TerrainFamilyRole.Straight && m.coverSide == side);
            if (active != null) return active.coverJoin;
            // When the last straight was removed, its ends and both arms of any joints
            // still carry the side's profile. Reuse it to reconnect an authored family.
            var survivor = members.FirstOrDefault(m => m != null &&
                (m.coverSide == side || IsCorner(m.role) && m.otherSide == side));
            if (survivor == null) return "";
            return survivor.coverSide == side ? survivor.coverJoin : survivor.otherJoin;
        }

        internal static bool CanEnable(TerrainFamily family, TerrainFamilyMember member, List<TerrainFamilyMember> members = null)
        {
            if (member == null || !ValidSlot(family, member.role, member.coverSide, member.otherSide) ||
                !HasImage(member.art) || !(member.size.x > .01f && member.size.y > .01f && member.weight > 0) ||
                !(member.span.x >= 0 && member.span.y <= 1 && member.span.y - member.span.x > .0001f)) return false;
            members ??= family.members;
            if (Profile(members, member.coverSide, member) != (member.coverJoin ?? "")) return false;
            return !IsCorner(member.role) || member.cornerLengths.x > 0 && member.cornerLengths.y > 0 &&
                Profile(members, member.otherSide) == (member.otherJoin ?? "");
        }

        internal static TerrainFamilyMember Add(TerrainFamily family, TerrainFamilyRole role, TerrainSlot side,
            TerrainSlot other, TerrainArt art, TerrainMap map, List<TerrainFamilyMember> members = null, Object owner = null)
        {
            var member = CreateMember(family, role, side, other, art, map, members);
            if (member == null) return null;
            owner = owner != null ? owner : family;
            Undo.RecordObject(owner, "添加素材族用途变体");
            members ??= family.members ??= new List<TerrainFamilyMember>();
            members.Add(member);
            member.enabled = CanEnable(family, member, members);
            EditorUtility.SetDirty(owner);
            return member;
        }

        // Build a calibrated candidate without writing to an asset or registering editor undo.
        internal static TerrainFamilyMember CreateMember(TerrainFamily family, TerrainFamilyRole role, TerrainSlot side,
            TerrainSlot other, TerrainArt art, TerrainMap map, List<TerrainFamilyMember> members = null)
        {
            if (!ValidSlot(family, role, side, other) || !HasImage(art) || map == null) return null;
            members ??= family.members;
            var slot = members?.Where(m => m != null && m.Matches(role, side, other)).ToArray();
            if (slot != null && slot.Any(m => m.art == art)) return null;

            var member = new TerrainFamilyMember {art = art, role = role, coverSide = side, otherSide = IsCorner(role) ? other : side};
            var reference = slot?.FirstOrDefault(m => m.enabled && CanEnable(family,m,members)) ??
                slot?.FirstOrDefault(m => CanEnable(family,m,members));
            if (reference != null)
            {
                // Length X belongs to coverSide. Legacy corners may use the reverse face order.
                member.coverSide = reference.coverSide;
                member.otherSide = reference.otherSide;
                member.coverJoin = reference.coverJoin;
                member.otherJoin = reference.otherJoin;
                member.pivot = reference.pivot;
                member.cornerLengths = reference.cornerLengths;
                member.size = reference.size;
                member.support = reference.support;
                member.span = reference.span;
            }
            else
            {
                member.size = TerrainScale.StampCells(art, map);
                member.coverJoin = role == TerrainFamilyRole.Straight ? StraightProfile(members, side) : Profile(members, side);
                float along = Horizontal(side) ? member.size.x : member.size.y;
                member.support = along * .75f;
                if (IsCorner(role))
                {
                    // Trial geometry assumes a centre vertex. Both legs lead from that vertex to
                    // their image borders. Painted ports and off-centre joints can be set in the editor.
                    member.pivot = Vector2.one * .5f;
                    member.cornerLengths = new Vector2(along, Horizontal(other) ? member.size.x : member.size.y) * .5f;
                    member.otherJoin = Profile(members, other);
                }
                else
                {
                    switch (side)
                    {
                        case TerrainSlot.Left: member.pivot = new Vector2(.92f,.5f); break;
                        case TerrainSlot.Right: member.pivot = new Vector2(.08f,.5f); break;
                        case TerrainSlot.Ceiling: member.pivot = new Vector2(.5f,.92f); break;
                        default: member.pivot = new Vector2(.5f,.08f); break;
                    }
                }
            }

            return member;
        }

        internal static bool Replace(TerrainFamily family, TerrainFamilyMember member, TerrainArt art,
            List<TerrainFamilyMember> members = null, Object owner = null)
        {
            members ??= family?.members;
            if (family == null || member == null || members == null || !members.Contains(member) ||
                !HasImage(art) || members.Any(m => m != null && m.art == art &&
                m.Matches(member.role, member.coverSide, member.otherSide))) return false;
            owner = owner != null ? owner : family;
            Undo.RecordObject(owner, "更换素材族用途变体");
            member.art = art;
            EditorUtility.SetDirty(owner);
            return true;
        }

        internal static bool Remove(TerrainFamily family, TerrainFamilyMember member,
            List<TerrainFamilyMember> members = null, Object owner = null)
        {
            members ??= family?.members;
            if (family == null || member == null || members == null || !members.Contains(member)) return false;
            owner = owner != null ? owner : family;
            Undo.RecordObject(owner, "移出素材族用途变体");
            members.Remove(member);
            EditorUtility.SetDirty(owner);
            return true;
        }
    }
}

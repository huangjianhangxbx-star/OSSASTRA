/* 横版地形工具的格坐标射程和通路判定，实体仍由地形网格提供。 */
using System;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainToolTargeting
    {
        public static bool WithinReach(double x, double y, TerrainPoint target, double range)
        {
            double dx = target.x + .5 - x;
            double dy = target.y + .5 - y;
            return dx * dx + dy * dy <= range * range;
        }

        public static bool ClearLine(TerrainGrid grid, double x, double y, TerrainPoint target)
            => ClearTo(grid, x, y, target, .5, .5) ||
                ClearTo(grid, x, y, target, .5, .98) || ClearTo(grid, x, y, target, .5, .02) ||
                ClearTo(grid, x, y, target, .98, .5) || ClearTo(grid, x, y, target, .02, .5);

        // 面心仍在目标格内。低角度瞄准可接触外露表面，不能跨过两块占格形成的窄缝。
        private static bool ClearTo(TerrainGrid grid, double x, double y, TerrainPoint target,
            double targetX, double targetY)
        {
            var current = new TerrainPoint((int)Math.Floor(x), (int)Math.Floor(y));
            double dx = target.x + targetX - x;
            double dy = target.y + targetY - y;
            int stepX = Math.Sign(dx), stepY = Math.Sign(dy);
            double strideX = stepX == 0 ? double.PositiveInfinity : 1 / Math.Abs(dx);
            double strideY = stepY == 0 ? double.PositiveInfinity : 1 / Math.Abs(dy);
            double crossingX = stepX == 0 ? double.PositiveInfinity :
                (current.x + (stepX > 0 ? 1 : 0) - x) / dx;
            double crossingY = stepY == 0 ? double.PositiveInfinity :
                (current.y + (stepY > 0 ? 1 : 0) - y) / dy;
            bool Blocks(TerrainPoint point) => !point.Equals(target) && grid.TryGetKit(point, out _);

            while (!current.Equals(target))
            {
                if (Math.Abs(crossingX - crossingY) < 1e-10)
                {
                    if (Blocks(current.Offset(stepX, 0)) || Blocks(current.Offset(0, stepY))) return false;
                    current = current.Offset(stepX, stepY);
                    crossingX += strideX;
                    crossingY += strideY;
                }
                else if (crossingX < crossingY)
                {
                    current = current.Offset(stepX, 0);
                    crossingX += strideX;
                }
                else
                {
                    current = current.Offset(0, stepY);
                    crossingY += strideY;
                }
                if (Blocks(current)) return false;
            }
            return true;
        }
    }
}

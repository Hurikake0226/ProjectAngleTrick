using System.Collections.Generic;
using UnityEngine;

namespace AT.Block
{
    /// <summary>一辺が1マスの占有セルを、半マス単位の中心座標で表します。</summary>
    public static class GridOccupancy
    {
        public static IEnumerable<Vector3Int> EnumerateCenters(BlockAuthoring block, GridBlockPose pose)
        {
            foreach (Vector3Int cell in block.OccupiedCells.allPositionsWithin)
            {
                yield return pose.HalfGridPivot + (2 * cell.x) * pose.Basis.Right +
                    (2 * cell.y - 1) * pose.Basis.Up + (2 * cell.z) * pose.Basis.Forward;
            }
        }

        /// <summary>境界で接するセルを許可し、体積が重なる場合だけ衝突とします。</summary>
        public static bool Overlaps(Vector3Int center, HashSet<Vector3Int> occupied)
        {
            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    for (int z = -1; z <= 1; z++)
                    {
                        if (occupied.Contains(center + new Vector3Int(x, y, z)))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        public static bool Overlaps(Bounds first, Bounds second)
        {
            const float margin = 0.0001f;
            Vector3 min = Vector3.Max(first.min, second.min);
            Vector3 max = Vector3.Min(first.max, second.max);
            return max.x - min.x > margin && max.y - min.y > margin && max.z - min.z > margin;
        }
    }
}

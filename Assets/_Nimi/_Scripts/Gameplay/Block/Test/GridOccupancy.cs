using System.Collections.Generic;
using UnityEngine;

namespace AT.Block
{
    /// <summary>ブロックがどのマスを埋めるかを調べます。移動や回転で、他のブロックにめり込むかの判定に使います。</summary>
    public static class GridOccupancy
    {
        /// <summary>ブロックが埋める各マスの中心を、ステージ共通の半マス座標で返します。</summary>
        public static IEnumerable<Vector3Int> EnumerateCenters(BlockAuthoring block, GridBlockPose pose)
        {
            // 1マス進むと数値は2です。通常ブロックの Pivot は上面にあるので、中心は半マス下へずらします。
            // ブロックを回転させたときは、このずらし方もブロックの右・上・前に合わせます。
            foreach (Vector3Int cell in block.OccupiedCells.allPositionsWithin)
            {
                yield return pose.HalfGridPivot + (2 * cell.x) * pose.Basis.Right +
                    (2 * cell.y - 1) * pose.Basis.Up + (2 * cell.z) * pose.Basis.Forward;
            }
        }

        /// <summary>置こうとしている1マスが、すでに埋まっているマスにめり込むかを調べます。</summary>
        public static bool Overlaps(Vector3Int center, HashSet<Vector3Int> occupied)
        {
            // 1マスの幅は2です。中心の差が全ての軸で1以下なら重なり、差が2ある軸では端で触れるだけです。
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

        /// <summary>ワールドの各軸に沿った2つの箱が、体積を持って重なるかを調べます。</summary>
        public static bool Overlaps(Bounds first, Bounds second)
        {
            // 境界だけが触れた場合に丸め誤差で衝突とならないよう、各軸に小さな余裕を持たせます。
            const float margin = 0.0001f;
            Vector3 min = Vector3.Max(first.min, second.min);
            Vector3 max = Vector3.Min(first.max, second.max);
            return max.x - min.x > margin && max.y - min.y > margin && max.z - min.z > margin;
        }
    }
}

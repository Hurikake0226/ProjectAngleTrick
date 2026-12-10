using System.Collections.Generic;

using UnityEngine;

namespace AT.Block.New
{
    /// <summary>3Dの接触と通常接続から、足場が動ける区間を求めます。</summary>
    internal static class BlockDragLimits
    {
        // 面や辺が接するだけの場合に、計算誤差で重なったと判定しないための余裕です。
        private const float BoundaryTolerance = 0.0001f;

        // 平行な軸や、軸方向の速度がほぼゼロのときを判定するための精度です。
        private const float DirectionTolerance = 0.00001f;

        /// <summary>BlockAuthoring の Occupied Cells をワールド空間の向き付きの箱として表します。</summary>
        private readonly struct OccupiedBox
        {
            // 箱のローカル軸ごとの半分の長さです。
            private readonly Vector3 _extents;

            /// <summary>Pivot から Occupied Cells の中心オフセットを加えたワールド座標です。</summary>
            public Vector3 Center { get; }

            /// <summary>箱のローカル X 軸に対応するワールド方向です。</summary>
            public Vector3 Right { get; }

            /// <summary>箱のローカル Y 軸に対応するワールド方向です。</summary>
            public Vector3 Up { get; }

            /// <summary>箱のローカル Z 軸に対応するワールド方向です。</summary>
            public Vector3 Forward { get; }

            /// <summary>既存の遮蔽判定と同じ位置・回転・サイズで箱を作ります。</summary>
            public OccupiedBox(Transform pivot, Bounds bounds)
            {
                Quaternion rotation = pivot.rotation;
                Center = pivot.position + rotation * bounds.center;
                Right = rotation * Vector3.right;
                Up = rotation * Vector3.up;
                Forward = rotation * Vector3.forward;
                _extents = bounds.extents;
            }

            /// <summary>1本の軸に箱を投影したとき、中心から端までの長さを返します。</summary>
            public float ProjectionRadius(Vector3 axis)
            {
                return Mathf.Abs(Vector3.Dot(axis, Right)) * _extents.x +
                    Mathf.Abs(Vector3.Dot(axis, Up)) * _extents.y +
                    Mathf.Abs(Vector3.Dot(axis, Forward)) * _extents.z;
            }
        }

        /// <summary>開始位置を0として、足場が両方向に移動できる相対距離を返します。</summary>
        public static (float Minimum, float Maximum) Calculate(
            BlockAuthoring moving, IReadOnlyList<BlockAuthoring> blocks, Vector3 direction,
            float minimum, float maximum)
        {
            if (!TryGetBox(moving, out var movingBox))
            {
                return (0f, 0f);
            }

            // 2つの占有範囲を立体として比較するため、それぞれのローカル軸を使います。
            var axes = new Vector3[6];
            axes[0] = movingBox.Right;
            axes[1] = movingBox.Up;
            axes[2] = movingBox.Forward;

            foreach (BlockAuthoring block in blocks)
            {
                if (block == null || block == moving || !block.isActiveAndEnabled || block.Pivot == null)
                {
                    continue;
                }

                if (TryGetBox(block, out var obstacle))
                {
                    axes[3] = obstacle.Right;
                    axes[4] = obstacle.Up;
                    axes[5] = obstacle.Forward;

                    if (TryGetPhysicalOverlap(movingBox, obstacle, direction, axes,
                            out float enter, out float exit))
                    {
                        LimitPhysicalRange(enter, exit, ref minimum, ref maximum);
                    }
                }

                LimitAtNormalConnections(moving, block, direction, ref minimum, ref maximum);

                if (minimum == 0f && maximum == 0f)
                {
                    break;
                }
            }

            return (minimum, maximum);
        }

        /// <summary>ワールド座標で接続点が一致する位置のうち、各方向で最初に届く位置を停止候補にします。</summary>
        private static void LimitAtNormalConnections(
            BlockAuthoring moving, BlockAuthoring obstacle, Vector3 direction,
            ref float minimum, ref float maximum)
        {
            foreach (Transform movingMarker in moving.EdgeMarkers)
            {
                foreach (Transform obstacleMarker in obstacle.EdgeMarkers)
                {
                    Vector3 difference = obstacleMarker.position - movingMarker.position;
                    float offset = Vector3.Dot(difference, direction);

                    // 差に移動軸と直交する成分があれば、レールに沿って動いても接続点は一致しません。
                    // Vector3の比較は、歩行用の通常接続と同じ許容誤差を使います。
                    if (difference != direction * offset)
                    {
                        continue;
                    }

                    // 整数マスで一致する場合は整数値を使い、誤差で手前のマスに丸められるのを防ぎます。
                    float cell = Mathf.Round(offset);
                    if (difference == direction * cell)
                    {
                        offset = cell;
                    }

                    // 開始時点ですでに一致している接続点からは離れられます。
                    // 相手の立体に入り込む方向は占有範囲の判定で止まります。
                    if (offset < 0f)
                    {
                        minimum = Mathf.Max(minimum, offset);
                    }
                    else if (offset > 0f)
                    {
                        maximum = Mathf.Min(maximum, offset);
                    }
                }
            }
        }


        /// <summary>判定に使える Pivot と体積を持つブロックから箱を取得します。</summary>
        private static bool TryGetBox(BlockAuthoring block, out OccupiedBox box)
        {
            box = default;
            if (block == null || !block.isActiveAndEnabled || block.Pivot == null)
            {
                return false;
            }

            Bounds bounds = block.OccupiedCells;
            Vector3 extents = bounds.extents;
            if (extents.x <= BoundaryTolerance || extents.y <= BoundaryTolerance ||
                extents.z <= BoundaryTolerance)
            {
                return false;
            }

            box = new OccupiedBox(block.Pivot, bounds);
            return true;
        }

        /// <summary>足場の占有範囲が3Dで重なる区間を求めます。</summary>
        private static bool TryGetPhysicalOverlap(
            OccupiedBox moving, OccupiedBox obstacle, Vector3 direction, Vector3[] axes,
            out float enter, out float exit)
        {
            enter = float.NegativeInfinity;
            exit = float.PositiveInfinity;
            Vector3 centerDifference = moving.Center - obstacle.Center;

            // 2つの辺の外積が分離軸の候補です。各軸で重なる距離の共通部分を残します。
            for (int i = 0; i < axes.Length; i++)
            {
                for (int j = i + 1; j < axes.Length; j++)
                {
                    Vector3 cross = Vector3.Cross(axes[i], axes[j]);
                    float length = cross.magnitude;
                    if (length <= DirectionTolerance)
                    {
                        continue;
                    }

                    Vector3 axis = cross / length;
                    float radius = moving.ProjectionRadius(axis) + obstacle.ProjectionRadius(axis);
                    float lower = -radius + BoundaryTolerance;
                    float upper = radius - BoundaryTolerance;

                    float start = Vector3.Dot(centerDifference, axis);
                    float speed = Vector3.Dot(direction, axis);
                    if (Mathf.Abs(speed) <= DirectionTolerance)
                    {
                        if (start <= lower || start >= upper)
                        {
                            return false;
                        }

                        continue;
                    }

                    float first = (lower - start) / speed;
                    float second = (upper - start) / speed;
                    enter = Mathf.Max(enter, Mathf.Min(first, second));
                    exit = Mathf.Min(exit, Mathf.Max(first, second));
                    if (enter >= exit)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>実際にめり込む区間の手前で止め、開始時にめり込んでいる場合は両方向を止めます。</summary>
        private static void LimitPhysicalRange(float enter, float exit, ref float minimum, ref float maximum)
        {
            if (enter >= 0f)
            {
                maximum = Mathf.Min(maximum, enter);
            }
            else if (exit <= 0f)
            {
                minimum = Mathf.Max(minimum, exit);
            }
            else
            {
                minimum = 0f;
                maximum = 0f;
            }
        }
    }
}

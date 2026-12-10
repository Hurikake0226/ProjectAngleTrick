using System.Collections.Generic;

using UnityEngine;

using OccupiedBox = AT.Block.New.BlockDragLimits.OccupiedBox;

namespace AT.Block.New
{
    /// <summary>ブロックの占有範囲を使って、回転の経路にめり込みがあるかを調べます。</summary>
    internal static class BlockRotationCollision
    {
        // 面や辺が接するだけの場合は、丸め誤差を含めて通過を許可します。
        private const float ContactTolerance = 0.0001f;

        // 箱の軸がほぼ平行な場合、外積から安定した方向を求められません。
        private const float AxisToleranceSquared = 0.0000000001f;

        // 細分化しても安全と確認できない区間は、通過を許可しないようにします。
        private const int MaxSubdivisionDepth = 20;

        /// <summary>現在の姿勢から指定角度まで回したとき、経路を遮るブロックを返します。</summary>
        public static BlockAuthoring FindBlocker(
            HashSet<BlockAuthoring> members, HashSet<GameObject> bodies, IReadOnlyList<BlockAuthoring> stageBlocks,
            Vector3 center, Vector3 rotationAxis, float angle)
        {
            var boxes = new List<OccupiedBox>(members.Count);
            foreach (BlockAuthoring member in members)
            {
                if (BlockDragLimits.TryGetBox(member, out OccupiedBox box))
                {
                    boxes.Add(box);
                }
            }

            foreach (BlockAuthoring obstacle in stageBlocks)
            {
                if (obstacle == null || bodies.Contains(obstacle.gameObject) ||
                    !BlockDragLimits.TryGetBox(obstacle, out OccupiedBox obstacleBox))
                {
                    continue;
                }

                foreach (OccupiedBox box in boxes)
                {
                    if (!IsSweepClear(box, obstacleBox, center, rotationAxis, angle))
                    {
                        return obstacle;
                    }
                }
            }

            return null;
        }

        /// <summary>箱が円弧上を動く間に、相手の箱と重ならないかを調べます。</summary>
        internal static bool IsSweepClear(
            OccupiedBox box, OccupiedBox obstacle, Vector3 center, Vector3 axis, float angle,
            bool rotateOrientation = true)
        {
            // 箱の中心の回転半径です。向きも変わる場合は、中心から頂点までの距離も加えます。
            float sweepRadius = Vector3.Cross(box.Center - center, axis).magnitude;
            if (rotateOrientation)
            {
                sweepRadius += box.BoundingRadius;
            }

            return IsIntervalClear(box, obstacle, center, axis, sweepRadius,
                0f, angle, MaxSubdivisionDepth, rotateOrientation);
        }

        /// <summary>指定した角度区間を、安全を確認できるまで分割します。</summary>
        private static bool IsIntervalClear(
            OccupiedBox startBox, OccupiedBox obstacle, Vector3 center, Vector3 rotationAxis,
            float sweepRadius, float from, float to, int remainingDepth, bool rotateOrientation)
        {
            float midpoint = (from + to) * 0.5f;
            Quaternion turn = Quaternion.AngleAxis(midpoint, rotationAxis);
            OccupiedBox middle = startBox.RotateAround(center, turn, rotateOrientation);

            // 中間角度から区間の端までの最大移動距離です。
            // 弧の両端の直線距離は「2 × 半径 × sin(角度差の半分)」で求められます。
            float movementBound = 2f * sweepRadius * Mathf.Sin(Mathf.Abs(to - from) * Mathf.Deg2Rad * 0.25f);
            float largestGap = float.NegativeInfinity;

            for (int i = 0; i < 3; i++)
            {
                Vector3 movingAxis = GetBoxAxis(middle, i);
                Vector3 obstacleAxis = GetBoxAxis(obstacle, i);
                if (SeparatesInterval(middle, obstacle, movingAxis, rotationAxis, movementBound, ref largestGap) ||
                    SeparatesInterval(middle, obstacle, obstacleAxis, rotationAxis, movementBound, ref largestGap))
                {
                    return true;
                }

                // 2つの辺の外積も候補にすると、角度の付いた箱のすき間を調べられます。
                for (int j = 0; j < 3; j++)
                {
                    Vector3 cross = Vector3.Cross(movingAxis, GetBoxAxis(obstacle, j));
                    if (SeparatesInterval(middle, obstacle, cross, rotationAxis, movementBound, ref largestGap))
                    {
                        return true;
                    }
                }
            }

            if (largestGap < -ContactTolerance || remainingDepth == 0)
            {
                return false;
            }

            // 中間では離れていても、区間全体の安全が確かめられなければ前半と後半を調べます。
            return IsIntervalClear(startBox, obstacle, center, rotationAxis,
                       sweepRadius, from, midpoint, remainingDepth - 1, rotateOrientation) &&
                   IsIntervalClear(startBox, obstacle, center, rotationAxis,
                       sweepRadius, midpoint, to, remainingDepth - 1, rotateOrientation);
        }

        /// <summary>候補の軸で、区間全体にわたって箱同士が離れているかを調べます。</summary>
        private static bool SeparatesInterval(
            OccupiedBox moving, OccupiedBox obstacle, Vector3 axis, Vector3 rotationAxis,
            float movementBound, ref float largestGap)
        {
            if (axis.sqrMagnitude <= AxisToleranceSquared)
            {
                return false;
            }

            Vector3 direction = axis / axis.magnitude;
            float centerDistance = Mathf.Abs(Vector3.Dot(moving.Center - obstacle.Center, direction));
            float gap = centerDistance - moving.ProjectionRadius(direction) - obstacle.ProjectionRadius(direction);
            largestGap = Mathf.Max(largestGap, gap);

            // 回転軸と平行な方向には動かないため、候補の軸に沿った移動分だけを取り出します。
            float projectedMovement = movementBound * Vector3.Cross(direction, rotationAxis).magnitude;
            return gap >= projectedMovement - ContactTolerance;
        }

        /// <summary>箱の辺の方向を、分離軸の候補として取り出します。</summary>
        private static Vector3 GetBoxAxis(OccupiedBox box, int index)
        {
            return index switch
            {
                0 => box.Right,
                1 => box.Up,
                _ => box.Forward
            };
        }
    }
}

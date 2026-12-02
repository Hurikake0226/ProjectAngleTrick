using System;
using UnityEngine;

namespace AT.Camera.Core
{
    /// <summary>直交する上方向と方位で識別する、確定済みカメラ姿勢です。</summary>
    public readonly struct CameraViewKey : IEquatable<CameraViewKey>
    {
        public const int Count = 24;

        private static readonly Vector3Int[] s_upAxes =
        {
            Vector3Int.up, Vector3Int.down, Vector3Int.right, Vector3Int.left,
            Vector3Int.forward, Vector3Int.back
        };

        public int Index { get; }
        public int Heading => Index % 4;
        public Vector3Int Up => s_upAxes[Index / 4];
        public Vector3Int Forward
        {
            get
            {
                Vector3Int up = Up;
                Vector3Int direction = up.z == 0 ? Vector3Int.forward : Vector3Int.up;
                return RotateVector(direction, up, Heading);
            }
        }

        public Vector3Int Right => Cross(Up, Forward);
        public Quaternion Rotation => Quaternion.LookRotation(Forward, Up);

        public CameraViewKey(int index)
        {
            if ((uint)index >= Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            Index = index;
        }

        /// <summary>カメラ全体をワールドの指定軸で回し、回転後の姿勢を返します。</summary>
        public CameraViewKey RotateAround(Vector3Int axis, int quarterTurns)
        {
            return FromAxes(RotateVector(Up, axis, quarterTurns), RotateVector(Forward, axis, quarterTurns));
        }

        /// <summary>上方向を揃えます。反対向きの場合は、現在の前方向を軸にします。</summary>
        public CameraViewKey AlignUp(Vector3Int up)
        {
            if (Up == up)
            {
                return this;
            }

            return Up == -up ? RotateAround(Forward, 2) : RotateAround(Cross(Up, up), 1);
        }

        public static CameraViewKey FromAxes(Vector3Int up, Vector3Int forward)
        {
            int group = Array.IndexOf(s_upAxes, up);
            if (group >= 0)
            {
                for (int heading = 0; heading < 4; heading++)
                {
                    var key = new CameraViewKey(group * 4 + heading);
                    if (key.Forward == forward)
                    {
                        return key;
                    }
                }
            }

            throw new ArgumentException("上方向と前方向に直交するグリッド軸を指定してください。");
        }

        public static Vector3Int RotateVector(Vector3Int vector, Vector3Int axis, int quarterTurns)
        {
            // 平行成分は残し、直交成分だけを90度ずつ回します。
            for (int i = (quarterTurns % 4 + 4) % 4; i > 0; i--)
            {
                vector = Cross(axis, vector) + axis * Dot(axis, vector);
            }

            return vector;
        }

        public static bool TryGetAxis(Vector3 worldDirection, out Vector3Int axis)
        {
            axis = Vector3Int.RoundToInt(worldDirection);
            return axis.sqrMagnitude == 1 && (worldDirection - (Vector3)axis).sqrMagnitude < 0.000001f;
        }

        private static Vector3Int Cross(Vector3Int first, Vector3Int second)
        {
            return new Vector3Int(first.y * second.z - first.z * second.y,
                first.z * second.x - first.x * second.z, first.x * second.y - first.y * second.x);
        }

        private static int Dot(Vector3Int first, Vector3Int second)
        {
            return first.x * second.x + first.y * second.y + first.z * second.z;
        }

        public bool Equals(CameraViewKey other) => Index == other.Index;
        public override bool Equals(object other) => other is CameraViewKey key && Equals(key);
        public override int GetHashCode() => Index;
        public override string ToString() => $"{Up}・{Heading * 90}°";
    }
}

using System;

using UnityEngine;

namespace AT.Camera.Core
{
    public static class CameraDirectionUtility
    {
        public static Vector3 ScaleOffset(CameraDirection direction, Vector3 offset)
        {
            Vector3 scale = direction switch
            {
                CameraDirection.South => new Vector3(-1f, 1f, -1f),
                CameraDirection.West => new Vector3(-1f, 1f, 1f),
                CameraDirection.North => new Vector3(1f, 1f, 1f),
                CameraDirection.East => new Vector3(1f, 1f, -1f),
                _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null)
            };

            return Vector3.Scale(offset, scale);
        }

        public static float GetYawDegrees(CameraDirection direction)
        {
            return direction switch
            {
                CameraDirection.South => 90f,
                CameraDirection.West => 180f,
                CameraDirection.North => 270f,
                CameraDirection.East => 0f,
                _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null)
            };
        }

        public static CameraDirection GetNextDirection(CameraDirection direction)
        {
            return direction == CameraDirection.East ? CameraDirection.South : direction + 1;
        }

        public static CameraDirection GetPreviousDirection(CameraDirection direction)
        {
            return direction == CameraDirection.South ? CameraDirection.East : direction - 1;
        }
    }
}

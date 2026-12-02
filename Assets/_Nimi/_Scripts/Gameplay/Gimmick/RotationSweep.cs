using System.Collections.Generic;
using AT.Block;
using UnityEngine;

namespace AT.Gimmick
{
    /// <summary>90度になるまでの回転経路を、各セルの動きを覆う範囲で検査します。</summary>
    internal sealed class RotationSweep
    {
        private const int SamplesPerTurn = 36;
        private readonly List<Bounds> _obstacles = new();
        private readonly List<(Vector3 Position, bool SupportsPassenger)> _cells = new();
        private readonly List<Vector3> _pivots = new();
        private readonly BlockConnectionStage _stage;
        private readonly Vector3 _center;
        private readonly Vector3 _axis;
        private readonly Bounds _passenger;
        private readonly bool _riding;

        public RotationSweep(BlockConnectionStage stage, BlockAuthoring[] group, Vector3 center, Vector3 axis,
            Bounds passenger, BlockAuthoring support, BoxCollider[] forbiddenVolumes)
        {
            _stage = stage;
            _center = center;
            _axis = axis;
            _passenger = passenger;
            _riding = support != null;
            var members = new HashSet<BlockAuthoring>(group);
            foreach (BlockAuthoring block in stage.Blocks)
            {
                bool moves = members.Contains(block);
                stage.TryGetPose(block, out GridBlockPose pose);
                if (moves)
                {
                    _pivots.Add(block.Pivot.position);
                }

                foreach (Vector3Int cell in GridOccupancy.EnumerateCenters(block, pose))
                {
                    Vector3 world = stage.GridOrigin + (Vector3)cell * 0.5f;
                    if (moves)
                    {
                        _cells.Add((world, block == support));
                    }
                    else
                    {
                        _obstacles.Add(new Bounds(world, Vector3.one));
                    }
                }
            }

            if (forbiddenVolumes != null)
            {
                foreach (BoxCollider volume in forbiddenVolumes)
                {
                    if (volume != null && volume.enabled && volume.gameObject.activeInHierarchy)
                    {
                        _obstacles.Add(volume.bounds);
                    }
                }
            }

            if (!_riding)
            {
                _obstacles.Add(passenger);
            }
        }

        public int FindLimit(int signedTurns, Vector3 feet, Vector3 initialUp)
        {
            int validTurns = 0;
            int sign = System.Math.Sign(signedTurns);
            for (int turn = 1; turn <= Mathf.Abs(signedTurns); turn++)
            {
                float fromDegrees = sign * (turn - 1) * 90f;
                Quaternion end = Quaternion.AngleAxis(sign * turn * 90f, _axis);
                if (!EndsOnGrid(end) || !CanSweepTurn(fromDegrees, sign, feet) ||
                    (_riding && !CanAlignPassenger(end, feet, initialUp)))
                {
                    break;
                }

                validTurns = sign * turn;
            }

            return validTurns;
        }

        private bool EndsOnGrid(Quaternion rotation)
        {
            foreach (Vector3 pivot in _pivots)
            {
                if (!_stage.IsGridPosition(RotatePoint(rotation, pivot)))
                {
                    return false;
                }
            }

            return true;
        }

        private bool CanSweepTurn(float startDegrees, int sign, Vector3 feet)
        {
            const float step = 90f / SamplesPerTurn;
            const float halfStepRadians = step * Mathf.Deg2Rad * 0.5f;
            Vector3 planar = Vector3.one - Abs(_axis);
            for (int i = 0; i < SamplesPerTurn; i++)
            {
                Quaternion frame = Quaternion.AngleAxis(startDegrees + sign * (i + 0.5f) * step, _axis);
                Vector3 extent = (Abs(frame * Vector3.right) + Abs(frame * Vector3.up) + Abs(frame * Vector3.forward)) * 0.5f;
                float distanceToFeet = Vector3.ProjectOnPlane(feet - _center, _axis).magnitude;
                Vector3 bodyCenter = _passenger.center + RotatePoint(frame, feet) - feet;
                Vector3 bodySize = _passenger.size + 2f * distanceToFeet * halfStepRadians * planar;
                var sweptBody = new Bounds(bodyCenter, bodySize);
                if (_riding && Hits(sweptBody))
                {
                    return false;
                }

                foreach (var cell in _cells)
                {
                    // 中間点からセルの角が進み得る最大距離を足し、サンプル間も覆います。
                    float distance = Vector3.ProjectOnPlane(cell.Position - _center, _axis).magnitude + 0.707107f;
                    Vector3 swept = extent + planar * (distance * halfStepRadians);
                    var sweptCell = new Bounds(RotatePoint(frame, cell.Position), swept * 2f);
                    if (Hits(sweptCell) || (_riding && !cell.SupportsPassenger && GridOccupancy.Overlaps(sweptCell, sweptBody)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private bool CanAlignPassenger(Quaternion end, Vector3 feet, Vector3 up)
        {
            Vector3 targetUp = end * up;
            Quaternion alignment = Quaternion.FromToRotation(up, targetUp);
            float degrees = Quaternion.Angle(Quaternion.identity, alignment);
            if (degrees < 0.001f)
            {
                return true;
            }

            int samples = Mathf.CeilToInt(degrees / (90f / SamplesPerTurn));
            Vector3 finalFeet = RotatePoint(end, feet);
            Vector3 bodyOffset = _passenger.center - feet;
            float padding = (_passenger.extents.magnitude + Vector3.Distance(feet, _passenger.center)) *
                degrees * Mathf.Deg2Rad / (2f * samples);
            for (int i = 0; i < samples; i++)
            {
                Quaternion frame = Quaternion.Slerp(Quaternion.identity, alignment, (i + 0.5f) / samples);
                Vector3 extent = Abs(frame * new Vector3(_passenger.extents.x, 0f, 0f)) +
                    Abs(frame * new Vector3(0f, _passenger.extents.y, 0f)) +
                    Abs(frame * new Vector3(0f, 0f, _passenger.extents.z));
                Vector3 bodyCenter = finalFeet + frame * bodyOffset;
                if (Hits(new Bounds(bodyCenter, 2f * (extent + Vector3.one * padding))))
                {
                    return false;
                }
            }

            return true;
        }

        private bool Hits(Bounds bounds)
        {
            foreach (Bounds obstacle in _obstacles)
            {
                if (GridOccupancy.Overlaps(bounds, obstacle))
                {
                    return true;
                }
            }

            return false;
        }

        private Vector3 RotatePoint(Quaternion rotation, Vector3 point) => _center + rotation * (point - _center);
        private static Vector3 Abs(Vector3 value) => new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
    }
}

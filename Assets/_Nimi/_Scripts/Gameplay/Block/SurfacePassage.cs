using System;
using System.Collections.Generic;
using AT.Camera.Core;
using UnityEngine;

namespace AT.Block
{
    public enum PassageDirection
    {
        Both,
        EntranceToExit,
        ExitToEntrance
    }

    public enum PassageKind
    {
        Stair,
        InnerCurve,
        OuterCurve
    }

    /// <summary>同一ブロック内の入口・出口と、その間を移動する経路を指定します。</summary>
    [Serializable]
    public sealed class SurfacePassageAuthoring
    {
        [SerializeField, Min(0)] private int _entrance;
        [SerializeField, Min(0)] private int _exit = 1;
        [SerializeField] private PassageDirection _direction;
        [SerializeField] private Transform[] _waypoints;
        [SerializeField, Min(0.01f)] private float _speedMultiplier = 1f;
        [SerializeField, Min(0.01f)] private float _traversalCost = 1f;
        [SerializeField] private PassageKind _kind;
        [SerializeField] private Transform _arcCenter;
        [SerializeField] private bool _alignCamera = true;

        public int Entrance => _entrance;
        public int Exit => _exit;
        public PassageDirection Direction => _direction;
        public IReadOnlyList<Transform> Waypoints => _waypoints;
        public float SpeedMultiplier => Mathf.Max(0.01f, _speedMultiplier);
        public float TraversalCost => Mathf.Max(0.01f, _traversalCost);
        public PassageKind Kind => _kind;
        public Transform ArcCenter => _arcCenter;
        public bool AlignCamera => _alignCamera;

        internal bool CanConnect(WalkableSurface from, WalkableSurface to)
        {
            if (_kind == PassageKind.Stair)
            {
                return from.Normal == to.Normal;
            }

            if (_arcCenter == null || Vector3.Dot(from.Normal, to.Normal) != 0f)
            {
                return false;
            }

            // 曲面の端点を法線から検証し、逆走でも同じ円弧の上に足元が来るようにします。
            Vector3 start = from.Anchor.position - _arcCenter.position;
            Vector3 end = to.Anchor.position - _arcCenter.position;
            float sign = _kind == PassageKind.InnerCurve ? -1f : 1f;
            float radius = Vector3.Dot(start, from.Normal) * sign;
            const float toleranceSquared = 0.000001f;
            return radius > 0.001f &&
                   (start - (Vector3)from.Normal * (radius * sign)).sqrMagnitude < toleranceSquared &&
                   (end - (Vector3)to.Normal * (radius * sign)).sqrMagnitude < toleranceSquared;
        }
    }

    /// <summary>歩行面間を渡る有向リンクです。逆走する場合は経由点も逆順になります。</summary>
    public sealed class SurfacePassage
    {
        private readonly IReadOnlyList<Transform> _waypoints;
        private readonly bool _reverse;
        private readonly Transform _arcCenter;
        private readonly bool _alignCamera;

        public WalkableSurface From { get; }
        public WalkableSurface To { get; }
        public float SpeedMultiplier { get; }
        public float Cost { get; }
        public PassageKind Kind { get; }
        public bool IsCurve => Kind != PassageKind.Stair;
        public float ArcLength => IsCurve ? Vector3.Distance(From.Anchor.position, _arcCenter.position) * (Mathf.PI * 0.5f) : 0f;

        internal SurfacePassage(WalkableSurface from, WalkableSurface to, SurfacePassageAuthoring source, bool reverse)
        {
            From = from;
            To = to;
            _waypoints = source.Waypoints;
            _reverse = reverse;
            SpeedMultiplier = source.SpeedMultiplier;
            Cost = source.TraversalCost;
            Kind = source.Kind;
            _arcCenter = source.ArcCenter;
            _alignCamera = source.AlignCamera;
        }

        public CameraViewKey GetArrivalView(CameraViewKey departure)
        {
            return IsCurve && _alignCamera ? departure.AlignUp(To.Normal) : departure;
        }

        /// <summary>90度の円弧を同じ進行度で評価し、足元の位置・接線・法線を返します。</summary>
        public void SampleCurve(float progress, out Vector3 position, out Quaternion rotation)
        {
            Vector3 axis = Vector3.Cross(From.Normal, To.Normal);
            Quaternion frame = Quaternion.AngleAxis(90f * Mathf.Clamp01(progress), axis);
            Vector3 radial = frame * (From.Anchor.position - _arcCenter.position);
            Vector3 tangent = Vector3.Cross(axis, radial);
            position = _arcCenter.position + radial;
            rotation = Quaternion.LookRotation(tangent, frame * (Vector3)From.Normal);
        }

        public IEnumerable<Vector3> GetWaypoints()
        {
            int count = _waypoints?.Count ?? 0;
            for (int i = 0; i < count; i++)
            {
                Transform waypoint = _waypoints[_reverse ? count - i - 1 : i];
                if (waypoint != null)
                {
                    yield return waypoint.position;
                }
            }
        }
    }
}

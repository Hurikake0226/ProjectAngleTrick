using System;
using System.Collections.Generic;
using AT.Camera.Core;
using UnityEngine;

namespace AT.Block
{
    /// <summary>Inspector で指定する通路の通行方向です。</summary>
    public enum PassageDirection
    {
        Both,
        EntranceToExit,
        ExitToEntrance
    }

    /// <summary>階段は経由点、内側・外側の曲面は90度の円弧に沿って移動します。</summary>
    public enum PassageKind
    {
        Stair,
        InnerCurve,
        OuterCurve
    }

    /// <summary>階段の下から上へ進むなど、同じブロックの中にある入口と出口を Inspector でつなぎます。</summary>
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

        /// <summary>ブロックの Surfaces にある、入口側の面の番号です。</summary>
        public int Entrance => _entrance;

        /// <summary>ブロックの Surfaces にある、出口側の面の番号です。</summary>
        public int Exit => _exit;
        public PassageDirection Direction => _direction;

        /// <summary>階段を入口から出口へ歩くときに、足元が通る中間地点です。</summary>
        public IReadOnlyList<Transform> Waypoints => _waypoints;

        /// <summary>通路を歩くときの移動速度に掛ける倍率です。</summary>
        public float SpeedMultiplier => Mathf.Max(0.01f, _speedMultiplier);

        /// <summary>経路探索で別の道と比べるときの重みです。小さい経路ほど選ばれやすくなります。</summary>
        public float TraversalCost => Mathf.Max(0.01f, _traversalCost);
        public PassageKind Kind => _kind;

        /// <summary>曲面を通る円弧の中心です。</summary>
        public Transform ArcCenter => _arcCenter;

        /// <summary>曲面を出たときに、カメラの上方向を到着面に合わせる設定です。</summary>
        public bool AlignCamera => _alignCamera;

        // 階段は上下の歩行面が平行で同じ向き、曲面は両端の歩行面が直角であることを確かめます。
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

            // 入口と出口が、指定した中心から同じ半径の円周上にあるかを確かめます。
            // 内側の曲面では足元から頭が円の中心を向き、外側では中心から離れる方向を向きます。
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

    /// <summary>出発側と到着側が決まった通路1本です。双方向の階段は、上りと下りの通路を1本ずつ持ちます。</summary>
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

        /// <summary>到着後に使うカメラの視点を調べます。カメラを追従させる曲面では、到着面の向きに合わせます。</summary>
        public CameraViewKey GetArrivalView(CameraViewKey departure)
        {
            return IsCurve && _alignCamera ? departure.AlignUp(To.Normal) : departure;
        }

        /// <summary>入口を0、出口を1とし、90度の円弧上でのプレイヤーの足元と向きを求めます。</summary>
        public void SampleCurve(float progress, out Vector3 position, out Quaternion rotation)
        {
            // 入口と出口の両方に沿う回転軸を求め、円の中心から入口への線を回して足元を決めます。
            Vector3 axis = Vector3.Cross(From.Normal, To.Normal);
            Quaternion frame = Quaternion.AngleAxis(90f * Mathf.Clamp01(progress), axis);
            Vector3 radial = frame * (From.Anchor.position - _arcCenter.position);
            Vector3 tangent = Vector3.Cross(axis, radial);
            position = _arcCenter.position + radial;
            rotation = Quaternion.LookRotation(tangent, frame * (Vector3)From.Normal);
        }

        /// <summary>この通路を進む順に中間地点を返します。下りは、上り用に設定した点を出口側から辿ります。</summary>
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

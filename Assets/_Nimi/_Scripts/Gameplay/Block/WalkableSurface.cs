using System;
using System.Collections.Generic;
using UnityEngine;

namespace AT.Block
{
    public enum WalkableSurfaceType
    {
        Normal,
        Stair,
        InnerCurve,
        OuterCurve
    }

    /// <summary>ブロックの一つの歩行面を Inspector で定義します。</summary>
    [Serializable]
    public sealed class WalkableSurfaceAuthoring
    {
        [SerializeField] private Transform _anchor;
        [SerializeField] private Collider _collider;
        [SerializeField] private Transform[] _ports;
        [SerializeField] private WalkableSurfaceType _type;
        [SerializeField] private bool _isWalkable = true;

        public Transform Anchor => _anchor;
        public Collider Collider => _collider;
        public IReadOnlyList<Transform> Ports => _ports;
        public WalkableSurfaceType Type => _type;
        public bool IsWalkable => _isWalkable;
    }

    /// <summary>ステージ内でブロックが移動・回転しても変わらない面の識別子です。</summary>
    public readonly struct SurfaceId : IEquatable<SurfaceId>
    {
        public int BlockId { get; }
        public int LocalIndex { get; }

        internal SurfaceId(int blockId, int localIndex)
        {
            BlockId = blockId;
            LocalIndex = localIndex;
        }

        public bool Equals(SurfaceId other) => BlockId == other.BlockId && LocalIndex == other.LocalIndex;
        public override bool Equals(object other) => other is SurfaceId id && Equals(id);
        public override int GetHashCode() => HashCode.Combine(BlockId, LocalIndex);
        public override string ToString() => $"{BlockId}/{LocalIndex}";
    }

    /// <summary>確定姿勢における歩行面です。描画や移動先には Anchor を使います。</summary>
    public sealed class WalkableSurface
    {
        public SurfaceId Id { get; }
        public BlockAuthoring Block { get; }
        public Transform Anchor { get; }
        public Collider Collider { get; }
        public Vector3Int Normal { get; }
        public WalkableSurfaceType Type { get; }
        public bool IsAvailable => Block != null && Block.isActiveAndEnabled && Anchor != null &&
                                   Collider != null && Collider.enabled && Collider.gameObject.activeInHierarchy;

        internal WalkableSurface(SurfaceId id, BlockAuthoring block, Transform anchor, Collider collider,
            Vector3Int normal, WalkableSurfaceType type)
        {
            Id = id;
            Block = block;
            Anchor = anchor;
            Collider = collider;
            Normal = normal;
            Type = type;
        }
    }
}

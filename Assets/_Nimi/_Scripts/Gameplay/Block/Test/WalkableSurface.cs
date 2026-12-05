using System;
using System.Collections.Generic;
using UnityEngine;

namespace AT.Block
{
    /// <summary>普通の面、階段の端、曲面の端など、歩行面の種類を表します。</summary>
    public enum WalkableSurfaceType
    {
        Normal,
        Stair,
        InnerCurve,
        OuterCurve
    }

    /// <summary>Inspector で立つ場所1面を設定します。例えば階段の下と上は、それぞれ別の面として登録します。</summary>
    [Serializable]
    public sealed class WalkableSurfaceAuthoring
    {
        [SerializeField] private Transform _anchor;
        [SerializeField] private Collider _collider;
        [SerializeField] private Transform[] _ports;
        [SerializeField] private WalkableSurfaceType _type;
        [SerializeField] private bool _isWalkable = true;

        /// <summary>プレイヤーの足元を置く基準です。Anchor のローカル上方向を、この面の向きとして使います。</summary>
        public Transform Anchor => _anchor;

        /// <summary>この面をクリックしたときに当たる形状です。</summary>
        public Collider Collider => _collider;

        /// <summary>隣のブロックへ出入りさせたい縁に置く接続点です。</summary>
        public IReadOnlyList<Transform> Ports => _ports;
        public WalkableSurfaceType Type => _type;

        /// <summary>オフなら、この設定から歩行面を作る処理を飛ばします。</summary>
        public bool IsWalkable => _isWalkable;
    }

    /// <summary>ブロック番号と、その中の面番号の組です。動いた後も同じ番号で同じ面を探せます。</summary>
    public readonly struct SurfaceId : IEquatable<SurfaceId>
    {
        public int BlockId { get; }
        /// <summary>Inspector の Surfaces で設定した順番です。通常ブロックの面は0です。</summary>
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

    /// <summary>ステージが今のブロック配置から作った歩行面の情報です。移動先の基準点には Anchor を使います。</summary>
    public sealed class WalkableSurface
    {
        public SurfaceId Id { get; }
        public BlockAuthoring Block { get; }
        public Transform Anchor { get; }
        public Collider Collider { get; }
        /// <summary>面からプレイヤーの頭へ向かう方向です。床は上、壁は壁の外側、天井は下になります。</summary>
        public Vector3Int Normal { get; }
        public WalkableSurfaceType Type { get; }

        /// <summary>面の目印があり、ブロックと衝突判定が有効なら、この面を利用できます。</summary>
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

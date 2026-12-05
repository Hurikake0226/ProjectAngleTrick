using System;


namespace AT.Block.New
{
    /// <summary>ステージ内でブロックが移動・回転しても変わらない面の識別子です。</summary>
    public readonly struct SurfaceId : IEquatable<SurfaceId>
    {
        /// <summary>
        /// ブロック番号
        /// </summary>
        public int BlockId { get; }
        public int LocalIndex { get; }


        public bool Equals(SurfaceId other) => BlockId == other.BlockId && LocalIndex == other.LocalIndex;
        public override bool Equals(object other) => other is SurfaceId id && Equals(id);
        public override int GetHashCode() => HashCode.Combine(BlockId, LocalIndex);


        internal SurfaceId(int blockId, int localIndex)
        {
            BlockId = blockId;
            LocalIndex = localIndex;
        }
    }
}

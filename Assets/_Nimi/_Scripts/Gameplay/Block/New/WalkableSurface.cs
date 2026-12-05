using System;

using UnityEngine;

namespace AT.Block.New
{
    /// <summary> 歩行面の種類 </summary>
    public enum WalkableSurfaceType
    {
        /// <summary> 通常 </summary>
        Normal,

        /// <summary> 階段 </summary>
        Stair,

        /// <summary> 曲面（内側）</summary>
        InnerCurve,

        /// <summary> 曲面（外側）</summary>
        OuterCurve
    }

    /// <summary>
    /// 歩行面を表すクラス
    /// </summary>
    public class WalkableSurface
    {
        public SurfaceId Id { get; }
        public BlockAuthoring Block { get; }
        public Transform Anchor { get; }


        public Vector3Int Normal { get; }
        public WalkableSurfaceType Type { get; }
        public bool IsAvailable => Block != null && Block.isActiveAndEnabled && Anchor != null;


        internal WalkableSurface(SurfaceId id, BlockAuthoring block, Transform anchor,
            Vector3Int normal, WalkableSurfaceType type)
        {
            Id = id;
            Block = block;
            Anchor = anchor;
            Normal = normal;
            Type = type;
        }
    }
}

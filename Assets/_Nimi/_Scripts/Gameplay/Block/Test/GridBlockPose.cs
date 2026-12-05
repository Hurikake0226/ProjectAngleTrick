using AT.Camera.Core;
using UnityEngine;

namespace AT.Block
{
    /// <summary>ステージが確定したブロックの位置と向きです。ブロックが埋めるマスを計算する基準になります。</summary>
    public readonly struct GridBlockPose
    {
        /// <summary>ステージ共通の原点から数えた Pivot の位置です。数値の1が半マスです。</summary>
        public Vector3Int HalfGridPivot { get; }

        /// <summary>ブロックの右・上・前が、ステージのどの軸を向いているかです。</summary>
        public CameraViewKey Basis { get; }

        internal GridBlockPose(Vector3Int halfGridPivot, CameraViewKey basis)
        {
            HalfGridPivot = halfGridPivot;
            Basis = basis;
        }
    }
}

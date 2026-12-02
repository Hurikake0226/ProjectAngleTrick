using AT.Camera.Core;
using UnityEngine;

namespace AT.Block
{
    /// <summary>確定済みのブロック位置と直交姿勢です。位置の1単位は半マスです。</summary>
    public readonly struct GridBlockPose
    {
        public Vector3Int HalfGridPivot { get; }
        public CameraViewKey Basis { get; }

        internal GridBlockPose(Vector3Int halfGridPivot, CameraViewKey basis)
        {
            HalfGridPivot = halfGridPivot;
            Basis = basis;
        }
    }
}

using UnityEngine;

namespace AT.Block.New
{
    /// <summary>
    /// ステージ初期化時に読み込む。
    /// カメラ1方向分の接続データ
    /// </summary>
    public class BlockConnectionGraph
    {
        /// <summary>
        /// 接続点の所属ブロック、表示用 Transform、判定に使った座標を保持します。
        /// </summary>
        public readonly struct Marker
        {
            public WalkableSurface Surface { get; }
            public BlockAuthoring Block => Surface.Block;
            public Transform Transform { get; }
            internal int PortIndex { get; }
            /// <summary>ステージの共通原点から数えた座標です。整数の1が半マスを表します。</summary>
            public Vector3Int HalfGridPosition { get; }

            internal Marker(WalkableSurface surface, Transform transform, Vector3Int halfGridPosition, int portIndex)
            {
                Surface = surface;
                Transform = transform;
                HalfGridPosition = halfGridPosition;
                PortIndex = portIndex;
            }
        }


        /// <summary>同じ位置に投影された、異なるブロックのマーカー1組です。</summary>
        public readonly struct Connection
        {
            public Marker First { get; }
            public Marker Second { get; }
            /// <summary>3D 座標も同じなら通常接続です。投影位置だけが同じ場合は錯視接続です。</summary>
            public bool IsPhysical => First.HalfGridPosition == Second.HalfGridPosition;

            internal Connection(Marker first, Marker second)
            {
                First = first;
                Second = second;
            }
        }
    }
}

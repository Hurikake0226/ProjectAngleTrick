using System.Collections.Generic;

using UnityEngine;

namespace AT.Block
{
    /// <summary>
    /// ブロック1個の設定です。Inspector で、立つ場所と、隣のブロックへ渡る場所を指定します。
    /// ステージ開始時に BlockConnectionStage がこの設定を読み、実際の接続を調べます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlockAuthoring : MonoBehaviour
    {
        [SerializeField] private Transform _pivot;
        [SerializeField] private Transform[] _edgeMarkers;
        [SerializeField] private BoxCollider _selectionCollider;
        [SerializeField, Tooltip("空の場合は従来の Pivot・辺マーカー・Collider を1つの歩行面として使います。")]
        private WalkableSurfaceAuthoring[] _surfaces;
        [SerializeField] private SurfacePassageAuthoring[] _passages;
        [SerializeField, Tooltip("Pivot を基準にした占有セル範囲。通常ブロックのセル中心は Pivot の半マス下です。")]
        private BoundsInt _occupiedCells = new BoundsInt(0, 0, 0, 1, 1, 1);

        /// <summary>ブロックをマス目に置くときの基準点です。通常ブロックでは、プレイヤーが立つ場所にもなります。</summary>
        public Transform Pivot => _pivot;

        /// <summary>
        /// 通常ブロックの縁に置く目印です。右のブロックへ渡るなら、自分の右端と相手の左端の目印を比べます。
        /// 目印はブロックの子に置き、ステージのマス目に対して半マス刻みの位置に揃えます。
        /// </summary>
        public IReadOnlyList<Transform> EdgeMarkers => _edgeMarkers;

        /// <summary>このブロックが埋めるマスの範囲です。移動や回転で他のブロックと重なるか調べるときに使います。</summary>
        public BoundsInt OccupiedCells => _occupiedCells;

        /// <summary>通常ブロックをクリックしたときに当たる Collider です。</summary>
        internal Collider SelectionCollider => _selectionCollider;

        /// <summary>階段の上下など、個別に設定した歩行面です。空なら Pivot と EdgeMarkers から1面を作ります。</summary>
        internal IReadOnlyList<WalkableSurfaceAuthoring> Surfaces => _surfaces;

        /// <summary>階段の下から上へ進むなど、同じブロックの中で面を渡るための設定です。</summary>
        internal IReadOnlyList<SurfacePassageAuthoring> Passages => _passages;
    }
}

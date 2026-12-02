using System.Collections.Generic;

using UnityEngine;

namespace AT.Block
{
    /// <summary>
    /// Prefab 上で、ブロックの基準位置、接続点、クリック判定に使う Collider を指定します。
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

        /// <summary>グリッド上でのブロックの配置基準です。</summary>
        public Transform Pivot => _pivot;

        /// <summary>
        /// 接続させたい辺に置く Transform です。Pivot の子に配置し、座標を半マス単位で揃えます。
        /// </summary>
        public IReadOnlyList<Transform> EdgeMarkers => _edgeMarkers;

        public BoundsInt OccupiedCells => _occupiedCells;
        internal Collider SelectionCollider => _selectionCollider;
        internal IReadOnlyList<WalkableSurfaceAuthoring> Surfaces => _surfaces;
        internal IReadOnlyList<SurfacePassageAuthoring> Passages => _passages;
    }
}

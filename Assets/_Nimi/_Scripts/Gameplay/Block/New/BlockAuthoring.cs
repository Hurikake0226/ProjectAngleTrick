using UnityEngine;
using System.Collections.Generic;


namespace AT.Block
{
    /// <summary>
    /// ブロックの基準位置、接続点を指定します。
    /// </summary>
    [DisallowMultipleComponent]
    public class BlockAuthoring : MonoBehaviour
    {
        [SerializeField] private Transform _pivot;        // ブロックの基準位置 (プレイヤーが停止する場所)
        [SerializeField] private Transform[] _edgeMarkers;  // 接続させたい辺に置く Transform (Pivot の子に配置し、座標を半マス単位で揃える)


        /// <summary>
        /// ブロックの基準位置 (プレイヤーが停止する場所)
        /// </summary>
        public Transform Pivot => _pivot;

        /// <summary>
        /// 接続させたい辺に置く Transform です。Pivot の子に配置し、座標を半マス単位で揃えます。
        /// </summary>
        public IReadOnlyList<Transform> EdgeMarkers => _edgeMarkers;
    }
}

using UnityEngine;
using System.Collections.Generic;

using Alchemy.Inspector;


namespace AT.Block.New
{
    /// <summary>
    /// ブロックの基準位置、接続点を指定します。
    /// </summary>
    [DisallowMultipleComponent]
    public class BlockAuthoring : MonoBehaviour
    {
        [Title("Settings")]
        [SerializeField] private Transform _pivot;          // ブロックの基準位置 (プレイヤーが停止する場所)
        [SerializeField] private Transform[] _edgeMarkers;  // 接続させたい辺に置く Transform (Pivot の子に配置し、座標を半マス単位で揃える)




        /// <summary>
        /// ブロックの基準位置 (プレイヤーが停止する場所)
        /// </summary>
        public Transform Pivot => _pivot;


        /// <summary>
        /// 接続させたい辺に置く Transform です。Pivot の子に配置し、座標を半マス単位で揃えます。
        /// </summary>
        public IReadOnlyList<Transform> EdgeMarkers => _edgeMarkers;


        /// <summary>
        /// ブロックがアクティブかどうかを示します。
        /// アクティブなブロックは、プレイヤーが接続点を通じて移動できる対象になります。
        /// </summary>
        [Title("Debug")]
        [ShowInInspector, ReadOnly] public bool IsActived { get; private set; }



        /// <summary>
        /// ブロックのアクティブ状態を設定します。
        /// アクティブなブロックは、プレイヤーが接続点を通じて移動できる対象になります。
        /// </summary>
        /// <param name="isActive">アクティブな状態</param>
        public void SetActive(bool isActive)
        {
            IsActived = isActive;
        }


        // Gizmos を使って Pivot と EdgeMarkers の位置を可視化する
        private void OnDrawGizmosSelected()
        {
            // Pibvt の位置を黄色の球で描画する
            if (_pivot != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawSphere(_pivot.position, 0.1f);
            }

            // EdgeMarkers の位置を灰色の球で描画する
            if (_edgeMarkers != null)
            {
                Gizmos.color = Color.gray;
                foreach (Transform marker in _edgeMarkers)
                {
                    if (marker != null)
                    {
                        Gizmos.DrawSphere(marker.position, 0.05f);
                    }
                }
            }
        }
    }
}

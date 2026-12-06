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
        [SerializeField] private BoundsInt _occupiedCells = new BoundsInt(0, 0, 0, 1, 1, 1);  // ブロックが占有するマスの範囲 (Pivot を基準にした占有セル範囲。通常ブロックのセル中心は Pivot の半マス下です。)




        /// <summary>
        /// ブロックの基準位置 (プレイヤーが停止する場所)
        /// </summary>
        public Transform Pivot => _pivot;


        /// <summary>
        /// 接続させたい辺に置く Transform です。Pivot の子に配置し、座標を半マス単位で揃えます。
        /// </summary>
        public IReadOnlyList<Transform> EdgeMarkers => _edgeMarkers;


        /// <summary>
        /// ピボットを基準にした占有セル範囲です。通常ブロックのセル中心は Pivot の半マス下です。
        /// </summary>
        public BoundsInt OccupiedCells => _occupiedCells;



        [Title("Debug")]
        /// <summary>
        /// ブロックのID。
        /// </summary>
        [ShowInInspector, ReadOnly] public int Id { get; internal set; } 


        /// <summary>
        /// ブロックがアクティブかどうかを示します。
        /// アクティブなブロックは、プレイヤーが接続点を通じて移動できる対象になります。
        /// </summary>
        [ShowInInspector, ReadOnly] public bool IsActived { get; private set; }




        /// <summary>
        /// IDを設定します。
        /// </summary>
        /// <param name="id"></param>
        public void SetId(int id)
        {
            Id = id;
        }

        /// <summary>
        /// ブロックのアクティブ状態を設定します。
        /// アクティブなブロックは、プレイヤーが接続点を通じて移動できる対象になります。
        /// </summary>
        /// <param name="isActive">アクティブな状態</param>
        public void SetActive(bool isActive)
        {
            IsActived = isActive;
        }


        private void OnDrawGizmosSelected()
        {
            // Pivot の位置を黄色の線で描画する
            if (_pivot != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawSphere(_pivot.position, 0.1f);
            }

            // EdgeMarkers の位置をシアン色の線で描画する
            if (_edgeMarkers != null)
            {
                Gizmos.color = Color.cyan;
                foreach (Transform marker in _edgeMarkers)
                {
                    if (marker != null)
                    {
                        Gizmos.DrawWireCube(marker.position, Vector3.one * 0.05f);
                    }
                }
            }

            // OccupiedCells の範囲を青色の線で描画する
            if (_pivot != null)
            {
                Matrix4x4 previousMatrix = Gizmos.matrix;

                // Pivot の位置と回転を基準にする
                Gizmos.matrix = Matrix4x4.TRS(
                    _pivot.position,
                    _pivot.rotation,
                    Vector3.one
                );

                Gizmos.color = Color.blue;

                Vector3 size = _occupiedCells.size;

                // ローカル座標の下方向に占有範囲を拡張する
                Vector3 center = Vector3.down * (size.y * 0.5f);

                Gizmos.DrawWireCube(center, size);

                // 描画行列を元に戻す
                Gizmos.matrix = previousMatrix;
            }
        }
    }
}

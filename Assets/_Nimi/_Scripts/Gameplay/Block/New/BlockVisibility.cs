using System.Collections.Generic;
using System.Linq;

using UnityEngine;

using UnityCamera = UnityEngine.Camera;

using VContainer;

using AT.Camera.Core;

namespace AT.Block.New
{
    /// <summary>
    /// ブロックの Pivot や任意の位置が、ブロックの Occupied Cells に隠れているかを調べます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlockVisibility : MonoBehaviour
    {
        // 箱の境界にかすっただけの視線を、遮蔽と判定しないための余裕です。
        private const float BoundaryTolerance = 0.0001f;

        // Inspectorのメニューで遮蔽を確認するプレイ用ブロックです。
        [SerializeField] private BlockAuthoring _debugBlock;

        // 遮蔽物を、ステージに登録されたプレイ用ブロックから選びます。
        private BlockConnectionStage _stage;

        // Gameビューを描くカメラと、視点が確定しているかを参照します。
        private ICameraDirectionService _cameraDirectionService;

        /// <summary>
        /// ステージから登録ブロックを、カメラサービスから描画カメラを受け取ります。
        /// </summary>
        [Inject]
        private void Construct(BlockConnectionStage stage, ICameraDirectionService cameraDirectionService)
        {
            _stage = stage;
            _cameraDirectionService = cameraDirectionService;
        }

        /// <summary>
        /// カメラと対象の Pivot の間にある、一番手前の遮蔽ブロックを返します。
        /// 遮蔽するブロックがなければ null を返します。
        /// </summary>
        public static BlockAuthoring FindBlocker(
            UnityCamera camera, BlockAuthoring target, IReadOnlyList<BlockAuthoring> blocks)
        {
            if (camera == null || target == null || target.Pivot == null)
            {
                return null;
            }

            return FindBlockerAlongRay(camera, target.Pivot.position, blocks, target);
        }

        /// <summary>カメラから指定したワールド位置までの間にある、最も手前のブロックを返します。</summary>
        public static BlockAuthoring FindBlockerAt(
            UnityCamera camera, Vector3 targetPosition, IReadOnlyList<BlockAuthoring> blocks)
        {
            return camera == null ? null : FindBlockerAlongRay(camera, targetPosition, blocks, ignoredBlock: null);
        }

        /// <summary>視線を各ブロックの座標系で調べ、対象位置までに当たる箱を探します。</summary>
        private static BlockAuthoring FindBlockerAlongRay(
            UnityCamera camera, Vector3 targetPosition, IReadOnlyList<BlockAuthoring> blocks,
            BlockAuthoring ignoredBlock)
        {
            Ray ray = camera.ScreenPointToRay(camera.WorldToScreenPoint(targetPosition));
            float targetDistance = Vector3.Dot(targetPosition - ray.origin, ray.direction);
            return FindBlockerAlongRay(ray, targetDistance, blocks, ignoredBlock);
        }

        /// <summary>指定距離より手前にある遮蔽物を調べます。選択したブロック自身は除外できます。</summary>
        public static BlockAuthoring FindBlockerAlongRay(
            Ray ray, float targetDistance, IReadOnlyList<BlockAuthoring> blocks, BlockAuthoring ignoredBlock)
        {
            float nearestDistance = targetDistance - BoundaryTolerance;
            if (nearestDistance <= 0f)
            {
                return null;
            }

            BlockAuthoring nearestBlock = null;

            foreach (BlockAuthoring block in blocks)
            {
                if (block == null || block == ignoredBlock || !block.isActiveAndEnabled || block.Pivot == null)
                {
                    continue;
                }

                Transform pivot = block.Pivot;
                Vector3 size = block.OccupiedCells.size;
                Vector3 insetSize = size - 2f * BoundaryTolerance * Vector3.one;
                if (insetSize.x <= 0f || insetSize.y <= 0f || insetSize.z <= 0f)
                {
                    continue;
                }

                // 既存の青いGizmoと同じように、Pivot から下へ箱を作ります。
                var bounds = new Bounds(Vector3.down * (size.y * 0.5f), insetSize);

                // 箱の軸に座標を揃えると、回転したブロックも同じ方法で調べられます。
                Quaternion worldToPivot = Quaternion.Inverse(pivot.rotation);
                var localRay = new Ray(worldToPivot * (ray.origin - pivot.position),
                    worldToPivot * ray.direction);

                if (bounds.Contains(localRay.origin))
                {
                    return block;
                }

                if (bounds.IntersectRay(localRay, out float distance) && distance < nearestDistance)
                {
                    nearestBlock = block;
                    nearestDistance = distance;
                }
            }

            return nearestBlock;
        }

        /// <summary>
        /// 確定視点で指定ブロックを調べ、遮蔽物があれば名前を表示します。
        /// </summary>
        [ContextMenu("Pivotの遮蔽を確認")]
        private void LogVisibility()
        {
            if (!Application.isPlaying || _stage == null || _cameraDirectionService == null ||
                _cameraDirectionService.IsRotating || _cameraDirectionService.MainCamera == null)
            {
                Debug.LogWarning("依存関係が設定された状態で再生し、カメラの回転完了後に実行してください。", this);
                return;
            }

            IReadOnlyList<BlockAuthoring> blocks = _stage.Blocks;
            if (_debugBlock == null || !blocks.Contains(_debugBlock))
            {
                Debug.LogWarning("Debug Block にステージへ登録済みのブロックを指定してください。", this);
                return;
            }

            BlockAuthoring blocker = FindBlocker(_cameraDirectionService.MainCamera, _debugBlock, blocks);

            if (blocker != null)
            {
                Debug.Log($"{_debugBlock.name} の Pivot は {blocker.name} に隠れています。", blocker);
            }
            else
            {
                Debug.Log($"{_debugBlock.name} の Pivot の遮蔽物はありません。", _debugBlock);
            }
        }
    }
}

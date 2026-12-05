using UnityEngine;
using UnityCamera = UnityEngine.Camera;
using AT.Camera.Core;

namespace AT.Block
{
    public sealed partial class BlockConnectionStage
    {
        /// <summary>画面上の座標から、その位置で選択できるブロックを調べます。</summary>
        /// <param name="screenPosition">画面左下を原点とするピクセル座標です。</param>
        /// <param name="block">選択できるブロックです。選択不可の場合は null です。</param>
        /// <returns>レイが最初に当たった面が、登録済みブロックの歩行面なら true です。</returns>
        public bool TryPick(Vector2 screenPosition, out BlockAuthoring block)
        {
            return TryPick(screenPosition, out block, out _);
        }

        /// <summary>クリック対象を記録し、選択したブロックと歩行面上の正確な位置を返します。</summary>
        public bool TrySelect(Vector2 screenPosition, out BlockAuthoring block, out Vector3 position)
        {
            bool found = TryPick(screenPosition, out block, out position);
            SetSelection(block);
            return found;
        }

        /// <summary>クリック位置で選べる面と、そのワールド座標を調べます。</summary>
        public bool TryPick(Vector2 screenPosition, out BlockAuthoring block, out Vector3 position)
        {
            bool picked = TryPickSurface(screenPosition, out WalkableSurface surface, out position);
            block = surface?.Block;
            return picked;
        }

        /// <summary>クリックした面を移動先として返し、そのブロックを選択中として記録します。</summary>
        public bool TrySelectSurface(Vector2 screenPosition, out WalkableSurface surface)
        {
            bool found = TryPickSurface(screenPosition, out surface, out _);
            SetSelection(surface?.Block);
            return found;
        }

        /// <summary>
        /// クリックしたブロックを移動先として返します。階段の踏面や曲面の途中を押したときは、
        /// ブロックを返し、どの面まで歩けるかは接続データを使って経路探索で調べます。
        /// </summary>
        public bool TrySelectMovementTarget(Vector2 screenPosition, out BlockAuthoring block, out WalkableSurface surface)
        {
            block = null;
            surface = null;
            if (TryGetClickHit(screenPosition, out RaycastHit hit))
            {
                surface = _registry.GetWalkableSurface(hit);
                block = surface?.Block;
                if (block == null &&
                    hit.collider.GetComponentInParent<BlockAuthoring>() is BlockAuthoring owner &&
                    _registry.HasAvailableSpecialSurface(owner))
                {
                    block = owner;
                }
            }

            SetSelection(block);
            return block != null;
        }

        /// <summary>画面の指定位置に見えている歩行面と、そこに当たったワールド座標を調べます。</summary>
        public bool TryPickSurface(Vector2 screenPosition, out WalkableSurface surface, out Vector3 position)
        {
            surface = null;
            position = default;
            if (!TryGetClickHit(screenPosition, out RaycastHit hit))
            {
                return false;
            }

            surface = _registry.GetWalkableSurface(hit);
            if (surface == null)
            {
                return false;
            }

            position = hit.point;
            return true;
        }

        private bool TryGetClickHit(Vector2 screenPosition, out RaycastHit hit)
        {
            hit = default;
            if (IsUpdating || IsPreviewing || !TryGetView(out UnityCamera camera, out bool isRotating) || isRotating ||
                !camera.pixelRect.Contains(screenPosition))
            {
                return false;
            }

            // 一番手前の Collider だけを調べます。手前の側面や地形も奥の面へのクリックを遮ります。
            // クリックの遮蔽は接続グラフと独立しているため、奥に隠れたブロックの接続も保持されます。
            Ray ray = camera.ScreenPointToRay(screenPosition);
            return TryGetFirstHit(ray, camera.farClipPlane - camera.nearClipPlane, camera.cullingMask, out hit);
        }

        /// <summary>平行投影カメラの視線方向に、指定位置の後ろにある最初の歩行面を探します。</summary>
        public bool TryProjectOntoWalkableFace(Vector3 worldPosition, out RaycastHit hit)
        {
            hit = default;
            if (!TryGetView(out UnityCamera camera, out _) || !camera.orthographic)
            {
                return false;
            }

            Vector3 forward = camera.transform.forward;
            float depth = Vector3.Dot(worldPosition - camera.transform.position, forward);
            if (depth < camera.nearClipPlane || depth >= camera.farClipPlane)
            {
                return false;
            }

            // 基準点が面と同じ位置でも拾えるように、レイをわずかにカメラ側から開始します。
            float offset = Mathf.Min(0.001f, depth - camera.nearClipPlane);
            Ray ray = new Ray(worldPosition - forward * offset, forward);
            return TryGetWalkableHit(ray, camera.farClipPlane - depth + offset, camera.cullingMask, out _, out hit);
        }

        // 視線を飛ばし、一番手前で何に当たったかを調べます。天井や側面の判別には当たった面の向きも使います。
        private bool TryGetWalkableHit(Ray ray, float maxDistance, int cullingMask, out WalkableSurface surface, out RaycastHit hit)
        {
            surface = TryGetFirstHit(ray, maxDistance, cullingMask, out hit) ? _registry.GetWalkableSurface(hit) : null;
            return surface != null;
        }

        private static bool TryGetFirstHit(Ray ray, float maxDistance, int cullingMask, out RaycastHit hit)
        {
            return Physics.Raycast(ray, out hit, maxDistance, Physics.DefaultRaycastLayers & cullingMask, QueryTriggerInteraction.Ignore);
        }

        private void OnDirectionChangeStarted(CameraDirection _)
        {
            // 視点が変わると同じ画面位置でも別の面が見えるため、前の視点での選択を解除します。
            SetSelection(null);
        }

        private void SetSelection(BlockAuthoring block)
        {
            if (SelectedBlock == block)
            {
                return;
            }

            SelectedBlock = block;
            SelectionChanged?.Invoke(block);
        }
    }
}

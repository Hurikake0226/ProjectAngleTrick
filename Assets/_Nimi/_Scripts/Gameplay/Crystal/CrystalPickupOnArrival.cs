using UnityEngine;

using UnityCamera = UnityEngine.Camera;

using AT.Block.New;
using AT.Player.New;

namespace AT.Crystal.New
{
    /// <summary>Player が床に到着したとき、このクリスタルを取得できるか判定します。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CrystalCollectible))]
    public sealed class CrystalPickupOnArrival : MonoBehaviour
    {
        // 同じ奥行きの点を、座標計算の誤差で手前と判定しないための余裕です。
        private const float DepthTolerance = 0.0001f;

        // 到着を通知するシーン内の Player です。
        [SerializeField] private PlayerNormalMove _player;

        // クリスタルを遮る可能性があるブロックの一覧を取得します。
        [SerializeField] private BlockConnectionStage _stage;

        // 重なりと奥行きを、Game ビューを描くカメラで調べます。
        [SerializeField] private UnityCamera _camera;

        // カメラの横・縦方向で許容する距離です。単位はワールド座標です。
        [SerializeField, Min(0f)] private float _pickupRadius = 0.2f;

        // Prefab にある取得済み状態と演出を使います。
        private CrystalCollectible _crystal;

        /// <summary>同じオブジェクトのクリスタルを取得処理に使います。</summary>
        private void Awake()
        {
            _crystal = GetComponent<CrystalCollectible>();
        }

        /// <summary>クリスタルが有効な間だけ、Player の到着通知を受け取ります。</summary>
        private void OnEnable()
        {
            if (_player == null || _stage == null || _camera == null)
            {
                Debug.LogWarning("Crystal Pickup On Arrival の Player、Stage、Camera を設定してください。", this);
                return;
            }

            _player.BlockArrived += OnBlockArrived;
        }

        /// <summary>取得などで無効になったとき、到着通知の購読を解除します。</summary>
        private void OnDisable()
        {
            if (_player != null)
            {
                _player.BlockArrived -= OnBlockArrived;
            }
        }

        /// <summary>画面の重なり、前後関係、遮蔽を確認し、条件が揃ったときに取得します。</summary>
        private void OnBlockArrived(BlockAuthoring block)
        {
            if (_camera == null || _stage == null || !_camera.orthographic ||
                !_crystal.isActiveAndEnabled || _crystal.IsCollected)
            {
                return;
            }

            Vector3 footPosition = block.Pivot.position;
            Vector3 crystalPosition = _crystal.AnchorPosition;
            Vector3 footView = _camera.WorldToViewportPoint(footPosition);
            Vector3 crystalView = _camera.WorldToViewportPoint(crystalPosition);

            // z が小さいほどカメラに近いので、Player が手前の床にいる場合は取得を止めます。
            if (!IsInCameraView(footView) || !IsInCameraView(crystalView) ||
                footView.z < crystalView.z - DepthTolerance)
            {
                return;
            }

            // 画面上の横・縦の差をワールド距離で測り、ズームが変わっても同じ距離を許容します。
            Vector3 offset = footPosition - crystalPosition;
            float horizontal = Vector3.Dot(offset, _camera.transform.right);
            float vertical = Vector3.Dot(offset, _camera.transform.up);
            if (horizontal * horizontal + vertical * vertical > _pickupRadius * _pickupRadius)
            {
                return;
            }

            // クリスタルの基準点へ向かう視線に、手前のブロックがあれば取得を止めます。
            if (BlockVisibility.FindBlockerAt(_camera, crystalPosition, _stage.Blocks) != null)
            {
                return;
            }

            if (_crystal.TryCollect())
            {
                Debug.Log($"{_crystal.name} を取得しました。", this);
            }
        }

        /// <summary>カメラの描画範囲内にある基準点だけを取得対象にします。</summary>
        private bool IsInCameraView(Vector3 point)
        {
            return point.x >= 0f && point.x <= 1f && point.y >= 0f && point.y <= 1f &&
                point.z >= _camera.nearClipPlane && point.z <= _camera.farClipPlane;
        }
    }
}

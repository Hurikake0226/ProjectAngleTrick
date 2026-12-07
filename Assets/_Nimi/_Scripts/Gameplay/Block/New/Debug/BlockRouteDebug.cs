using System.Collections.Generic;
using System.Linq;
using System.Text;

using UnityEngine;
using UnityEngine.InputSystem;

using UnityCamera = UnityEngine.Camera;

using VContainer;

using AT.Camera.Core;
using AT.Gameplay.Input;

namespace AT.Block.New
{
    /// <summary>
    /// 左クリックで床を選び、指定した出発ブロックからの経路をConsoleに表示します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlockRouteDebug : MonoBehaviour
    {
        // プレイヤーが現在立っているブロックの代わりに指定します。
        [SerializeField] private BlockAuthoring _startBlock;

        // Inspectorのメニューで経路を確認するときに使う目的地です。
        [SerializeField] private BlockAuthoring _goalBlock;

        // 反射用ブロックや装飾を除いた、ステージの登録一覧を参照します。
        private BlockConnectionStage _stage;

        // 描画カメラと、回転中かどうかを取得します。
        private ICameraDirectionService _cameraDirectionService;

        // ステージが確定した現在の接続で経路を判定します。
        private BlockRouteFinder _routeFinder;

        // 共通の Player/Move アクションから左クリックを受け取ります。
        private GameplayInput _input;

        /// <summary>
        /// 選択と探索に使うステージ、描画カメラ、接続サービスを受け取ります。
        /// </summary>
        [Inject]
        private void Construct(
            BlockConnectionStage stage,
            BlockConnectionService connectionService,
            ICameraDirectionService cameraDirectionService)
        {
            _stage = stage;
            _cameraDirectionService = cameraDirectionService;
            _routeFinder = new BlockRouteFinder(connectionService);
        }

        /// <summary>
        /// このコンポーネントの有効期間に合わせて操作を購読できるよう、入力を作ります。
        /// </summary>
        private void Awake()
        {
            _input = new GameplayInput();
        }

        /// <summary>
        /// コンポーネントが有効な間、左クリックを受け取ります。
        /// </summary>
        private void OnEnable()
        {
            _input.Player.Move.performed += OnMovePerformed;
            _input.Player.Enable();
        }

        /// <summary>
        /// クリックの購読を解除し、再有効化で同じ処理が重複しないようにします。
        /// </summary>
        private void OnDisable()
        {
            _input.Player.Move.performed -= OnMovePerformed;
            _input.Player.Disable();
        }

        /// <summary>
        /// このコンポーネントが作った入力アセットを破棄します。
        /// </summary>
        private void OnDestroy()
        {
            _input.Dispose();
        }

        /// <summary>
        /// 左クリックの位置からレイを作り、カメラが確定しているときに目的地を選びます。
        /// </summary>
        private void OnMovePerformed(InputAction.CallbackContext context)
        {
            if (_stage == null || _routeFinder == null || _cameraDirectionService == null ||
                _cameraDirectionService.IsRotating || context.control.device is not Mouse mouse)
            {
                return;
            }

            UnityCamera camera = _cameraDirectionService.MainCamera;
            if (camera == null)
            {
                return;
            }

            Vector2 position = mouse.position.ReadValue();
            if (!camera.pixelRect.Contains(position))
            {
                return;
            }

            Ray ray = camera.ScreenPointToRay(position);
            IReadOnlyList<BlockAuthoring> blocks = _stage.Blocks;
            BlockAuthoring goalBlock = PickFloor(blocks, ray, camera.farClipPlane);

            if (goalBlock != null)
            {
                LogRouteTo(goalBlock, blocks);
            }
        }

        /// <summary>
        /// 登録済みブロックの床Colliderを調べ、レイが当たった一番手前の床を返します。
        /// </summary>
        private static BlockAuthoring PickFloor(
            IReadOnlyList<BlockAuthoring> blocks, Ray ray, float maxDistance)
        {
            BlockAuthoring nearestBlock = null;
            float nearestDistance = maxDistance;

            foreach (BlockAuthoring block in blocks)
            {
                if (block == null || !block.isActiveAndEnabled || block.Pivot == null)
                {
                    continue;
                }

                Transform pivot = block.Pivot;
                if (!pivot.gameObject.activeInHierarchy ||
                    !pivot.TryGetComponent(out BoxCollider floorCollider) || !floorCollider.enabled)
                {
                    continue;
                }

                if (!floorCollider.Raycast(ray, out RaycastHit hit, nearestDistance) ||
                    hit.distance >= nearestDistance)
                {
                    continue;
                }

                // 当たった面の法線が Pivot の上方向と揃うのは、箱の床側の面です。
                if (!Mathf.Approximately(Vector3.Dot(hit.normal, pivot.up), 1f))
                {
                    continue;
                }

                nearestBlock = block;
                nearestDistance = hit.distance;
            }

            return nearestBlock;
        }

        /// <summary>
        /// Inspectorのメニューから、指定済みの2ブロック間の経路を確認します。
        /// </summary>
        [ContextMenu("指定したブロックへの経路を確認")]
        private void LogRoute()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Play Modeで経路を確認してください。", this);
                return;
            }

            if (_stage == null || _routeFinder == null)
            {
                Debug.LogWarning("GameplayLifetimeScope の Auto Inject Game Objects にこのオブジェクトを追加してください。", this);
                return;
            }

            LogRouteTo(_goalBlock, _stage.Blocks);
        }

        /// <summary>
        /// クリックまたはInspectorで指定した目的地について、経路を調べて表示します。
        /// </summary>
        private void LogRouteTo(BlockAuthoring goalBlock, IReadOnlyList<BlockAuthoring> blocks)
        {
            if (_startBlock == null || goalBlock == null ||
                !_startBlock.isActiveAndEnabled || !goalBlock.isActiveAndEnabled ||
                !blocks.Contains(_startBlock) || !blocks.Contains(goalBlock))
            {
                Debug.LogWarning("出発地点と目的地に、ステージに登録済みのブロックを指定してください。", this);
                return;
            }

            UnityCamera camera = _cameraDirectionService != null ? _cameraDirectionService.MainCamera : null;
            if (camera == null || _cameraDirectionService.IsRotating)
            {
                Debug.LogWarning("Main Camera を設定し、カメラの回転が完了してから経路を確認してください。", this);
                return;
            }

            // 経路の各区間で進入する先だけを、現在の確定視点で調べます。
            bool CanEnter(BlockAuthoring block) =>
                block.isActiveAndEnabled && block.Pivot != null &&
                BlockVisibility.FindBlocker(camera, block, blocks) == null;

            if (!_routeFinder.TryFindRoute(_startBlock, goalBlock, CanEnter, out var route))
            {
                Debug.Log($"{_startBlock.name} から {goalBlock.name} へ到達できません。", this);
                return;
            }

            var description = new StringBuilder(_startBlock.name);
            foreach (BlockConnectionService.Connection connection in route)
            {
                description.Append(connection.IsOptical ? " ─錯視→ " : " ─通常→ ");
                description.Append(connection.Destination.name);
            }

            Debug.Log($"経路（{route.Count}回） {description}", this);
        }
    }
}

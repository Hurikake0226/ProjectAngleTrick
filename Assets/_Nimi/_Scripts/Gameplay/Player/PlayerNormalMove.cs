using System.Collections;
using System.Collections.Generic;
using System.Linq;

using UnityEngine;
using UnityEngine.InputSystem;

using UnityCamera = UnityEngine.Camera;

using VContainer;

using AT.Block.New;
using AT.Camera.Core;
using AT.Gameplay.Input;

namespace AT.Player.New
{
    /// <summary>
    /// 確定した接続に沿って移動し、各ブロックへの到着時に現在地を更新します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerNormalMove : MonoBehaviour
    {
        // 座標の丸め誤差で、同じ高さのブロックが上り・下りに分類されるのを防ぎます。
        private const float HeightTolerance = 0.0001f;

        // Play開始時にプレイヤーを置くブロックです。
        [SerializeField] private BlockAuthoring _startBlock;

        // Inspectorの確認メニューから移動するときだけ使う目的地です。
        [SerializeField] private BlockAuthoring _testDestination;

        // 1秒に進むワールド距離です。
        [SerializeField, Min(0.01f)] private float _moveSpeed = 0.5f;

        // クリックできる床と、遮蔽を調べる対象の一覧を持つステージです。
        private BlockConnectionStage _stage;

        // 確定視点にある直接の錯視接続を調べます。
        private BlockConnectionService _connectionService;

        // ステージが確定した接続から経路を調べます。
        private BlockRouteFinder _routeFinder;

        // 描画カメラの取得と、移動中の回転ロックに使います。
        private ICameraDirectionService _cameraDirectionService;

        // 既存の Player/Move アクションをこのコンポーネントで受け取ります。
        private GameplayInput _input;

        // コンポーネントが無効になったときに、実行中の移動を止めるために保持します。
        private Coroutine _moveRoutine;

        // 経路全体の移動開始から、最終到着または中断まで保持します。
        private ICameraRotationLock _rotationLock;

        /// <summary>最後に到着したブロックです。区間の途中ではその区間の出発地点を指します。</summary>
        public BlockAuthoring CurrentBlock { get; private set; }

        /// <summary>移動操作の受付を止めているかを示します。</summary>
        public bool IsMoving => _rotationLock != null;

        /// <summary>経路探索とクリック判定に必要な、同じステージの参照を受け取ります。</summary>
        [Inject]
        private void Construct(
            BlockConnectionStage stage,
            BlockConnectionService connectionService,
            ICameraDirectionService cameraDirectionService)
        {
            _stage = stage;
            _connectionService = connectionService;
            _routeFinder = new BlockRouteFinder(connectionService);
            _cameraDirectionService = cameraDirectionService;
        }

        /// <summary>有効期間に合わせて購読できるよう、入力インスタンスを作ります。</summary>
        private void Awake()
        {
            _input = new GameplayInput();
        }

        /// <summary>移動に必要な左クリックのアクションを購読します。</summary>
        private void OnEnable()
        {
            InputAction moveAction = _input.Player.Move;
            moveAction.performed += OnMovePerformed;
            moveAction.Enable();
        }

        /// <summary>開始ブロックの停止位置にプレイヤーを置きます。</summary>
        private void Start()
        {
            if (_stage == null)
            {
                Debug.LogWarning("Player を GameplayLifetimeScope の Auto Inject Game Objects に登録してください。", this);
            }

            if (!HasUsablePivot(_startBlock))
            {
                Debug.LogWarning("Start Block に有効な開始ブロックを設定してください。", this);
                return;
            }

            CurrentBlock = _startBlock;
            transform.position = CurrentBlock.Pivot.position;
        }

        /// <summary>クリックの購読を解除し、移動中なら最後の停止位置に戻します。</summary>
        private void OnDisable()
        {
            InputAction moveAction = _input.Player.Move;
            moveAction.performed -= OnMovePerformed;
            moveAction.Disable();

            if (_moveRoutine != null)
            {
                StopCoroutine(_moveRoutine);
                _moveRoutine = null;

                if (CurrentBlock != null && CurrentBlock.Pivot != null)
                {
                    transform.position = CurrentBlock.Pivot.position;
                }
            }

            ReleaseCameraLock();
        }

        /// <summary>このコンポーネントが作った入力インスタンスを破棄します。</summary>
        private void OnDestroy()
        {
            _input.Dispose();
        }

        /// <summary>左クリックの画面座標から、移動先の候補となる床を探します。</summary>
        private void OnMovePerformed(InputAction.CallbackContext context)
        {
            if (!TryGetMoveCamera(out UnityCamera camera) || context.control.device is not Mouse mouse)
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

            // 平行投影では、画面上の重なりから確定した錯視接続も探索に使います。
            TryStartMove(goalBlock, camera, blocks, includeOptical: camera.orthographic);
        }

        /// <summary>Inspectorの確認メニューから、通常接続だけで移動を試します。</summary>
        [ContextMenu("通常接続の経路を移動")]
        private void MoveTestSegment()
        {
            if (!Application.isPlaying || !TryGetMoveCamera(out UnityCamera camera))
            {
                return;
            }

            if (!TryStartMove(_testDestination, camera, _stage.Blocks, includeOptical: false))
            {
                Debug.LogWarning("Test Destination へ通常接続で移動できません。", this);
            }
        }

        /// <summary>現在地と確認用の目的地をつなぐ、直接の錯視接続を1区間試します。</summary>
        [ContextMenu("錯視接続を1区間移動")]
        private void MoveTestOpticalSegment()
        {
            if (!Application.isPlaying || !TryGetMoveCamera(out UnityCamera camera))
            {
                return;
            }

            BlockAuthoring goalBlock = _testDestination;
            if (!camera.orthographic || !HasUsablePivot(goalBlock) || goalBlock == CurrentBlock)
            {
                Debug.LogWarning("平行投影の視点と、現在地から渡る Test Destination を設定してください。", this);
                return;
            }

            if (!CanEnter(goalBlock, camera, _stage.Blocks))
            {
                Debug.LogWarning($"{goalBlock.name} の Pivot が隠れているため進入できません。", this);
                return;
            }

            // 確定視点の接続一覧から、確認したい相手への錯視接続を直接取得します。
            BlockConnectionService.Connection step = _connectionService.GetConnections(CurrentBlock)
                .FirstOrDefault(connection => connection.IsOptical && connection.Destination == goalBlock);

            if (step.Destination == null || !TryStartRoute(new[] { step }))
            {
                Debug.LogWarning("現在の視点で Test Destination へ錯視接続1区間を開始できません。", this);
                return;
            }

            Debug.Log(
                $"[錯視] {CurrentBlock.name} [{step.FromMarker.name}] → {goalBlock.name} [{step.ToMarker.name}]",
                this);
        }

        /// <summary>移動要求を受け付けられるときだけ、判定に使うカメラを返します。</summary>
        private bool TryGetMoveCamera(out UnityCamera camera)
        {
            camera = null;
            if (!isActiveAndEnabled || IsMoving || CurrentBlock == null || _stage == null ||
                _routeFinder == null || _cameraDirectionService == null || _cameraDirectionService.IsRotating)
            {
                return false;
            }

            camera = _cameraDirectionService.MainCamera;
            return camera != null;
        }

        /// <summary>登録済みブロックの床上面から、クリック位置にある一番手前の床を選びます。</summary>
        private static BlockAuthoring PickFloor(
            IReadOnlyList<BlockAuthoring> blocks, Ray ray, float maxDistance)
        {
            BlockAuthoring nearestBlock = null;
            float nearestDistance = maxDistance;

            foreach (BlockAuthoring block in blocks)
            {
                if (!HasUsablePivot(block))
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

                // Pivotの上方向と面の法線が揃う床上面だけを選択候補にします。
                if (!Mathf.Approximately(Vector3.Dot(hit.normal, pivot.up), 1f))
                {
                    continue;
                }

                nearestBlock = block;
                nearestDistance = hit.distance;
            }

            return nearestBlock;
        }

        /// <summary>指定された接続の種類で最短経路を探し、移動を始めます。</summary>
        private bool TryStartMove(
            BlockAuthoring goalBlock, UnityCamera camera, IReadOnlyList<BlockAuthoring> blocks,
            bool includeOptical)
        {
            if (goalBlock == null || goalBlock == CurrentBlock ||
                !blocks.Contains(CurrentBlock) || !blocks.Contains(goalBlock))
            {
                return false;
            }

            bool CanEnterBlock(BlockAuthoring block) => CanEnter(block, camera, blocks);

            if (!_routeFinder.TryFindRoute(
                    CurrentBlock, goalBlock, CanEnterBlock, out var route, includeOptical))
            {
                return false;
            }

            return TryStartRoute(route);
        }

        /// <summary>必要な接続点が揃った経路を、カメラの回転を止めて実行します。</summary>
        private bool TryStartRoute(IReadOnlyList<BlockConnectionService.Connection> route)
        {
            if (route.Count == 0 || route.Any(step => step.FromMarker == null ||
                    (step.IsOptical && step.ToMarker == null)))
            {
                return false;
            }

            _rotationLock = _cameraDirectionService.TryLockRotation();
            if (_rotationLock == null)
            {
                return false;
            }

            _moveRoutine = StartCoroutine(MoveAlongRoute(route));
            return true;
        }

        /// <summary>経路を先頭からたどり、各区間の終点で現在地を更新します。</summary>
        private IEnumerator MoveAlongRoute(IReadOnlyList<BlockConnectionService.Connection> route)
        {
            float speed = Mathf.Max(0.01f, _moveSpeed);

            foreach (BlockConnectionService.Connection step in route)
            {
                BlockAuthoring destination = step.Destination;
                if (!HasUsablePivot(CurrentBlock) || !HasUsablePivot(destination) || step.FromMarker == null ||
                    (step.IsOptical && step.ToMarker == null))
                {
                    break;
                }

                Vector3 startPosition = transform.position;
                Vector3 firstEnd = step.FromMarker.position;
                Vector3 secondStart = step.IsOptical ? step.ToMarker.position : firstEnd;
                Vector3 destinationPosition = destination.Pivot.position;

                // 元の床上を歩く距離から時間を決め、画面上の歩く速さを保ちます。
                float firstDuration = Vector3.Distance(startPosition, firstEnd) / speed;
                float secondDuration = Vector3.Distance(secondStart, destinationPosition) / speed;

                if (step.IsOptical)
                {
                    Transform sourcePivot = CurrentBlock.Pivot;
                    float heightDifference = Vector3.Dot(destinationPosition - sourcePivot.position, sourcePivot.up);

                    // 高い側の接続点と低い側の Pivot を結ぶ直線を、上りと下りで共有します。
                    if (heightDifference < -HeightTolerance)
                    {
                        secondStart = firstEnd;
                    }
                    else if (heightDifference > HeightTolerance)
                    {
                        firstEnd = secondStart;
                    }
                }

                float totalDuration = firstDuration + secondDuration;
                float elapsed = 0f;

                // 経過時間から各区間の進行率を求め、境目を越えた分の時間も使います。
                do
                {
                    yield return null;
                    elapsed = Mathf.Min(totalDuration, elapsed + Time.deltaTime);

                    if (elapsed < firstDuration)
                    {
                        transform.position = Vector3.Lerp(startPosition, firstEnd, elapsed / firstDuration);
                    }
                    else
                    {
                        float progress = secondDuration > 0f ? (elapsed - firstDuration) / secondDuration : 1f;
                        transform.position = Vector3.Lerp(secondStart, destinationPosition, progress);
                    }
                }
                while (elapsed < totalDuration && HasUsablePivot(destination));

                // 到着先が無効になったら、最後に到着したブロックの停止位置に戻ります。
                if (!HasUsablePivot(destination))
                {
                    transform.position = startPosition;
                    break;
                }

                transform.position = destinationPosition;
                CurrentBlock = destination;
                Debug.Log($"{CurrentBlock.name} に到着しました。", this);
            }

            _moveRoutine = null;
            ReleaseCameraLock();
        }

        /// <summary>有効で遮蔽されていないブロックへの進入を許可します。</summary>
        private static bool CanEnter(
            BlockAuthoring block, UnityCamera camera, IReadOnlyList<BlockAuthoring> blocks)
        {
            return HasUsablePivot(block) && BlockVisibility.FindBlocker(camera, block, blocks) == null;
        }

        /// <summary>床の選択や移動先の計算に使える停止位置があるかを確認します。</summary>
        private static bool HasUsablePivot(BlockAuthoring block)
        {
            return block != null && block.isActiveAndEnabled && block.Pivot != null;
        }

        /// <summary>回転ロックを返し、次の操作を受け付けられる状態にします。</summary>
        private void ReleaseCameraLock()
        {
            _rotationLock?.Dispose();
            _rotationLock = null;
        }
    }
}

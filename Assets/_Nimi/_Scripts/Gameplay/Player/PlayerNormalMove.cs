using System;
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

        // 小さな手ぶれをクリックとして扱うための、画面上のしきい値です。
        [SerializeField, Min(1f)] private float _dragThresholdPixels = 8f;

        // 足元を原点とした体の範囲です。移動・回転ギミックのめり込み防止に使います。
        [SerializeField]
        private Bounds _playerBodyBounds =
            new Bounds(new Vector3(0f, 0.64f, 0f), new Vector3(0.56f, 1.28f, 0.58f));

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

        // 押したデバイスを保持し、同じマウスからの解放だけを受け付けます。
        private Mouse _pressedMouse;

        // クリックとして離したときに向かう床です。押した位置の上面判定で決まります。
        private BlockAuthoring _pressedFloor;

        // 押したときにモデルのColliderで選んだ足場です。ドラッグ開始まで保持します。
        private BlockDragTarget _pressedDragTarget;

        // 押したときからどれだけマウスが動いたかを測る基準点です。
        private Vector2 _pressedPosition;

        // 視点を変えたあとに、前の視点で選んだ床への移動を始めないために保持します。
        private CameraViewKey _pressedView;

        /// <summary>左ボタンを押している間の操作を区別します。</summary>
        private enum PointerGesture
        {
            // 離したときに歩行を始められる状態です。
            PendingClick,
            // 操作が中断されたか、通常の床でクリック範囲を超えた状態です。
            Canceled,
            // ドラッグ対象を押したまま、しきい値を超えた状態です。
            Dragging
        }

        // しきい値を超えた結果は、カーソルを押し始めの位置に戻しても保持します。
        private PointerGesture _pointerGesture;

        // ドラッグ開始から確定・中断まで、同じ足場を操作します。
        private BlockDragTarget _activeDragTarget;

        // コンポーネントが無効になったときに、実行中の移動を止めるために保持します。
        private Coroutine _moveRoutine;

        // 歩行または足場のドラッグ中に、カメラの回転を止めます。
        private ICameraRotationLock _rotationLock;

        /// <summary>最後に到着したブロックです。区間の途中ではその区間の出発地点を指します。</summary>
        public BlockAuthoring CurrentBlock { get; private set; }

        /// <summary>移動でブロックの Pivot に着き、現在地を更新したときに通知します。</summary>
        public event Action<BlockAuthoring> BlockArrived;

        /// <summary>歩行や足場ドラッグのため、次の移動操作を止めているかを示します。</summary>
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
            moveAction.performed += OnMovePressed;
            moveAction.canceled += OnMoveReleased;
            moveAction.Enable();
        }

        /// <summary>プレイヤーを開始ブロックに置き、上方向を床に合わせます。</summary>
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
            AlignWithFloor(CurrentBlock.Pivot);
        }

        /// <summary>クリックの購読を解除し、移動中なら最後の停止位置に戻します。</summary>
        private void OnDisable()
        {
            InputAction moveAction = _input.Player.Move;
            moveAction.performed -= OnMovePressed;
            moveAction.canceled -= OnMoveReleased;
            ClearPointerGesture();
            moveAction.Disable();

            if (_moveRoutine != null)
            {
                StopCoroutine(_moveRoutine);
                _moveRoutine = null;

                if (CurrentBlock != null && CurrentBlock.Pivot != null)
                {
                    transform.position = CurrentBlock.Pivot.position;
                    AlignWithFloor(CurrentBlock.Pivot);
                }
            }

            ReleaseCameraLock();
        }

        /// <summary>このコンポーネントが作った入力インスタンスを破棄します。</summary>
        private void OnDestroy()
        {
            _input.Dispose();
        }

        /// <summary>押している間の移動量を測り、クリックをドラッグへ切り替えます。</summary>
        private void Update()
        {
            if (_pressedMouse == null)
            {
                return;
            }

            if (!_pressedMouse.added || !TryGetPointerCamera(out UnityCamera camera))
            {
                ClearPointerGesture();
                return;
            }

            UpdatePointerGesture(_pressedMouse.position.ReadValue(), camera);
        }

        /// <summary>フォーカスが外れたとき、押したままの操作を中断します。</summary>
        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                ClearPointerGesture();
            }
        }

        /// <summary>押した位置から歩行先とドラッグ対象を求め、ボタンを離すまで保持します。</summary>
        private void OnMovePressed(InputAction.CallbackContext context)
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

            IReadOnlyList<BlockAuthoring> blocks = _stage.Blocks;
            Ray ray = camera.ScreenPointToRay(position);
            BlockAuthoring floor = PickFloor(blocks, ray, camera.farClipPlane);
            BlockDragTarget dragTarget = camera.orthographic
                ? PickDragTarget(blocks, ray, camera.farClipPlane - camera.nearClipPlane)
                : null;

            if (floor == null && dragTarget == null)
            {
                return;
            }

            _pressedMouse = mouse;
            _pressedFloor = floor;
            _pressedDragTarget = dragTarget;
            _pressedPosition = position;
            _pressedView = _cameraDirectionService.ViewKey;
            _pointerGesture = PointerGesture.PendingClick;
        }

        /// <summary>左ボタンを離したとき、クリックとして残った操作を歩行につなぎます。</summary>
        private void OnMoveReleased(InputAction.CallbackContext context)
        {
            Mouse mouse = _pressedMouse;
            if (mouse == null)
            {
                return;
            }

            if (!mouse.added || context.control?.device != mouse || mouse.leftButton.isPressed ||
                !Application.isFocused || !TryGetPointerCamera(out UnityCamera camera))
            {
                ClearPointerGesture();
                return;
            }

            Vector2 position = mouse.position.ReadValue();
            UpdatePointerGesture(position, camera);

            if (_pointerGesture == PointerGesture.Dragging)
            {
                bool blockMoved = _activeDragTarget.CommitDrag();
                ClearPointerGesture();

                if (blockMoved)
                {
                    _stage.RefreshAfterBlockMoved();
                }

                return;
            }

            bool shouldWalk = _pointerGesture == PointerGesture.PendingClick &&
                _pressedFloor != null && camera.pixelRect.Contains(position);
            BlockAuthoring goalBlock = _pressedFloor;
            ClearPointerGesture();

            if (shouldWalk)
            {
                TryStartMove(goalBlock, camera, _stage.Blocks, includeOptical: camera.orthographic);
            }
        }

        /// <summary>最初に押した対象と確定視点で、操作を続けられるか確認します。</summary>
        private bool TryGetPointerCamera(out UnityCamera camera)
        {
            camera = null;
            if ((_pressedFloor == null && _pressedDragTarget == null) || _cameraDirectionService == null ||
                !_pressedView.Equals(_cameraDirectionService.ViewKey))
            {
                return false;
            }

            if (_pointerGesture != PointerGesture.Dragging)
            {
                return TryGetMoveCamera(out camera);
            }

            // ドラッグ中は自分で回転ロックを持っているため、継続に必要な条件を確認します。
            camera = _cameraDirectionService.MainCamera;
            return _rotationLock != null && _activeDragTarget != null && _activeDragTarget.IsDragging &&
                _stage != null && _stage.isActiveAndEnabled && camera != null && camera.orthographic &&
                !_cameraDirectionService.IsRotating;
        }

        /// <summary>押した床のドラッグを開始するか、開始済みの足場の位置を更新します。</summary>
        private void UpdatePointerGesture(Vector2 position, UnityCamera camera)
        {
            if (_pointerGesture == PointerGesture.Dragging)
            {
                _activeDragTarget.DragTo(position);
                return;
            }

            if (_pointerGesture != PointerGesture.PendingClick ||
                (position - _pressedPosition).sqrMagnitude < _dragThresholdPixels * _dragThresholdPixels)
            {
                return;
            }

            BlockDragTarget target = _pressedDragTarget;
            if (target != null && target.isActiveAndEnabled && TryBeginBlockDrag(target, camera))
            {
                target.DragTo(position);
                Debug.Log($"[ドラッグ開始] {target.name}", this);
                return;
            }

            // ドラッグが始まらなくても、しきい値を超えた操作では歩行を始めません。
            _pointerGesture = PointerGesture.Canceled;
        }

        /// <summary>回転をロックし、現在立っているブロックを足場の同乗判定に渡します。</summary>
        private bool TryBeginBlockDrag(BlockDragTarget target, UnityCamera camera)
        {
            _rotationLock = _cameraDirectionService.TryLockRotation(holdTrackingPosition: target.UsesRotation);
            if (_rotationLock == null)
            {
                return false;
            }

            if (!target.TryBeginDrag(
                    camera, _pressedPosition, _stage.Blocks, CurrentBlock, transform, _playerBodyBounds))
            {
                ReleaseCameraLock();
                return false;
            }

            _activeDragTarget = target;
            _pointerGesture = PointerGesture.Dragging;
            return true;
        }

        /// <summary>解放や中断のあと、次の押下に以前の操作が引き継がれないようにします。</summary>
        private void ClearPointerGesture()
        {
            if (_pointerGesture == PointerGesture.Dragging)
            {
                if (_activeDragTarget != null)
                {
                    _activeDragTarget.CancelDrag();
                }

                _activeDragTarget = null;
                Physics.SyncTransforms();
                ReleaseCameraLock();
            }

            _pressedMouse = null;
            _pressedFloor = null;
            _pressedDragTarget = null;
            _pointerGesture = PointerGesture.Canceled;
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
            return camera != null && (!camera.orthographic || _stage.IsVisibilityReady);
        }

        /// <summary>一番手前でColliderに当たった足場が、見えていて操作できるかを調べます。</summary>
        private static BlockDragTarget PickDragTarget(
            IReadOnlyList<BlockAuthoring> blocks, Ray ray, float maxDistance)
        {
            BlockDragTarget nearestTarget = null;
            BlockAuthoring nearestBlock = null;
            float nearestDistance = maxDistance;

            foreach (BlockAuthoring block in blocks)
            {
                if (!HasUsablePivot(block) || !block.TryGetComponent(out BlockDragTarget target) ||
                    !target.TryRaycastDragCollider(ray, nearestDistance, out RaycastHit hit) ||
                    hit.distance >= nearestDistance)
                {
                    continue;
                }

                nearestTarget = target;
                nearestBlock = block;
                nearestDistance = hit.distance;
            }

            // 先に一番手前を決めることで、操作できない足場を貫通して奥を選ぶことを防ぎます。
            if (nearestBlock == null || !nearestBlock.IsActived ||
                BlockVisibility.FindBlockerAlongRay(ray, nearestDistance, blocks, nearestBlock) != null)
            {
                return null;
            }

            return nearestTarget;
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
                    ((step.IsOptical || step.Curves != null) && step.ToMarker == null)))
            {
                return false;
            }

            return TryStartMovement(MoveAlongRoute(route));
        }

        /// <summary>歩行を始める前に回転と追加操作を止め、終了まで同じロックを使います。</summary>
        private bool TryStartMovement(IEnumerator movement)
        {
            _rotationLock = _cameraDirectionService.TryLockRotation();
            if (_rotationLock == null)
            {
                return false;
            }

            _moveRoutine = StartCoroutine(movement);
            return true;
        }

        /// <summary>経路を先頭からたどり、各区間の終点で現在地を更新します。</summary>
        private IEnumerator MoveAlongRoute(IReadOnlyList<BlockConnectionService.Connection> route)
        {
            float speed = Mathf.Max(0.01f, _moveSpeed);
            bool followedCurve = false;

            foreach (BlockConnectionService.Connection step in route)
            {
                BlockAuthoring destination = step.Destination;
                if (!HasUsablePivot(CurrentBlock) || !HasUsablePivot(destination) || step.FromMarker == null ||
                    ((step.IsOptical || step.Curves != null) && step.ToMarker == null))
                {
                    break;
                }

                if (step.Curves != null)
                {
                    followedCurve = true;
                    yield return MoveThroughCurvePassage(step);
                    if (CurrentBlock != destination)
                    {
                        break;
                    }

                    continue;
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

                ArriveAt(destination, destinationPosition);
            }

            if (followedCurve)
            {
                // 最後の描画姿勢が Main Camera に反映されてから、新しい視点をステージへ知らせます。
                yield return null;
                _rotationLock?.CommitCurveView(transform.up);
            }

            FinishMovement();
        }

        /// <summary>接続一覧が確定した円弧を、停止できる床に着くまで続けて通ります。</summary>
        private IEnumerator MoveThroughCurvePassage(BlockConnectionService.Connection step)
        {
            BlockAuthoring destination = step.Destination;
            IReadOnlyList<BlockCurvePathPreview.Arc> curves = step.Curves;
            Vector3 startPosition = transform.position;
            Quaternion startRotation = transform.rotation;
            Vector3 endPosition = destination.Pivot.position;
            Vector3 entryOnFloor = step.FromMarker.position;
            Vector3 exitOnFloor = step.ToMarker.position;
            Vector3 entryUp = curves[0].StartUp;
            BlockCurvePathPreview.Arc last = curves[curves.Count - 1];

            // 錯視では床と円弧の渡り口が奥行き方向に離れるので、それぞれの面の上だけを進みます。
            float approachLength = Vector3.Distance(startPosition, entryOnFloor);
            float exitDistance = approachLength;
            foreach (BlockCurvePathPreview.Arc curve in curves)
            {
                exitDistance += curve.Length;
            }

            float departureLength = Vector3.Distance(exitOnFloor, endPosition);
            float totalLength = exitDistance + departureLength;
            float speed = Mathf.Max(0.01f, _moveSpeed);
            float traveled = 0f;
            int curveIndex = 0;
            float curveStartDistance = approachLength;

            while (traveled < totalLength)
            {
                yield return null;
                if (!HasUsablePivot(destination))
                {
                    transform.SetPositionAndRotation(startPosition, startRotation);
                    _rotationLock?.PreviewCurveView(entryUp, transform.up);
                    yield break;
                }

                // 床・円弧を通して同じ移動距離を使い、境目を越えた分も同じフレームで進みます。
                traveled = Mathf.Min(totalLength, traveled + speed * Time.deltaTime);
                if (traveled < approachLength)
                {
                    transform.position = Vector3.Lerp(startPosition, entryOnFloor, traveled / approachLength);
                    continue;
                }

                while (curveIndex < curves.Count &&
                    traveled >= curveStartDistance + curves[curveIndex].Length)
                {
                    curveStartDistance += curves[curveIndex].Length;
                    curveIndex++;
                }

                if (curveIndex < curves.Count)
                {
                    BlockCurvePathPreview.Arc curve = curves[curveIndex];
                    FollowCurve(curve, (traveled - curveStartDistance) / curve.Length, entryUp);
                }
                else if (departureLength > 0f)
                {
                    AlignWithSurfaceUp(last.EndUp);
                    transform.position = Vector3.Lerp(exitOnFloor, endPosition,
                        (traveled - exitDistance) / departureLength);
                    _rotationLock?.PreviewCurveView(entryUp, last.EndUp);
                }
            }

            // 出口と床の Pivot が同じ位置でも、最後のカメラ姿勢を反映しておきます。
            _rotationLock?.PreviewCurveView(entryUp, last.EndUp);

            // 到着通知は、最後のカーブを抜けて停止できる床に着いたときだけ行います。
            ArriveAt(destination, endPosition);
        }

        /// <summary>同じ円弧の位置と上方向を、プレイヤーの姿勢とカメラへ渡します。</summary>
        private void FollowCurve(BlockCurvePathPreview.Arc arc, float progress, Vector3 entryUp)
        {
            arc.Evaluate(progress, out Vector3 position, out Vector3 up);
            transform.position = position;
            AlignWithSurfaceUp(up);
            _rotationLock?.PreviewCurveView(entryUp, up);
        }

        /// <summary>停止できる床へ到着したときだけ、現在地と到着通知を更新します。</summary>
        private void ArriveAt(BlockAuthoring destination, Vector3 position)
        {
            transform.position = position;
            CurrentBlock = destination;
            AlignWithFloor(destination.Pivot);
            Debug.Log($"{CurrentBlock.name} に到着しました。", this);
            BlockArrived?.Invoke(destination);
        }

        /// <summary>移動を終え、コルーチンの参照と回転ロックを解放します。</summary>
        private void FinishMovement()
        {
            _moveRoutine = null;
            ReleaseCameraLock();
        }

        /// <summary>Playerの上方向を、到着した床の上方向に揃えます。</summary>
        private void AlignWithFloor(Transform floorPivot)
        {
            AlignWithSurfaceUp(floorPivot.up);
        }

        /// <summary>正面を保てる範囲で、Playerの上方向を足元の面に合わせます。</summary>
        private void AlignWithSurfaceUp(Vector3 surfaceUp)
        {
            Quaternion tilt = Quaternion.FromToRotation(transform.up, surfaceUp);
            transform.rotation = tilt * transform.rotation;
        }

        /// <summary>有効で遮蔽されていないブロックへの進入を許可します。</summary>
        private static bool CanEnter(
            BlockAuthoring block, UnityCamera camera, IReadOnlyList<BlockAuthoring> blocks)
        {
            if (!HasUsablePivot(block))
            {
                return false;
            }

            // 平行投影では確定時の結果を共有し、透視投影では現在のカメラ位置から判定します。
            return camera.orthographic
                ? block.IsActived
                : BlockVisibility.FindBlocker(camera, block, blocks) == null;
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

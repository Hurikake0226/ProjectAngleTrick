using System;
using System.Threading;

using Unity.Cinemachine;

using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.Serialization;

using UnityCamera = UnityEngine.Camera;

using Alchemy.Inspector;

using Cysharp.Threading.Tasks;

using LitMotion;

using AT.Camera.Core;
using AT.Gameplay.Input;

namespace AT.Camera
{
    [MovedFrom(true, sourceNamespace: "", sourceAssembly: "Assembly-CSharp")]
    [DefaultExecutionOrder(-100)]
    public class GameCameraController : MonoBehaviour, ICameraDirectionService
    {
        private const float RotationDurationSeconds = 0.3f;
        private const float ZoomDurationSeconds = 0.5f;
        private const float FollowCameraYawDegrees = 45f;

        // 錯視の渡り口で変わる奥行きだけを追いかける時間の目安です。
        private const float CurveDepthFollowSeconds = 0.12f;
        private const float CurveDepthTolerance = 0.001f;

        // 視線と上方向がほぼ平行なときは、画面上で角度を求められません。
        private const float ScreenUpMinSqrMagnitude = 0.000001f;

        [SerializeField, ReadOnly]
        [FormerlySerializedAs("currentDirection")]
        private CameraDirection _currentDirection;

        [SerializeField]
        private UnityCamera _mainCamera;

        [SerializeField, OnValueChanged(nameof(PreviewCamera))]
        [FormerlySerializedAs("followCamera")]
        private CinemachineCamera _followCamera;

        [SerializeField, OnValueChanged(nameof(PreviewCamera))]
        [FormerlySerializedAs("followCameraTarget")]
        private GameObject _followCameraTarget;

        [SerializeField, Tooltip("指定した場合は対象の位置を追従します。対象の回転は参照しません。")]
        private Transform _trackingTarget;

        [SerializeField, Range(0, CameraViewKey.Count - 1), Tooltip("プレイ開始時のカメラ姿勢です。0 は従来の開始方位です。")]
        private int _initialViewIndex;

        [SerializeField, OnValueChanged(nameof(PreviewCamera))]
        [FormerlySerializedAs("transPara")]
        private FollowCameraTransformParameter _transformParameter;

        [SerializeField]
        [FormerlySerializedAs("lensParameter")]
        private LensParameter _lensParameter;

        [SerializeField]
        [Tooltip("このステージでドラッグできる範囲。未設定の場合は範囲を制限しない。")]
        private CameraPanParameter _panParameter;

        [SerializeField]
        [FormerlySerializedAs("ease")]
        private Ease _rotationEase;

        [SerializeField, ReadOnly]
        [FormerlySerializedAs("currentLensStep")]
        private int _currentLensStep;

#if UNITY_EDITOR
        [FoldoutGroup("Debug"), OnValueChanged(nameof(PreviewCamera)), SerializeField, HideInPlayMode]
        [FormerlySerializedAs("overrideDirection")]
        private CameraDirection _previewDirection;

        [FoldoutGroup("Debug"), OnValueChanged(nameof(PreviewCamera)), SerializeField, HideInPlayMode]
        [FormerlySerializedAs("overrideLens")]
        private float _previewLensSize;
#endif

        private bool _isRotating;
        private bool _isPreviewingView;
        private GameplayInput _gameplayInput;
        private CancellationTokenSource _inputLifetime;
        private MotionHandle _zoomMotion;
        private CinemachineCameraOffset _panOffset;
        private Mouse _panMouse;
        private Vector2 _panStartPosition;
        private RotationLock _rotationLock;
        // 回転ギミックのドラッグ中だけ、カメラをつかんだときの位置に固定します。
        private bool IsTrackingPositionHeld => _rotationLock != null && _rotationLock.HoldsTrackingPosition;

        private Vector3Int _orbitAxis = Vector3Int.up;
        private CameraViewKey _viewKey;

        // 最後に確定した描画姿勢です。カーブから手動回転に移るときの始点にも使います。
        private Quaternion _committedViewFrame = Quaternion.identity;

        // カーブ中の奥行きの差を、通過後も差がなくなるまでならします。
        private bool _smoothCurveDepth;

        /// <summary>視点ごとの回転に重ねる、平行投影カメラの基本角度です。</summary>
        private Quaternion CameraLocalRotation =>
            Quaternion.Euler(_transformParameter.PitchDegrees, FollowCameraYawDegrees, 0f);

        /// <summary>位置追従の中心です。追従対象を指定した場合はその位置を読みます。</summary>
        private Vector3 TrackingCenter =>
            _trackingTarget != null ? _trackingTarget.position : _followCameraTarget.transform.position;

        public UnityCamera MainCamera => _mainCamera;
        public CameraDirection CurrentDirection => _currentDirection;
        public CameraViewKey ViewKey => _viewKey;
        public bool IsRotating => _isRotating || _isPreviewingView;
        public event Action<CameraDirection> DirectionChangeStarted;
        public event Action<CameraDirection> DirectionChangeCompleted;

        private void Awake()
        {
            if (_mainCamera == null || _followCamera == null || _followCameraTarget == null ||
                _transformParameter == null || _lensParameter == null)
            {
                Debug.LogError("GameCameraController の Main Camera、Follow Camera、Follow Camera Target、Transform Parameter、Lens Parameter を設定してください。", this);
                enabled = false;
                return;
            }

            _gameplayInput = new GameplayInput();
            _panOffset = _followCamera.gameObject.AddComponent<CinemachineCameraOffset>();
            _panOffset.ApplyAfter = CinemachineCore.Stage.Finalize;
            _viewKey = new CameraViewKey(Mathf.Clamp(_initialViewIndex, 0, CameraViewKey.Count - 1));
            _currentDirection = (CameraDirection)_viewKey.Heading;
            _committedViewFrame = _viewKey.Rotation;
            ApplyViewFrame(_committedViewFrame);
            ResetLens();
        }

        private void OnEnable()
        {
            _inputLifetime = new CancellationTokenSource();
            GameplayInput.CameraActions cameraActions = _gameplayInput.Camera;
            cameraActions.Rotate.performed += OnRotate;
            cameraActions.Zoom.performed += OnZoom;
            cameraActions.Move.performed += OnPanStarted;
            cameraActions.Move.canceled += OnPanCanceled;
            cameraActions.Enable();
        }

        private void OnDisable()
        {
            if (_inputLifetime == null)
            {
                return;
            }

            GameplayInput.CameraActions cameraActions = _gameplayInput.Camera;
            cameraActions.Rotate.performed -= OnRotate;
            cameraActions.Zoom.performed -= OnZoom;
            cameraActions.Move.performed -= OnPanStarted;
            cameraActions.Move.canceled -= OnPanCanceled;
            cameraActions.Disable();
            ResetPan();

            CancellationTokenSource inputLifetime = _inputLifetime;
            _inputLifetime = null;
            inputLifetime.Cancel();
            inputLifetime.Dispose();

            if (_zoomMotion.TryCancel() && _followCamera != null)
            {
                _followCamera.Lens.OrthographicSize = _lensParameter.GetLensSize(_currentLensStep);
            }
        }

        private void OnDestroy()
        {
            _gameplayInput?.Dispose();

            if (_panOffset != null)
            {
                Destroy(_panOffset);
            }
        }

        private void Update()
        {
            if (IsTrackingPositionHeld || _panMouse == null || _panOffset == null || _mainCamera == null)
            {
                return;
            }

            Vector2 dragPixels = _panMouse.position.ReadValue() - _panStartPosition;
            float unitsPerPixel = 2f * _lensParameter.DefaultLens / Mathf.Max(1, _mainCamera.pixelHeight);
            Vector2 dragOffset = -dragPixels * unitsPerPixel;
            if (_panParameter != null)
            {
                dragOffset = _panParameter.ClampOffset(dragOffset);
            }

            _panOffset.Offset = dragOffset;
        }

        private void LateUpdate()
        {
            if (!IsTrackingPositionHeld && _followCameraTarget != null && _followCamera != null)
            {
                UpdateTrackingPosition();
            }
        }

        private void UpdateTrackingPosition()
        {
            Vector3 center = TrackingCenter;
            if (_smoothCurveDepth)
            {
                Vector3 forward = _followCamera.transform.forward;
                float depthOffset = Vector3.Dot(transform.position - center, forward);
                if (Mathf.Abs(depthOffset) > CurveDepthTolerance)
                {
                    // 画面上の位置はそのフレームで追従し、視線方向の移動だけを時間でならします。
                    depthOffset *= Mathf.Exp(-Time.deltaTime / CurveDepthFollowSeconds);
                    center += forward * depthOffset;
                }
                else if (_rotationLock == null)
                {
                    _smoothCurveDepth = false;
                }
            }

            Vector3 shift = center - transform.position;
            Vector3 cameraPosition = _followCamera.transform.position;
            transform.position = center;
            _followCamera.transform.position = cameraPosition + shift;
        }

        public void RotateRight()
        {
            RotateTo(_viewKey.RotateAround(_orbitAxis, -1));
        }

        public void RotateLeft()
        {
            RotateTo(_viewKey.RotateAround(_orbitAxis, 1));
        }

        public void SetOrbitAxis(Vector3Int playerUp)
        {
            if (playerUp.sqrMagnitude == 1)
            {
                _orbitAxis = playerUp;
            }
        }

        public ICameraRotationLock TryLockRotation(bool holdTrackingPosition = false)
        {
            if (_inputLifetime == null || _isRotating || _rotationLock != null)
            {
                return null;
            }

            // 動いているレンズも一時停止して、マウスの投影位置がドラッグ中にずれないようにします。
            bool resumeZoom = holdTrackingPosition && _zoomMotion.TryCancel();
            _rotationLock = new RotationLock(this, holdTrackingPosition, resumeZoom);
            return _rotationLock;
        }

        private void OnRotate(InputAction.CallbackContext context)
        {
            float axis = context.ReadValue<float>();
            if (axis < 0f)
            {
                RotateRight();
            }
            else if (axis > 0f)
            {
                RotateLeft();
            }
        }

        private void OnZoom(InputAction.CallbackContext context)
        {
            if (IsTrackingPositionHeld)
            {
                return;
            }

            float axis = context.ReadValue<float>();
            if (axis > 0f)
            {
                ChangeLensStep(-1);
            }
            else if (axis < 0f)
            {
                ChangeLensStep(1);
            }
        }

        private void OnPanStarted(InputAction.CallbackContext context)
        {
            if (!IsTrackingPositionHeld && context.control.device is Mouse mouse)
            {
                _panMouse = mouse;
                _panStartPosition = mouse.position.ReadValue();
            }
        }

        private void OnPanCanceled(InputAction.CallbackContext context)
        {
            if (IsTrackingPositionHeld)
            {
                // パン入力の終了だけ記録し、カメラ位置は回転ドラッグが終わるまで保持します。
                _panMouse = null;
                return;
            }

            ResetPan();
        }

        private void ResetPan()
        {
            _panMouse = null;
            if (_panOffset != null)
            {
                _panOffset.Offset = Vector3.zero;
            }
        }

        private void RotateTo(CameraViewKey targetView)
        {
            if (_inputLifetime == null || _isRotating || _rotationLock != null)
            {
                return;
            }

            RotateToAsync(targetView, _inputLifetime.Token).Forget();
        }

        private async UniTask RotateToAsync(CameraViewKey targetView, CancellationToken cancellationToken)
        {
            Quaternion start = _committedViewFrame;
            Quaternion target = targetView.Rotation;
            CameraDirection targetDirection = (CameraDirection)targetView.Heading;
            bool hasReachedTarget = false;
            _isRotating = true;

            try
            {
                DirectionChangeStarted?.Invoke(targetDirection);
                cancellationToken.ThrowIfCancellationRequested();

                await LMotion.Create(0f, 1f, RotationDurationSeconds)
                    .WithEase(_rotationEase)
                    .Bind(progress => ApplyViewFrame(Quaternion.SlerpUnclamped(start, target, progress)))
                    .ToUniTask(cancellationToken);

                // Cinemachine が最終姿勢を反映できるよう、次の Update を待って方位を確定します。
                ApplyViewFrame(target);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken, cancelImmediately: true);
                _viewKey = targetView;
                _currentDirection = targetDirection;
                _committedViewFrame = target;
                hasReachedTarget = true;
            }
            finally
            {
                if (!hasReachedTarget && this != null)
                {
                    ApplyViewFrame(start);
                }

                _isRotating = false;
            }

            DirectionChangeCompleted?.Invoke(targetDirection);
        }

        private void ChangeLensStep(int stepDelta)
        {
            int nextLensStep = _currentLensStep + stepDelta;
            if (_followCamera == null || nextLensStep < 0 || nextLensStep > _lensParameter.MaxZoomStep)
            {
                return;
            }

            _currentLensStep = nextLensStep;
            _zoomMotion.TryCancel();
            _zoomMotion = LMotion.Create(
                    _followCamera.Lens.OrthographicSize,
                    _lensParameter.GetLensSize(_currentLensStep),
                    ZoomDurationSeconds)
                .Bind(size => _followCamera.Lens.OrthographicSize = size);
        }

        private void SetFollowCameraPose(CameraDirection direction)
        {
            _viewKey = new CameraViewKey((int)direction);
            _committedViewFrame = _viewKey.Rotation;
            ApplyViewFrame(_committedViewFrame);
        }

        private void ApplyViewFrame(Quaternion frame)
        {
            Quaternion cameraRotation = frame * CameraLocalRotation;
            Vector3 center = TrackingCenter;
            if (_smoothCurveDepth)
            {
                // 描画姿勢を変えるときは、カメラの奥行きを保ち、LateUpdate の追従に引き継ぎます。
                Vector3 forward = cameraRotation * Vector3.forward;
                center += forward * Vector3.Dot(transform.position - center, forward);
            }

            transform.SetPositionAndRotation(center, frame * Quaternion.Euler(0f, 90f, 0f));
            Vector3 offset = _transformParameter.RelativePosition;
            Vector3 cameraPosition = center + frame * new Vector3(-offset.x, offset.y, -offset.z);
            _followCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
        }

        /// <summary>いまの見え方に最も近い、床の上方向を基準にした手動回転用の方位を選びます。</summary>
        private CameraViewKey FindClosestViewKey(Quaternion frame, Vector3Int floorUp)
        {
            CameraViewKey best = _viewKey.AlignUp(floorUp);
            float bestAngle = Quaternion.Angle(frame, best.Rotation);
            for (int index = 0; index < CameraViewKey.Count; index++)
            {
                var candidate = new CameraViewKey(index);
                if (candidate.Up != floorUp)
                {
                    continue;
                }

                float angle = Quaternion.Angle(frame, candidate.Rotation);
                if (angle < bestAngle)
                {
                    best = candidate;
                    bestAngle = angle;
                }
            }

            return best;
        }

        private void ResetLens()
        {
            _followCamera.Lens.OrthographicSize = _lensParameter.DefaultLens;
            _currentLensStep = _lensParameter.DefaultLensStep;
        }

#if UNITY_EDITOR
        [Button, HideInPlayMode]
        private void RefreshCamera() => PreviewCamera();

        [FoldoutGroup("Debug"), HideInPlayMode, Button]
        private void ResetPreview()
        {
            _previewLensSize = 0f;
            _previewDirection = CameraDirection.South;
            PreviewCamera();
        }
#endif

        private void PreviewCamera()
        {
#if UNITY_EDITOR
            if (Application.isPlaying || _followCamera == null || _followCameraTarget == null || _transformParameter == null)
            {
                return;
            }

            SetFollowCameraPose(_previewDirection);
            if (_previewLensSize > 0f)
            {
                _followCamera.Lens.OrthographicSize = _previewLensSize;
            }
            else if (_lensParameter != null)
            {
                ResetLens();
            }
#endif
        }

        private sealed class RotationLock : ICameraRotationLock
        {
            // このロックを取得したカメラです。解放時に通常の追尾へ戻します。
            private readonly GameCameraController _owner;

            // ロック取得直前にズームが進行中だった場合、解放後に残りを再開します。
            private readonly bool _resumeZoom;

            // 一続きの移動の初めに決めた画面の基準と、現在のカーブ用の描画姿勢です。
            private bool _hasCurvePreview;
            private Vector3 _curveEntryUp;
            private Quaternion _curveFrame;

            /// <summary>このハンドルが引き続き描画姿勢を変更できるかを確認します。</summary>
            private bool CanApply =>
                _owner != null && _owner.isActiveAndEnabled && ReferenceEquals(_owner._rotationLock, this);

            /// <summary>回転入力に加えて、位置追尾やパンも一時停止するかを返します。</summary>
            public bool HoldsTrackingPosition { get; }

            /// <summary>カメラに対する1回のロックと、一時停止する操作を記録します。</summary>
            public RotationLock(GameCameraController owner, bool holdTrackingPosition, bool resumeZoom)
            {
                _owner = owner;
                HoldsTrackingPosition = holdTrackingPosition;
                _resumeZoom = resumeZoom;
            }

            public void Preview(CameraViewKey target, float progress)
            {
                if (!CanApply || target.Equals(_owner._viewKey))
                {
                    return;
                }

                if (!_owner._isPreviewingView)
                {
                    _owner._isPreviewingView = true;
                    _owner.DirectionChangeStarted?.Invoke((CameraDirection)target.Heading);
                }

                // 円弧上のプレイヤーと同じ進行度で描画し、論理方位は出口まで保持します。
                _owner.ApplyViewFrame(Quaternion.Slerp(_owner._committedViewFrame, target.Rotation, progress));
            }

            public void Commit(CameraViewKey target)
            {
                if (CanApply)
                {
                    CommitFrame(target, target.Rotation);
                }
            }

            /// <summary>プレイヤーの足元の上方向を画面に投影し、その変化に合わせて画面を回します。</summary>
            public void PreviewCurveView(Vector3 entryUp, Vector3 surfaceUp)
            {
                if (!CanApply)
                {
                    return;
                }

                if (!_hasCurvePreview)
                {
                    _hasCurvePreview = true;
                    _curveEntryUp = entryUp;
                    _curveFrame = _owner._committedViewFrame;
                    _owner._smoothCurveDepth = true;
                    _owner._isPreviewingView = true;
                    _owner.DirectionChangeStarted?.Invoke(_owner._currentDirection);
                }

                // 視線を軸として回すので、錯視で重なっている渡り口が回転中も離れません。
                Quaternion start = _owner._committedViewFrame;
                Vector3 forward = start * _owner.CameraLocalRotation * Vector3.forward;
                Vector3 entryOnScreen = Vector3.ProjectOnPlane(_curveEntryUp, forward);
                Vector3 upOnScreen = Vector3.ProjectOnPlane(surfaceUp, forward);
                if (entryOnScreen.sqrMagnitude >= ScreenUpMinSqrMagnitude &&
                    upOnScreen.sqrMagnitude >= ScreenUpMinSqrMagnitude)
                {
                    float angle = Vector3.SignedAngle(entryOnScreen, upOnScreen, forward);
                    _curveFrame = Quaternion.AngleAxis(angle, forward) * start;
                }

                _owner.ApplyViewFrame(_curveFrame);
            }

            /// <summary>描画姿勢を保ち、到着した床の向きを以降のカメラ操作の基準にします。</summary>
            public void CommitCurveView(Vector3 floorUp)
            {
                if (!CanApply || !_hasCurvePreview)
                {
                    return;
                }

                CameraViewKey target = _owner._viewKey;
                if (CameraViewKey.TryGetAxis(floorUp, out Vector3Int axis))
                {
                    target = _owner.FindClosestViewKey(_curveFrame, axis);
                    _owner.SetOrbitAxis(axis);
                }

                CommitFrame(target, _curveFrame);
                _hasCurvePreview = false;
            }

            /// <summary>描画姿勢と操作用の方位を揃え、ステージへ視点の確定を知らせます。</summary>
            private void CommitFrame(CameraViewKey target, Quaternion frame)
            {
                bool changed = _owner._isPreviewingView || !target.Equals(_owner._viewKey) ||
                    _owner._committedViewFrame != frame;
                _owner._viewKey = target;
                _owner._currentDirection = (CameraDirection)target.Heading;
                _owner._committedViewFrame = frame;
                _owner._isPreviewingView = false;
                _owner.ApplyViewFrame(frame);
                if (changed)
                {
                    _owner.DirectionChangeCompleted?.Invoke(_owner._currentDirection);
                }
            }

            public void Dispose()
            {
                // 古いハンドルをもう一度解放しても、次に取得されたロックには影響しません。
                if (ReferenceEquals(_owner._rotationLock, this))
                {
                    if (_owner._isPreviewingView && _owner != null)
                    {
                        _owner._isPreviewingView = false;
                        _owner.ApplyViewFrame(_owner._committedViewFrame);
                    }

                    _owner._rotationLock = null;

                    if (HoldsTrackingPosition && _owner != null && _owner.isActiveAndEnabled)
                    {
                        if (_owner._panMouse == null)
                        {
                            _owner.ResetPan();
                        }

                        if (_resumeZoom)
                        {
                            _owner.ChangeLensStep(0);
                        }
                    }
                }
            }
        }
    }
}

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
        private Vector3Int _orbitAxis = Vector3Int.up;
        private CameraViewKey _viewKey;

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
            ApplyViewFrame(_viewKey.Rotation);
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
            if (_panMouse == null || _panOffset == null || _mainCamera == null)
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
            if (_followCameraTarget != null && _followCamera != null)
            {
                UpdateTrackingPosition();
            }
        }

        private void UpdateTrackingPosition()
        {
            Vector3 center = _trackingTarget != null ? _trackingTarget.position : _followCameraTarget.transform.position;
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

        public ICameraRotationLock TryLockRotation()
        {
            if (_inputLifetime == null || _isRotating || _rotationLock != null)
            {
                return null;
            }

            _rotationLock = new RotationLock(this);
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
            if (context.control.device is Mouse mouse)
            {
                _panMouse = mouse;
                _panStartPosition = mouse.position.ReadValue();
            }
        }

        private void OnPanCanceled(InputAction.CallbackContext context)
        {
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
            Quaternion start = _viewKey.Rotation;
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
            ApplyViewFrame(_viewKey.Rotation);
        }

        private void ApplyViewFrame(Quaternion frame)
        {
            transform.position = _trackingTarget != null ? _trackingTarget.position : _followCameraTarget.transform.position;
            transform.rotation = frame * Quaternion.Euler(0f, 90f, 0f);
            Vector3 offset = _transformParameter.RelativePosition;
            _followCamera.transform.SetPositionAndRotation(transform.position + frame * new Vector3(-offset.x, offset.y, -offset.z),
                frame * Quaternion.Euler(_transformParameter.PitchDegrees, FollowCameraYawDegrees, 0f));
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
            private readonly GameCameraController _owner;

            public RotationLock(GameCameraController owner)
            {
                _owner = owner;
            }

            public void Preview(CameraViewKey target, float progress)
            {
                if (_owner == null || !_owner.isActiveAndEnabled || !ReferenceEquals(_owner._rotationLock, this) || target.Equals(_owner._viewKey))
                {
                    return;
                }

                if (!_owner._isPreviewingView)
                {
                    _owner._isPreviewingView = true;
                    _owner.DirectionChangeStarted?.Invoke((CameraDirection)target.Heading);
                }

                // 円弧上のプレイヤーと同じ進行度で描画し、論理方位は出口まで保持します。
                _owner.ApplyViewFrame(Quaternion.Slerp(_owner._viewKey.Rotation, target.Rotation, progress));
            }

            public void Commit(CameraViewKey target)
            {
                if (_owner == null || !_owner.isActiveAndEnabled || !ReferenceEquals(_owner._rotationLock, this))
                {
                    return;
                }

                bool changed = !target.Equals(_owner._viewKey);
                _owner._viewKey = target;
                _owner._currentDirection = (CameraDirection)target.Heading;
                _owner._isPreviewingView = false;
                _owner.ApplyViewFrame(target.Rotation);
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
                        _owner.ApplyViewFrame(_owner._viewKey.Rotation);
                    }

                    _owner._rotationLock = null;
                }
            }
        }
    }
}

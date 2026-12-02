using System;
using AT.Block;
using AT.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityCamera = UnityEngine.Camera;

namespace AT.Gimmick
{
    /// <summary>回転ハンドルの入力から、スナップ確定後の同乗者の姿勢補正までを管理します。</summary>
    [DisallowMultipleComponent]
    public sealed class BlockRotationStage : MonoBehaviour
    {
        private const float HandleSize = 14f;
        private static readonly Color[] s_colors = { Color.red, Color.green, Color.cyan };
        private static readonly string[] s_labels = { "↻ X", "↻ Y", "↻ Z" };

        [SerializeField] private BlockConnectionStage _blocks;
        [SerializeField] private PlayerClickMovement _player;
        [SerializeField] private StageHistory _history;
        [SerializeField] private BoxCollider[] _forbiddenVolumes;
        [SerializeField, Min(0f)] private float _playerBodyRadius = 0.2f;
        [SerializeField, Min(0f)] private float _playerBodyHeight = 0.7f;

        private BlockDragRotation _hovered;
        private BlockDragRotation _active;
        private BlockAuthoring[] _members;
        private IDisposable _operation;
        private Vector3 _axis;
        private Vector3 _pivot;
        private Vector3 _startPosition;
        private Quaternion _startRotation;
        private Vector3 _passengerStart;
        private bool _riding;
        private int _activeAxis;
        private float _minimumDegrees;
        private float _maximumDegrees;
        private float _angularSign;
        private float _targetDegrees;
        private float _displayDegrees;
        private Vector2 _screenCenter;
        private Vector2 _previousPointer;
        private Quaternion _alignmentStart;
        private Quaternion _alignmentTarget;
        private float _alignmentElapsed;
        private float _alignmentDuration;
        private bool _committed;

        public bool IsOperating => _operation != null;
        public bool IsAligning => _alignmentDuration > 0f;

        private void OnEnable()
        {
            if (_player != null)
            {
                _player.PointerPressed += ConsumePointer;
            }
        }

        private void OnDisable()
        {
            if (_player != null)
            {
                _player.PointerPressed -= ConsumePointer;
            }

            if (IsAligning)
            {
                FinishAlignment();
            }
            else if (_active != null)
            {
                EndDrag(false);
            }

            _hovered = null;
        }

        private void Update()
        {
            if (IsAligning)
            {
                _alignmentElapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(_alignmentElapsed / _alignmentDuration);
                _player.transform.rotation = Quaternion.Slerp(_alignmentStart, _alignmentTarget, progress);
                if (progress >= 1f)
                {
                    FinishAlignment();
                }

                return;
            }

            Mouse mouse = Mouse.current;
            if (_blocks == null || _player == null || mouse == null || !_blocks.TryGetView(out UnityCamera camera, out bool rotating))
            {
                if (_active != null)
                {
                    EndDrag(false);
                }

                _hovered = null;
                return;
            }

            Vector2 cursor = mouse.position.ReadValue();
            if (IsOperating)
            {
                if (!Application.isFocused || (Keyboard.current?.escapeKey.wasPressedThisFrame ?? false))
                {
                    EndDrag(false);
                }
                else if (!mouse.leftButton.isPressed)
                {
                    ReadAngle(cursor);
                    EndDrag(true);
                }
                else
                {
                    UpdateDrag(cursor);
                }

                return;
            }

            if (rotating || _player.IsMoving || _blocks.IsPreviewing || !camera.pixelRect.Contains(cursor))
            {
                _hovered = null;
                return;
            }

            if (_hovered != null && FindHandle(camera, _hovered, cursor, HandleSize + 5f) >= 0)
            {
                return;
            }

            var hovered = Physics.Raycast(camera.ScreenPointToRay(cursor), out RaycastHit hit,
                camera.farClipPlane - camera.nearClipPlane, camera.cullingMask, QueryTriggerInteraction.Ignore)
                ? hit.collider.GetComponentInParent<BlockDragRotation>() : null;
            if (hovered != null || _hovered == null || !WithinHandleArea(camera, _hovered, cursor))
            {
                _hovered = hovered;
            }
        }

        private bool ConsumePointer(Vector2 cursor)
        {
            if (IsOperating)
            {
                return true;
            }

            if (_hovered == null || _blocks.IsPreviewing || !_blocks.TryGetView(out UnityCamera camera, out bool rotating) || rotating)
            {
                return false;
            }

            int axisIndex = FindHandle(camera, _hovered, cursor, HandleSize);
            if (axisIndex < 0)
            {
                return false;
            }

            TryBegin(_hovered, axisIndex, camera, cursor);
            return true;
        }

        private bool TryBegin(BlockDragRotation block, int index, UnityCamera camera, Vector2 pointer)
        {
            if (_player.IsMoving || !block.SupportsAxis(index) || !TrySnapAxis(block.WorldAxis(index), out _axis))
            {
                return false;
            }

            _members = block.GetComponentsInChildren<BlockAuthoring>();
            if (_members.Length == 0)
            {
                return false;
            }

            foreach (BlockAuthoring member in _members)
            {
                if (!_blocks.TryGetPose(member, out _))
                {
                    return false;
                }
            }

            _riding = Array.IndexOf(_members, _player.CurrentBlock) >= 0;
            if (_riding && !block.AllowPassenger)
            {
                return false;
            }

            _pivot = block.Pivot;
            _passengerStart = _player.transform.position;
            Vector3 up = _player.UpDirection;
            Vector3 vertical = new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z));
            Vector3 size = (Vector3.one - vertical) * (2f * _playerBodyRadius) + vertical * _playerBodyHeight;
            var bounds = new Bounds(_passengerStart + up * (_playerBodyHeight * 0.5f), size);
            var sweep = new RotationSweep(_blocks, _members, _pivot, _axis, bounds, _riding ? _player.CurrentBlock : null, _forbiddenVolumes);
            _minimumDegrees = 90f * sweep.FindLimit(block.MinimumTurns, _passengerStart, up);
            _maximumDegrees = 90f * sweep.FindLimit(block.MaximumTurns, _passengerStart, up);
            if (_minimumDegrees == 0f && _maximumDegrees == 0f)
            {
                return false;
            }

            _operation = _blocks.TryLockCameraRotation();
            if (_operation == null)
            {
                return false;
            }

            _active = block;
            _activeAxis = index;
            _startPosition = block.transform.position;
            _startRotation = block.transform.rotation;
            _screenCenter = camera.WorldToScreenPoint(_startPosition);
            _previousPointer = pointer;
            _angularSign = Vector3.Dot(camera.transform.forward, _axis) < 0f ? -1f : 1f;
            _targetDegrees = 0f;
            _displayDegrees = 0f;
            _committed = false;
            _blocks.SetBlockPreview(true);
            _history?.Begin(block.transform, _members);
            return true;
        }

        private void UpdateDrag(Vector2 pointer)
        {
            ReadAngle(pointer);
            _displayDegrees = Mathf.MoveTowards(_displayDegrees, _targetDegrees, _active.DegreesPerSecond * Time.deltaTime);
            ApplyPreview(_displayDegrees);
        }

        private void ReadAngle(Vector2 pointer)
        {
            Vector2 from = _previousPointer - _screenCenter;
            Vector2 to = pointer - _screenCenter;
            if (from.sqrMagnitude > 64f && to.sqrMagnitude > 64f)
            {
                float change = Vector2.SignedAngle(from, to) * _angularSign;
                _targetDegrees = Mathf.Clamp(_targetDegrees + change, _minimumDegrees, _maximumDegrees);
            }

            _previousPointer = pointer;
        }

        private void ApplyPreview(float angle)
        {
            Quaternion rotation = Quaternion.AngleAxis(angle, _axis);
            _active.transform.SetPositionAndRotation(_pivot + rotation * (_startPosition - _pivot), rotation * _startRotation);
            if (_riding && _player != null)
            {
                // 回転中に乗客へ適用するのは、中心を基準にした位置の変化だけです。
                _player.transform.position = _pivot + rotation * (_passengerStart - _pivot);
            }
        }

        private void EndDrag(bool commit)
        {
            float angle = commit ? (Mathf.Round(_targetDegrees / 90f) % 4f) * 90f : 0f;
            ApplyPreview(angle);
            if (angle != 0f)
            {
                Vector3 rootPosition = _active.transform.position;
                Quaternion rootRotation = _active.transform.rotation;
                if (!_blocks.SnapGroupToGrid(_active.transform, _members[0]))
                {
                    ApplyPreview(0f);
                    angle = 0f;
                }
                else if (_riding)
                {
                    Quaternion correction = _active.transform.rotation * Quaternion.Inverse(rootRotation);
                    _player.transform.position = _active.transform.position + correction * (_player.transform.position - rootPosition);
                }
            }

            Physics.SyncTransforms();
            if (angle != 0f)
            {
                _committed = true;
                _blocks.RefreshBlocks(_members);
                if (_riding && _player.CurrentSurface is WalkableSurface surface)
                {
                    _alignmentStart = _player.transform.rotation;
                    _alignmentTarget = Quaternion.FromToRotation(_alignmentStart * Vector3.up, surface.Normal) * _alignmentStart;
                    _blocks.SetPlayerUp(surface.Normal);
                    _alignmentElapsed = 0f;
                    _alignmentDuration = _active.PassengerAlignmentTime;
                    if (Quaternion.Angle(_alignmentStart, _alignmentTarget) > 0.001f && IsAligning)
                    {
                        return;
                    }

                    FinishAlignment();
                    return;
                }
            }

            ReleaseOperation();
        }

        private void FinishAlignment()
        {
            if (_player != null)
            {
                _player.transform.rotation = _alignmentTarget;
            }

            ReleaseOperation();
        }

        private void ReleaseOperation()
        {
            _alignmentDuration = 0f;
            _active = null;
            _members = null;
            if (_blocks != null)
            {
                _blocks.SetBlockPreview(false);
            }

            _operation?.Dispose();
            _operation = null;
            _history?.End(_committed);
        }

        private static bool TrySnapAxis(Vector3 direction, out Vector3 axis)
        {
            Vector3Int snapped = Vector3Int.RoundToInt(direction);
            axis = snapped;
            return snapped.sqrMagnitude == 1 && (direction - axis).sqrMagnitude < 0.000001f;
        }

        private static bool WithinHandleArea(UnityCamera camera, BlockDragRotation block, Vector2 cursor)
        {
            Vector3 center = camera.WorldToScreenPoint(block.transform.position);
            return center.z > 0f && ((Vector2)center - cursor).sqrMagnitude <= 108f * 108f;
        }

        private static int FindHandle(UnityCamera camera, BlockDragRotation block, Vector2 cursor, float radius)
        {
            Vector3 center = camera.WorldToScreenPoint(block.transform.position);
            if (!block.isActiveAndEnabled || center.z <= 0f)
            {
                return -1;
            }

            for (int i = 0; i < 3; i++)
            {
                if (block.SupportsAxis(i) && (HandlePosition(center, i) - cursor).sqrMagnitude <= radius * radius)
                {
                    return i;
                }
            }

            return -1;
        }

        // 移動の矢印先端は中心から52pxです。回転ラベルを外側に置き、同一ブロック上で選び分けられるようにします。
        private static Vector2 HandlePosition(Vector2 center, int axis)
        {
            float angle = (axis * 120f + 90f) * Mathf.Deg2Rad;
            return center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 84f;
        }

        private void OnGUI()
        {
            BlockDragRotation target = IsOperating ? _active : _hovered;
            if (Event.current.type != EventType.Repaint || target == null || _blocks == null ||
                !_blocks.TryGetView(out UnityCamera camera, out _) || (_blocks.IsPreviewing && !IsOperating))
            {
                return;
            }

            Vector3 center = IsOperating ? (Vector3)_screenCenter : camera.WorldToScreenPoint(target.transform.position);
            Color previous = GUI.color;
            for (int i = 0; i < 3; i++)
            {
                if (!target.SupportsAxis(i))
                {
                    continue;
                }

                Vector2 point = HandlePosition(center, i);
                GUI.color = IsOperating && i == _activeAxis ? Color.yellow : s_colors[i];
                GUI.Box(new Rect(point.x - HandleSize, Screen.height - point.y - HandleSize, HandleSize * 2f, HandleSize * 2f), s_labels[i]);
            }

            GUI.color = previous;
        }
    }
}

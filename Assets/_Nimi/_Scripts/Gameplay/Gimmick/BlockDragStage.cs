using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityCamera = UnityEngine.Camera;
using AT.Block;
using AT.Player;

namespace AT.Gimmick
{
    /// <summary>ハンドルの表示、排他的なドラッグ操作、スナップと接続更新を担当します。</summary>
    [DisallowMultipleComponent]
    public sealed class BlockDragStage : MonoBehaviour
    {
        private const float HandleLength = 52f;
        private const float HandleHitRadius = 13f;
        private static readonly Color[] s_axisColors = { Color.red, Color.green, Color.cyan };
        private static readonly string[] s_axisNames = { "X", "Y", "Z" };

        [SerializeField] private BlockConnectionStage _blocks;
        [SerializeField] private PlayerClickMovement _player;
        [SerializeField] private StageHistory _history;
        [SerializeField] private BoxCollider[] _forbiddenVolumes;
        [SerializeField, Min(0f)] private float _playerBodyRadius = 0.2f;
        [SerializeField, Min(0f)] private float _playerBodyHeight = 0.7f;

        private BlockDragMovement _hovered;
        private BlockDragMovement _active;
        private BlockAuthoring[] _members;
        private IDisposable _operation;
        private Vector3Int _axis;
        private Vector2 _pointerStart;
        private Vector2 _axisPixels;
        private Vector3 _passengerStart;
        private bool _riding;
        private int _minimumTravel;
        private int _maximumTravel;
        private float _preview;

        public bool IsDragging => _active != null;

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

            EndDrag(commit: false);
            _hovered = null;
        }

        private void Update()
        {
            Mouse mouse = Mouse.current;
            if (_blocks == null || _player == null || mouse == null || !_blocks.TryGetView(out UnityCamera camera, out bool isRotating))
            {
                EndDrag(commit: false);
                _hovered = null;
                return;
            }

            Vector2 cursor = mouse.position.ReadValue();
            if (IsDragging)
            {
                if (!Application.isFocused || (Keyboard.current?.escapeKey.wasPressedThisFrame ?? false))
                {
                    EndDrag(commit: false);
                }
                else if (!mouse.leftButton.isPressed)
                {
                    EndDrag(commit: true);
                }
                else
                {
                    float travel = Vector2.Dot(cursor - _pointerStart, _axisPixels) / _axisPixels.sqrMagnitude;
                    float target = Mathf.Clamp(travel, _minimumTravel, _maximumTravel);
                    _preview = Mathf.MoveTowards(_preview, target, _active.PreviewSpeed * Time.deltaTime);
                    ApplyPreview(_preview);
                }

                return;
            }

            if (isRotating || _player.IsMoving || !camera.pixelRect.Contains(cursor))
            {
                _hovered = null;
                return;
            }

            // ブロックからハンドルへカーソルを運ぶ間も、ハンドルの近くでは表示を維持します。
            if (_hovered == null || !NearHandles(camera, _hovered, cursor))
            {
                _hovered = Physics.Raycast(camera.ScreenPointToRay(cursor), out RaycastHit hit,
                    camera.farClipPlane - camera.nearClipPlane, camera.cullingMask, QueryTriggerInteraction.Ignore)
                    ? hit.collider.GetComponentInParent<BlockDragMovement>() : null;
            }
        }

        private bool ConsumePointer(Vector2 cursor)
        {
            if (IsDragging)
            {
                return true;
            }

            if (_hovered == null || !_blocks.TryGetView(out UnityCamera camera, out bool isRotating) || isRotating)
            {
                return false;
            }

            int nearest = -1;
            float best = HandleHitRadius * HandleHitRadius;
            for (int axis = 0; axis < 3; axis++)
            {
                if (TryHandle(camera, _hovered, axis, out _, out Vector2 end, out _) &&
                    (end - cursor).sqrMagnitude <= best)
                {
                    best = (end - cursor).sqrMagnitude;
                    nearest = axis;
                }
            }

            if (nearest < 0)
            {
                return false;
            }

            TryBegin(_hovered, nearest, camera, cursor);
            return true;
        }

        private bool TryBegin(BlockDragMovement block, int axisIndex, UnityCamera camera, Vector2 cursor)
        {
            if (_player.IsMoving || !TryHandle(camera, block, axisIndex, out _, out _, out _axisPixels))
            {
                return false;
            }

            BlockAuthoring[] members = block.GetComponentsInChildren<BlockAuthoring>();
            _riding = Array.IndexOf(members, _player.CurrentBlock) >= 0;
            if (members.Length == 0 || (_riding && !block.AllowPassenger))
            {
                return false;
            }

            foreach (BlockAuthoring member in members)
            {
                if (!_blocks.TryGetPose(member, out _))
                {
                    return false;
                }
            }

            _operation = _blocks.TryLockCameraRotation();
            if (_operation == null)
            {
                return false;
            }

            _active = block;
            _active.BeginPreview();
            _blocks.SetBlockPreview(true);
            _members = members;
            _pointerStart = cursor;
            _axis = Axis(axisIndex);
            _passengerStart = _player.transform.position;
            _preview = 0f;
            var moving = new List<Vector3Int>();
            var fixedCells = new HashSet<Vector3Int>();
            foreach (BlockAuthoring candidate in _blocks.Blocks)
            {
                if (candidate == null || !_blocks.TryGetPose(candidate, out GridBlockPose pose))
                {
                    continue;
                }

                bool isMoving = Array.IndexOf(members, candidate) >= 0;
                foreach (Vector3Int center in GridOccupancy.EnumerateCenters(candidate, pose))
                {
                    if (isMoving)
                    {
                        moving.Add(center);
                    }
                    else
                    {
                        fixedCells.Add(center);
                    }
                }
            }

            _minimumTravel = -FindLimit(axisIndex, -1, moving, fixedCells);
            _maximumTravel = FindLimit(axisIndex, 1, moving, fixedCells);
            if (_minimumTravel == 0 && _maximumTravel == 0)
            {
                EndDrag(commit: false);
                return false;
            }

            _history?.Begin(block.transform, members, block);
            return true;
        }

        private int FindLimit(int axisIndex, int sign, List<Vector3Int> moving, HashSet<Vector3Int> fixedCells)
        {
            int units = Mathf.Max(0, _active.RangeInDirection(axisIndex, sign));
            int safeTravel = 0;
            Vector3Int direction = sign * _axis;
            // セルごとに検査するため、表示の更新が飛んでも障害物の向こうを確定できません。
            for (int travel = 1; travel <= units; travel++)
            {
                if (IsBlocked(direction, travel, moving, fixedCells))
                {
                    break;
                }

                safeTravel = travel;
            }

            return safeTravel / _active.SnapInterval * _active.SnapInterval;
        }

        private bool IsBlocked(Vector3Int direction, int travel, List<Vector3Int> moving, HashSet<Vector3Int> fixedCells)
        {
            Vector3 shift = direction * travel;
            Bounds playerBody = PlayerBounds(_passengerStart);
            foreach (Vector3Int center in moving)
            {
                if (GridOccupancy.Overlaps(center + (2 * travel) * direction, fixedCells))
                {
                    return true;
                }

                var swept = new Bounds(_blocks.GridOrigin + (Vector3)center * 0.5f + shift - (Vector3)direction * 0.5f,
                    Vector3.one + new Vector3(Mathf.Abs(direction.x), Mathf.Abs(direction.y), Mathf.Abs(direction.z)));
                if ((!_riding && GridOccupancy.Overlaps(swept, playerBody)) || HitsForbiddenVolume(swept))
                {
                    return true;
                }
            }

            if (_riding)
            {
                playerBody.center += shift - (Vector3)direction * 0.5f;
                playerBody.size += new Vector3(Mathf.Abs(direction.x), Mathf.Abs(direction.y), Mathf.Abs(direction.z));
                if (HitsForbiddenVolume(playerBody))
                {
                    return true;
                }

                foreach (Vector3Int center in fixedCells)
                {
                    var bounds = new Bounds(_blocks.GridOrigin + (Vector3)center * 0.5f, Vector3.one);
                    if (GridOccupancy.Overlaps(playerBody, bounds))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private Bounds PlayerBounds(Vector3 feet)
        {
            Vector3Int up = _player.UpDirection;
            Vector3 vertical = new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z));
            Vector3 size = (Vector3.one - vertical) * (2f * _playerBodyRadius) + vertical * _playerBodyHeight;
            return new Bounds(feet + (Vector3)up * (_playerBodyHeight * 0.5f), size);
        }

        private bool HitsForbiddenVolume(Bounds swept)
        {
            if (_forbiddenVolumes != null)
            {
                foreach (BoxCollider volume in _forbiddenVolumes)
                {
                    if (volume != null && volume.enabled && volume.gameObject.activeInHierarchy && GridOccupancy.Overlaps(swept, volume.bounds))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void ApplyPreview(float distance)
        {
            Vector3 shift = (Vector3)_axis * distance;
            _active.PlacePreview(shift);
            if (_riding)
            {
                _player.transform.position = _passengerStart + shift;
            }
        }

        private void EndDrag(bool commit)
        {
            try
            {
                if (_active == null)
                {
                    return;
                }

                int interval = _active.SnapInterval;
                int travel = commit ? Mathf.Clamp(Mathf.RoundToInt(_preview / interval) * interval, _minimumTravel, _maximumTravel) : 0;
                ApplyPreview(travel);
                if (travel != 0)
                {
                    _active.CommitOffset(_active.Offset + travel * _axis);
                    _blocks.RefreshBlocks(_members);
                }

                Physics.SyncTransforms();
                _history?.End(travel != 0);
            }
            finally
            {
                _active = null;
                _members = null;
                if (_operation != null)
                {
                    if (_blocks != null)
                    {
                        _blocks.SetBlockPreview(false);
                    }

                    _operation.Dispose();
                }

                _operation = null;
            }
        }

        private static Vector3Int Axis(int index)
        {
            return index == 0 ? Vector3Int.right : index == 1 ? Vector3Int.up : Vector3Int.forward;
        }

        private static bool TryHandle(UnityCamera camera, BlockDragMovement block, int axis, out Vector2 origin,
            out Vector2 end, out Vector2 projectedAxis)
        {
            Vector3 center = camera.WorldToScreenPoint(block.transform.position);
            origin = center;
            projectedAxis = (Vector2)camera.WorldToScreenPoint(block.transform.position + (Vector3)Axis(axis)) - origin;
            end = origin + projectedAxis.normalized * HandleLength;
            return block.isActiveAndEnabled && block.SupportsAxis(axis) && center.z > 0f && projectedAxis.sqrMagnitude >= 4f;
        }

        private static bool NearHandles(UnityCamera camera, BlockDragMovement block, Vector2 cursor)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                if (TryHandle(camera, block, axis, out Vector2 start, out Vector2 end, out _))
                {
                    Vector2 line = end - start;
                    Vector2 closest = start + line * Mathf.Clamp01(Vector2.Dot(cursor - start, line) / line.sqrMagnitude);
                    if ((closest - cursor).sqrMagnitude <= HandleHitRadius * HandleHitRadius)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || _hovered == null ||
                _blocks == null || !_blocks.TryGetView(out UnityCamera camera, out _))
            {
                return;
            }

            for (int axis = 0; axis < 3; axis++)
            {
                if (TryHandle(camera, _hovered, axis, out Vector2 start, out Vector2 end, out _))
                {
                    DrawHandle(start, end, axis, IsDragging && _axis == Axis(axis));
                }
            }
        }

        private static void DrawHandle(Vector2 start, Vector2 end, int axis, bool selected)
        {
            start.y = Screen.height - start.y;
            end.y = Screen.height - end.y;
            Matrix4x4 previousMatrix = GUI.matrix;
            Color previousColor = GUI.color;
            GUI.color = selected ? Color.yellow : s_axisColors[axis];
            Vector2 line = end - start;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(line.y, line.x) * Mathf.Rad2Deg, start);
            GUI.DrawTexture(new Rect(start.x, start.y - 1f, line.magnitude, 2f), Texture2D.whiteTexture);
            GUI.matrix = previousMatrix;
            GUI.Box(new Rect(end.x - 10f, end.y - 10f, 20f, 20f), s_axisNames[axis]);
            GUI.color = previousColor;
        }
    }
}

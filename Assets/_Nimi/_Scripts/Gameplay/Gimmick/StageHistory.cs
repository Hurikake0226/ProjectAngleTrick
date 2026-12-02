using System.Collections.Generic;
using AT.Block;
using AT.Camera.Core;
using AT.Crystal;
using AT.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AT.Gimmick
{
    /// <summary>確定した操作ごとに、変更したグループとステージの状態を保持します。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)]
    public sealed class StageHistory : MonoBehaviour
    {
        private readonly struct Snapshot
        {
            public readonly Vector3 BlockPosition;
            public readonly Quaternion BlockRotation;
            public readonly Vector3Int Translation;
            public readonly SurfaceId? Surface;
            public readonly Vector3 PlayerPosition;
            public readonly Quaternion PlayerRotation;
            public readonly CameraViewKey View;
            public readonly bool[] Collected;

            public Snapshot(StageHistory history, Record record)
            {
                BlockPosition = record.Group != null ? record.Group.position : default;
                BlockRotation = record.Group != null ? record.Group.rotation : default;
                Translation = record.Movement != null ? record.Movement.Offset : default;
                Surface = history._player.CurrentSurfaceId;
                PlayerPosition = history._player.transform.position;
                PlayerRotation = history._player.transform.rotation;
                View = history._blocks.CurrentView;
                Collected = history._crystals != null ? history._crystals.CaptureCollected() : null;
            }
        }

        private sealed class Record
        {
            public Transform Group;
            public BlockAuthoring[] Members;
            public BlockDragMovement Movement;
            public Snapshot Before;
            public Snapshot After;
        }

        [SerializeField] private BlockConnectionStage _blocks;
        [SerializeField] private PlayerClickMovement _player;
        [SerializeField] private CrystalCollectionStage _crystals;
        [SerializeField, Min(1)] private int _maximumRecords = 100;

        private readonly List<Record> _undo = new();
        private readonly Stack<Record> _redo = new();
        private Record _pending;
        private bool _readyToRecord;

        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        private void OnEnable()
        {
            if (_player != null)
            {
                _player.MovementStarted += BeginWalk;
                _player.MovementFinished += End;
            }
        }

        private void OnDisable()
        {
            if (_player != null)
            {
                _player.MovementStarted -= BeginWalk;
                _player.MovementFinished -= End;
            }

            _pending = null;
            _readyToRecord = false;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.ctrlKey.isPressed)
            {
                return;
            }

            if (keyboard.yKey.wasPressedThisFrame || (keyboard.zKey.wasPressedThisFrame && keyboard.shiftKey.isPressed))
            {
                TryRedo();
            }
            else if (keyboard.zKey.wasPressedThisFrame)
            {
                TryUndo();
            }
        }

        private void LateUpdate()
        {
            if (!_readyToRecord)
            {
                return;
            }

            // CrystalCollectionStage の LateUpdate 後に確定し、着地フレームの取得も同じ操作に含めます。
            _pending.After = new Snapshot(this, _pending);
            _undo.Add(_pending);
            if (_undo.Count > Mathf.Max(1, _maximumRecords))
            {
                _undo.RemoveAt(0);
            }

            _redo.Clear();
            _pending = null;
            _readyToRecord = false;
        }

        private void BeginWalk() => Begin(null, null);

        internal void Begin(Transform group, BlockAuthoring[] members, BlockDragMovement movement = null)
        {
            if (_pending != null || !isActiveAndEnabled || _blocks == null || _player == null || _player.CurrentSurface == null)
            {
                return;
            }

            _pending = new Record { Group = group, Members = members, Movement = movement };
            _pending.Before = new Snapshot(this, _pending);
        }

        internal void End(bool committed)
        {
            _readyToRecord = committed && _pending != null;
            if (!_readyToRecord)
            {
                _pending = null;
            }
        }

        public bool TryUndo()
        {
            if (_undo.Count == 0 || !Restore(_undo[^1], undo: true))
            {
                return false;
            }

            _redo.Push(_undo[^1]);
            _undo.RemoveAt(_undo.Count - 1);
            return true;
        }

        public bool TryRedo()
        {
            if (_redo.Count == 0 || !Restore(_redo.Peek(), undo: false))
            {
                return false;
            }

            _undo.Add(_redo.Pop());
            return true;
        }

        private bool Restore(Record record, bool undo)
        {
            if (_pending != null || _blocks == null || _blocks.IsUpdating || _blocks.IsPreviewing || _player == null || _player.IsMoving)
            {
                return false;
            }

            using ICameraRotationLock operation = _blocks.TryLockCameraRotation();
            if (operation == null)
            {
                return false;
            }

            _blocks.SetBlockPreview(true);
            try
            {
                Snapshot target = undo ? record.Before : record.After;
                RestoreGroup(record, target);
                if (!_player.RestorePose(target.Surface, target.PlayerPosition, target.PlayerRotation))
                {
                    RestoreGroup(record, undo ? record.After : record.Before);
                    return false;
                }

                operation.Commit(target.View);
                _crystals?.RestoreCollected(target.Collected);
                return true;
            }
            finally
            {
                _blocks.SetBlockPreview(false);
            }
        }

        private void RestoreGroup(Record record, Snapshot snapshot)
        {
            if (record.Group == null)
            {
                return;
            }

            record.Group.SetPositionAndRotation(snapshot.BlockPosition, snapshot.BlockRotation);
            if (record.Movement != null)
            {
                record.Movement.CommitOffset(snapshot.Translation);
            }

            Physics.SyncTransforms();
            _blocks.RefreshBlocks(record.Members);
        }
    }
}

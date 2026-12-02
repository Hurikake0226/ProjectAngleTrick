using AT.Block;
using AT.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AT.Gimmick
{
    /// <summary>Editor と Development Build で、操作や接続更新の状態を F3 で表示します。</summary>
    [DisallowMultipleComponent]
    public sealed class StageGimmickDebug : MonoBehaviour
    {
        [SerializeField] private BlockConnectionStage _blocks;
        [SerializeField] private PlayerClickMovement _player;
        [SerializeField] private BlockDragStage _drag;
        [SerializeField] private BlockRotationStage _rotation;
        [SerializeField] private StageHistory _history;

        private bool _visible;
        private float _nextSample;
        private string _text;

        private void Update()
        {
            if (!Application.isEditor && !Debug.isDebugBuild)
            {
                return;
            }

            if (Keyboard.current?.f3Key.wasPressedThisFrame ?? false)
            {
                _visible = !_visible;
                _nextSample = 0f;
            }

            if (!_visible || _blocks == null || _player == null || Time.unscaledTime < _nextSample)
            {
                return;
            }

            _nextSample = Time.unscaledTime + 0.15f;
            string operation = "待機";
            if (_blocks.IsUpdating)
            {
                operation = "接続更新";
            }
            else if (_rotation != null && _rotation.IsOperating)
            {
                operation = _rotation.IsAligning ? "同乗者の姿勢補正" : "ブロック回転";
            }
            else if (_drag != null && _drag.IsDragging)
            {
                operation = "ブロック移動";
            }
            else if (_player.IsMoving)
            {
                operation = "プレイヤー移動";
            }

            _text = $"{operation}  ·  SurfaceId {_player.CurrentSurfaceId}\n" +
                    $"Player Up {_player.UpDirection}  ·  Camera Up {_blocks.CurrentView.Up}\n" +
                    $"CameraViewKey {_blocks.CurrentView.Index}  ·  残り経由点 {_player.RemainingWaypoints}\n" +
                    $"Graph v{_blocks.GraphVersion}  ·  更新面 {_blocks.UpdatedSurfaceCount}\n" +
                    $"全生成 {_blocks.LastBuildMilliseconds:F2} ms  ·  部分更新 {_blocks.LastRefreshMilliseconds:F2} ms\n" +
                    $"経路探索 {_player.LastSearchMilliseconds:F2} ms  ·  Undo {_history?.UndoCount ?? 0}  ·  Redo {_history?.RedoCount ?? 0}";
        }

        private void OnGUI()
        {
            if (_visible && !string.IsNullOrEmpty(_text) && Event.current.type == EventType.Repaint)
            {
                GUI.Box(new Rect(12, 12, 390, 124), _text);
            }
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (_player == null || _blocks == null)
            {
                return;
            }

            Gizmos.color = Color.green;
            Vector3 feet = _player.transform.position;
            Gizmos.DrawRay(feet, (Vector3)_player.UpDirection * 0.7f);
            Gizmos.color = Color.cyan;
            if (_blocks.TryGetView(out UnityEngine.Camera camera, out _))
            {
                Gizmos.DrawRay(camera.transform.position, (Vector3)_blocks.CurrentView.Up);
            }
        }
#endif
    }
}

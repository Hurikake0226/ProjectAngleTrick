using System;
using UnityEngine;

namespace AT.Gimmick
{
    [Flags]
    public enum GridAxes
    {
        X = 1,
        Y = 2,
        Z = 4
    }

    /// <summary>このオブジェクト以下のブロックを、相対配置を保って移動させます。</summary>
    [DisallowMultipleComponent]
    public sealed class BlockDragMovement : MonoBehaviour
    {
        [SerializeField] private GridAxes _axes = GridAxes.X;
        [SerializeField] private Vector3Int _minimumOffset = new Vector3Int(-3, -3, -3);
        [SerializeField] private Vector3Int _maximumOffset = new Vector3Int(3, 3, 3);
        [SerializeField, Min(1)] private int _snapInterval = 1;
        [SerializeField, Min(0.01f)] private float _previewSpeed = 12f;
        [SerializeField] private bool _allowPassenger = true;

        private Vector3 _previewStart;

        public Vector3Int Offset { get; private set; }
        public bool AllowPassenger => _allowPassenger;
        public int SnapInterval => Mathf.Max(1, _snapInterval);
        public float PreviewSpeed => Mathf.Max(0.01f, _previewSpeed);

        internal void BeginPreview()
        {
            // 回転や別のグループ操作の直後も、その時点の位置から平行移動を始めます。
            _previewStart = transform.position;
        }

        public bool SupportsAxis(int axis)
        {
            return (_axes & (GridAxes)(1 << axis)) != 0 &&
                   _minimumOffset[axis] <= Offset[axis] && _maximumOffset[axis] >= Offset[axis];
        }

        public int RangeInDirection(int axis, int sign)
        {
            return sign > 0 ? _maximumOffset[axis] - Offset[axis] : Offset[axis] - _minimumOffset[axis];
        }

        internal void PlacePreview(Vector3 offsetFromCommitted)
        {
            transform.position = _previewStart + offsetFromCommitted;
        }

        internal void CommitOffset(Vector3Int offset)
        {
            Offset = offset;
        }

        private void OnDrawGizmosSelected()
        {
            Vector3 origin = transform.position - (Vector3)Offset;
            for (int axis = 0; axis < 3; axis++)
            {
                if ((_axes & (GridAxes)(1 << axis)) == 0)
                {
                    continue;
                }

                Vector3 direction = Vector3.zero;
                direction[axis] = 1;
                Gizmos.color = axis == 0 ? Color.red : axis == 1 ? Color.green : Color.blue;
                Gizmos.DrawLine(origin + direction * _minimumOffset[axis], origin + direction * _maximumOffset[axis]);
            }
        }
    }
}

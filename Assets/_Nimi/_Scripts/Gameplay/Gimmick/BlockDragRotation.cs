using UnityEngine;

namespace AT.Gimmick
{
    public enum RotationDirection
    {
        Both,
        PositiveOnly,
        NegativeOnly
    }

    /// <summary>このオブジェクト以下を、選んだワールド軸またはローカル軸で一体として回転させます。</summary>
    [DisallowMultipleComponent]
    public sealed class BlockDragRotation : MonoBehaviour
    {
        [SerializeField] private GridAxes _axes = GridAxes.X | GridAxes.Y | GridAxes.Z;
        [SerializeField] private bool _localAxes;
        [SerializeField] private RotationDirection _direction;
        [SerializeField] private Transform _pivot;
        [SerializeField] private Vector3 _localPivotOffset = Vector3.down * 0.5f;
        [SerializeField, Range(1, 4)] private int _quarterTurnLimit = 1;
        [SerializeField, Min(1f)] private float _degreesPerSecond = 360f;
        [SerializeField] private bool _allowPassenger = true;
        [SerializeField, Min(0f)] private float _passengerAlignmentTime = 0.2f;

        public Vector3 Pivot => _pivot != null ? _pivot.position : transform.TransformPoint(_localPivotOffset);
        public int MinimumTurns => _direction == RotationDirection.PositiveOnly ? 0 : -TurnLimit;
        public int MaximumTurns => _direction == RotationDirection.NegativeOnly ? 0 : TurnLimit;
        public float DegreesPerSecond => Mathf.Max(1f, _degreesPerSecond);
        public bool AllowPassenger => _allowPassenger;
        public float PassengerAlignmentTime => Mathf.Max(0f, _passengerAlignmentTime);
        private int TurnLimit => Mathf.Clamp(_quarterTurnLimit, 1, 4);

        public bool SupportsAxis(int index) => (_axes & (GridAxes)(1 << index)) != 0;

        public Vector3 WorldAxis(int index)
        {
            Vector3 axis = Vector3.zero;
            axis[index] = 1f;
            return _localAxes ? transform.TransformDirection(axis) : axis;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(Pivot, 0.08f);
            for (int i = 0; i < 3; i++)
            {
                if (SupportsAxis(i))
                {
                    Gizmos.color = i == 0 ? Color.red : i == 1 ? Color.green : Color.blue;
                    Vector3 axis = WorldAxis(i) * 0.6f;
                    Gizmos.DrawLine(Pivot - axis, Pivot + axis);
                }
            }
        }
    }
}

using AT.Block;
using UnityEngine;

namespace AT.Gimmick
{
    /// <summary>曲面の形状と通過時の設定です。ローカル +Y の入口から +Z に向かって入ります。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BlockAuthoring))]
    public sealed class CurveBlockSettings : MonoBehaviour
    {
        [SerializeField] private bool _outer;
        [SerializeField, Min(1)] private int _radius = 1;
        [SerializeField, Min(1)] private int _width = 1;
        [SerializeField, Range(8, 64)] private int _segments = 24;
        [SerializeField] private Material _material;
        [SerializeField] private PassageDirection _direction;
        [SerializeField, Min(0.01f)] private float _speedMultiplier = 1f;
        [SerializeField] private bool _alignCamera = true;
        [SerializeField, HideInInspector] private Transform _generated;

        public bool Outer => _outer;
        public int Radius => Mathf.Max(1, _radius);
        public int Width => Mathf.Max(1, _width);
        public int Segments => Mathf.Clamp(_segments, 8, 64);
        public Material Material => _material;
        public PassageDirection Direction => _direction;
        public float SpeedMultiplier => Mathf.Max(0.01f, _speedMultiplier);
        public bool AlignCamera => _alignCamera;
        public Transform Generated => _generated;
        public Vector3 Entrance => Vector3.right * ((Width - 1) * 0.5f);
        public Vector3 Center => Entrance + Vector3.up * (Outer ? -Radius : Radius);
        public Vector3 Axis => Outer ? Vector3.right : Vector3.left;
        public Vector3 Exit => Center + Quaternion.AngleAxis(90f, Axis) * (Entrance - Center);

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.5f, 0f);
            Vector3 previous = transform.TransformPoint(Entrance);
            for (int i = 1; i <= Segments; i++)
            {
                Quaternion rotation = Quaternion.AngleAxis(90f * i / Segments, Axis);
                Vector3 point = transform.TransformPoint(Center + rotation * (Entrance - Center));
                Gizmos.DrawLine(previous, point);
                previous = point;
            }

            Gizmos.DrawSphere(transform.TransformPoint(Entrance), 0.06f);
            Gizmos.DrawSphere(transform.TransformPoint(Exit), 0.06f);
        }
    }
}

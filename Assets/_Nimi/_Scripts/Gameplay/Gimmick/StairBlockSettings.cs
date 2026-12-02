using UnityEngine;
using AT.Block;

namespace AT.Gimmick
{
    /// <summary>階段の形状と通行設定です。Inspector からモデルと接続点を再生成します。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BlockAuthoring))]
    public sealed class StairBlockSettings : MonoBehaviour
    {
        [SerializeField, Min(1)] private int _width = 1;
        [SerializeField, Min(1)] private int _length = 1;
        [SerializeField, Min(1)] private int _rise = 1;
        [SerializeField, Min(1)] private int _steps = 4;
        [SerializeField] private Material _material;
        [SerializeField] private PassageDirection _direction;
        [SerializeField, Min(0.01f)] private float _speedMultiplier = 0.8f;
        [SerializeField, HideInInspector] private Transform _generated;

        public int Width => Mathf.Max(1, _width);
        public int Length => Mathf.Max(1, _length);
        public int Rise => Mathf.Max(1, _rise);
        public int Steps => Mathf.Max(1, _steps);
        public Material Material => _material;
        public PassageDirection Direction => _direction;
        public float SpeedMultiplier => Mathf.Max(0.01f, _speedMultiplier);
        public Transform Generated => _generated;

        private void OnDrawGizmosSelected()
        {
            float x = (Width - 1) * 0.5f;
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(transform.TransformPoint(new Vector3(x, 0f, -0.5f)), 0.08f);
            Gizmos.DrawSphere(transform.TransformPoint(new Vector3(x, Rise, Length + 1.5f)), 0.08f);
        }
    }
}

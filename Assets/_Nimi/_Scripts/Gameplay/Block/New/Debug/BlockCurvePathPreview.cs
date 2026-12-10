using UnityEngine;

namespace AT.Block.New
{
    /// <summary>
    /// カーブの円弧を設定し、プレイヤーの移動と Gizmos に同じ軌跡を提供します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlockCurvePathPreview : MonoBehaviour
    {
        // 円弧の長さを角度から求められるよう、両端が同じ半径にあるかを確認します。
        private const float RadiusTolerance = 0.001f;

        // 向きが同じ点や正反対の点からは、通る円弧を一つに決められません。
        private const float MinimumArcAngle = 0.1f;

        // Sceneビューで円弧として見えるよう、線分に分割して描きます。
        private const int ArcSegments = 24;

        // 始点・終点を含む5か所に上方向を表示し、傾きの変化を確認できるようにします。
        private const int UpGuideIntervals = 4;

        // 黄色の線を曲面から見分けられる長さにします。
        private const float UpGuideLength = 0.22f;

        // カーブの両端を、シーンに置いてある接続点で指定します。
        [SerializeField] private Transform _startMarker;
        [SerializeField] private Transform _endMarker;

        // 円弧の中心を、このコンポーネントを付けたブロックのローカル座標で指定します。
        [SerializeField] private Vector3 _localArcCenter;

        // 内周では、プレイヤーの上方向が円弧の中心を向きます。
        [SerializeField] private bool _isInnerCurve;

        /// <summary>通過開始時にワールド座標で確定する、向き付きの円弧です。</summary>
        public readonly struct Arc
        {
            // 移動中は同じ形を使えるよう、座標と法線の符号を値として保持します。
            private readonly Vector3 _center;
            private readonly Vector3 _startOffset;
            private readonly Vector3 _endOffset;
            private readonly float _upSign;

            /// <summary>円弧を進む距離を、移動時間の計算に使います。</summary>
            public float Length { get; }

            /// <summary>この向きでの入口です。</summary>
            public Vector3 Start => _center + _startOffset;

            /// <summary>この向きでの出口です。</summary>
            public Vector3 End => _center + _endOffset;

            /// <summary>入口でプレイヤーを立たせる方向です。</summary>
            public Vector3 StartUp => _startOffset.normalized * _upSign;

            /// <summary>出口でプレイヤーを立たせる方向です。</summary>
            public Vector3 EndUp => _endOffset.normalized * _upSign;

            /// <summary>入口で円弧に入っていく向きです。</summary>
            public Vector3 StartTangent => Vector3.Cross(PlaneAxis, _startOffset).normalized;

            /// <summary>出口から次の経路へ進んでいく向きです。</summary>
            public Vector3 EndTangent => Vector3.Cross(PlaneAxis, _endOffset).normalized;

            /// <summary>開始側の半径から終了側の半径へ回る、円弧の軸です。</summary>
            private Vector3 PlaneAxis => Vector3.Cross(_startOffset.normalized, _endOffset.normalized).normalized;

            /// <summary>計算済みの円弧の形と長さを、移動や表示に渡せるように保持します。</summary>
            internal Arc(Vector3 center, Vector3 startOffset, Vector3 endOffset, float upSign, float length)
            {
                _center = center;
                _startOffset = startOffset;
                _endOffset = endOffset;
                _upSign = upSign;
                Length = length;
            }

            /// <summary>同じ曲面を、反対の端からたどれる円弧として返します。</summary>
            public Arc Reversed()
            {
                return new Arc(_center, _endOffset, _startOffset, _upSign, Length);
            }

            /// <summary>0から1の進行率に対応する足元の位置と上方向を求めます。</summary>
            public void Evaluate(float progress, out Vector3 position, out Vector3 up)
            {
                // 半径ベクトルを回すことで、両端を結ぶ直線の内側へ入り込むのを避けます。
                Vector3 offset = Vector3.Slerp(_startOffset, _endOffset, progress);
                position = _center + offset;
                up = offset.normalized * _upSign;
            }
        }

        /// <summary>両端と中心の指定から、移動と表示に使う円弧を作ります。</summary>
        public bool TryGetArc(out Arc arc)
        {
            arc = default;
            if (_startMarker == null || _endMarker == null)
            {
                return false;
            }

            Vector3 center = transform.TransformPoint(_localArcCenter);
            Vector3 startOffset = _startMarker.position - center;
            Vector3 endOffset = _endMarker.position - center;
            float startRadius = startOffset.magnitude;
            float endRadius = endOffset.magnitude;

            if (startRadius <= RadiusTolerance || endRadius <= RadiusTolerance ||
                Mathf.Abs(startRadius - endRadius) > RadiusTolerance)
            {
                return false;
            }

            float angle = Vector3.Angle(startOffset, endOffset);
            if (angle <= MinimumArcAngle || angle >= 180f - MinimumArcAngle)
            {
                return false;
            }

            float radius = (startRadius + endRadius) * 0.5f;
            float length = radius * angle * Mathf.Deg2Rad;
            arc = new Arc(center, startOffset, endOffset, _isInnerCurve ? -1f : 1f, length);
            return true;
        }

        /// <summary>足元の経路を水色、プレイヤーの上方向を黄色で表示します。</summary>
        private void OnDrawGizmos()
        {
            if (!TryGetArc(out Arc arc))
            {
                return;
            }

            Color previousColor = Gizmos.color;
            Gizmos.color = Color.cyan;
            Vector3 previousPoint = arc.Start;

            for (int segment = 1; segment <= ArcSegments; segment++)
            {
                arc.Evaluate((float)segment / ArcSegments, out Vector3 point, out _);
                Gizmos.DrawLine(previousPoint, point);
                previousPoint = point;
            }

            Gizmos.color = Color.yellow;
            for (int guide = 0; guide <= UpGuideIntervals; guide++)
            {
                arc.Evaluate((float)guide / UpGuideIntervals, out Vector3 point, out Vector3 up);
                Gizmos.DrawLine(point, point + up * UpGuideLength);
            }

            Gizmos.color = previousColor;
        }
    }
}

using System;

using UnityEngine;

namespace AT.Block.New
{
    /// <summary>
    /// 開始視点で2点の投影を比較し、他の点が重なっているか確認します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BlockConnectionProjectionDebug : MonoBehaviour
    {
        // 実際にゲーム画面を描画している平行投影カメラです。
        [SerializeField] private UnityEngine.Camera _viewCamera;

        // 位置の差を測る基準となる接続点です。
        [SerializeField] private Transform _firstPoint;

        // 基準点と比較する接続点です。
        [SerializeField] private Transform _secondPoint;

        // 同じ場所に重なっていないか確認する、他の接続点です。
        [SerializeField] private Transform[] _otherPoints = Array.Empty<Transform>();

        /// <summary>
        /// 2点の座標差と、錯視の候補を保留する原因になった接続点を表示します。
        /// </summary>
        [ContextMenu("2点の投影を確認")]
        private void CheckProjection()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("Play Modeで開始視点を表示してから実行してください。", this);
                return;
            }

            if (_viewCamera == null || _firstPoint == null || _secondPoint == null)
            {
                Debug.LogWarning("View Camera、First Point、Second Pointを設定してください。", this);
                return;
            }

            if (!_viewCamera.orthographic)
            {
                Debug.LogWarning("今回の計算には平行投影のカメラを指定してください。", this);
                return;
            }

            Vector3 worldDelta = _secondPoint.position - _firstPoint.position;
            Quaternion worldToCameraRotation = Quaternion.Inverse(_viewCamera.transform.rotation);
            Vector3 cameraDelta = worldToCameraRotation * worldDelta;

            bool sameProjection = IsSameProjection(cameraDelta);
            bool differentWorldPosition = worldDelta != Vector3.zero;
            Transform overlappingPoint = sameProjection
                ? FindAnotherOverlappingPoint(worldToCameraRotation)
                : null;
            bool isOpticalCandidate = sameProjection && differentWorldPosition && overlappingPoint == null;

            Debug.Log(
                $"カメラ基準の差（横、縦、奥行き）= " +
                $"({cameraDelta.x:F6}, {cameraDelta.y:F6}, {cameraDelta.z:F6})\n" +
                $"投影位置が一致 = {sameProjection}、3Dで別の位置 = {differentWorldPosition}\n" +
                $"他にも重なる点がある = {overlappingPoint != null}、錯視の候補 = {isOpticalCandidate}",
                this);

            if (overlappingPoint != null)
            {
                Debug.Log("この接続点も同じ画面位置に見えるため、錯視の候補を保留します。", overlappingPoint);
            }
        }

        /// <summary>
        /// 入力した追加の接続点から、元の2点のどちらかと重なる点を探します。
        /// </summary>
        private Transform FindAnotherOverlappingPoint(Quaternion worldToCameraRotation)
        {
            foreach (Transform point in _otherPoints)
            {
                if (point == null || point == _firstPoint || point == _secondPoint)
                {
                    continue;
                }

                Vector3 deltaFromFirst = worldToCameraRotation * (point.position - _firstPoint.position);
                Vector3 deltaFromSecond = worldToCameraRotation * (point.position - _secondPoint.position);

                // 誤差の境目にあるときも、どちらか片方に重なる点は候補の数に含めます。
                if (IsSameProjection(deltaFromFirst) || IsSameProjection(deltaFromSecond))
                {
                    return point;
                }
            }

            return null;
        }

        /// <summary>
        /// 奥行きを除いた座標差から、平行投影で同じ位置に見えるか判定します。
        /// </summary>
        private static bool IsSameProjection(Vector3 cameraDelta)
        {
            return new Vector3(cameraDelta.x, cameraDelta.y, 0f) == Vector3.zero;
        }
    }
}

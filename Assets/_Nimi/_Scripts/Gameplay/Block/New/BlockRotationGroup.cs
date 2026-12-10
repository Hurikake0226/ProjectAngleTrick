using System.Collections.Generic;

using UnityEngine;

namespace AT.Block.New
{
    /// <summary>複数のブロックを、指定された中心の周りでまとめてY軸回転させます。</summary>
    [DisallowMultipleComponent]
    public sealed class BlockRotationGroup : MonoBehaviour
    {
        // 通常接続で使う床と辺の向きを、グリッドの方向に揃える単位です。
        private const float DegreesPerStep = 90f;

        // このTransformのワールド位置を、全メンバーの共通の回転中心に使います。
        [SerializeField] private Transform _rotationCenter;

        // 回転させるブロック本体です。それぞれのPivotと接続点も一緒に回ります。
        [SerializeField] private BlockAuthoring[] _members;

        // 開始角度からマイナス側に回転できる90度刻みの数です。
        [SerializeField, Min(0)] private int _negativeSteps = 1;

        // 開始角度からプラス側に回転できる90度刻みの数です。
        [SerializeField, Min(0)] private int _positiveSteps = 1;

        // 位置追尾や親の移動に影響されないよう、回転中心のワールド位置を開始時に保持します。
        private Vector3 _centerPosition;

        // 検証を済ませたブロックと、その回転前の姿勢を保持します。
        private MemberStart[] _starts;

        // 開始時を0とした、現在の確定角度のステップ数です。
        private int _currentStep;

        // 回転後にプレイヤーの歩行用接続と遮蔽を更新するステージです。
        private BlockConnectionStage _stage;

        /// <summary>回転を何度繰り返しても、開始時の姿勢から計算できるように保持します。</summary>
        private readonly struct MemberStart
        {
            /// <summary>位置と向きの両方を更新する、ブロック本体のTransformです。</summary>
            public Transform BlockTransform { get; }

            /// <summary>回転中心からの位置を計算する基準になる、開始時のワールド座標です。</summary>
            public Vector3 Position { get; }

            /// <summary>回転量を加える前の、開始時のワールド回転です。</summary>
            public Quaternion Rotation { get; }

            /// <summary>ブロックの初期姿勢を、現在のTransformから読み取ります。</summary>
            public MemberStart(Transform blockTransform)
            {
                BlockTransform = blockTransform;
                Position = blockTransform.position;
                Rotation = blockTransform.rotation;
            }
        }

        /// <summary>最初に設定を検証し、全メンバーの初期姿勢と回転中心を記録します。</summary>
        private void Awake()
        {
            if (_rotationCenter == null || _members == null || _members.Length == 0)
            {
                Debug.LogWarning("Rotation Center と Members を設定してください。", this);
                return;
            }

            var starts = new MemberStart[_members.Length];
            var assigned = new HashSet<BlockAuthoring>();
            for (int i = 0; i < _members.Length; i++)
            {
                BlockAuthoring member = _members[i];
                if (member == null || !assigned.Add(member))
                {
                    Debug.LogWarning("Members には、重複しないブロックを全枠に指定してください。", this);
                    return;
                }

                starts[i] = new MemberStart(member.transform);
            }

            _centerPosition = _rotationCenter.position;
            _starts = starts;
            _stage = GetComponentInParent<BlockConnectionStage>();
        }

        /// <summary>Play Modeでプラス方向の回転を1ステップ確認します。</summary>
        [ContextMenu("確認用 Y軸に +90° 回転")]
        private void TestPositiveStep()
        {
            TryApplyStep(1);
        }

        /// <summary>Play Modeでマイナス方向の回転を1ステップ確認します。</summary>
        [ContextMenu("確認用 Y軸に -90° 回転")]
        private void TestNegativeStep()
        {
            TryApplyStep(-1);
        }

        /// <summary>許可した角度範囲内で姿勢を変え、ブロックの位置が確定した後にステージを更新します。</summary>
        private void TryApplyStep(int direction)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || _starts == null)
            {
                return;
            }

            int nextStep = Mathf.Clamp(_currentStep + direction, -_negativeSteps, _positiveSteps);
            if (nextStep == _currentStep)
            {
                return;
            }

            // 複数のY軸角度を足し続けず、開始時から何度回ったかを毎回求めます。
            Quaternion turn = Quaternion.AngleAxis(nextStep * DegreesPerStep, Vector3.up);
            foreach (MemberStart start in _starts)
            {
                Vector3 offset = start.Position - _centerPosition;
                Vector3 position = _centerPosition + turn * offset;
                Quaternion rotation = turn * start.Rotation;
                start.BlockTransform.SetPositionAndRotation(position, rotation);
            }

            _currentStep = nextStep;
            Physics.SyncTransforms();
            if (_stage != null)
            {
                _stage.RefreshAfterBlockMoved();
            }
        }
    }
}


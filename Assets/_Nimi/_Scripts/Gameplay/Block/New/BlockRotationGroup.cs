using System.Collections.Generic;

using UnityEngine;

using UnityCamera = UnityEngine.Camera;

namespace AT.Block.New
{
    /// <summary>複数のブロックを、指定された中心とワールド軸の周りでまとめて回転させます。</summary>
    [DisallowMultipleComponent]
    public sealed class BlockRotationGroup : MonoBehaviour
    {
        /// <summary>グループが回るワールド軸です。既存グループの既定値はYです。</summary>
        private enum RotationAxis
        {
            // 水平な床を平面内で回します。
            Y = 0,

            // ワールドのX軸を中心に床を傾けます。
            X,

            // ワールドのZ軸を中心に床を傾けます。
            Z
        }

        // 通常接続で使う床と辺の向きを、グリッドの方向に揃える単位です。
        private const float DegreesPerStep = 90f;

        // 1周ぶんのステップ数と角度です。無制限回転の角度を1周以内に保つために使います。
        private const int StepsPerTurn = 4;
        private const float DegreesPerTurn = StepsPerTurn * DegreesPerStep;

        // マウスが中心のすぐそばにあるとき、不安定な角度を使わないための距離です。
        private const float MinPointerRadiusSquared = 0.000001f;

        // 目標まで回せない場合、衝突の手前までに絞り込む回数です。
        private const int PreviewSearchSteps = 10;

        // ギズモは90度ごとにこの本数の線で円弧を描きます。
        private const int GizmoSegmentsPerStep = 12;

        // 回転中心、停止候補、確定位置を区別して見せるための大きさです。
        private const float CenterMarkerRadius = 0.16f;
        private const float StopMarkerRadius = 0.085f;
        private const float FacingMarkerLength = 0.35f;

        // 回転面の法線になるワールド軸を選びます。
        [SerializeField] private RotationAxis _rotationAxis = RotationAxis.Y;

        // このTransformのワールド位置を、全メンバーの共通の回転中心に使います。
        [SerializeField] private Transform _rotationCenter;

        // 回転させるブロック本体です。それぞれのPivotと接続点も一緒に回ります。
        [SerializeField] private BlockAuthoring[] _members;

        // オンにしたグループは、衝突がなければ両方向へ何周でも回せます。
        [SerializeField] private bool _unlimitedRotation;

        // 無制限回転がオフのとき、開始角度からマイナス側に回転できる90度刻みの数です。
        [SerializeField, Min(0)] private int _negativeSteps = 1;

        // 無制限回転がオフのとき、開始角度からプラス側に回転できる90度刻みの数です。
        [SerializeField, Min(0)] private int _positiveSteps = 1;

        // 位置追尾や親の移動に影響されないよう、回転中心のワールド位置を開始時に保持します。
        private Vector3 _centerPosition;

        // プレイ開始時の軸です。途中でInspectorを編集しても、姿勢計算の基準が変わらないよう保持します。
        private Vector3 _axisDirection;

        // 検証を済ませたブロックと、その回転前の姿勢を保持します。
        private MemberStart[] _starts;

        // 初期化で検証したメンバーです。自身のグループは、相対位置が変わらないため衝突相手から除外します。
        private HashSet<BlockAuthoring> _rotatingBlocks;

        // 同じ本体の側面を別の障害物と扱わないようにし、どの面に立っていても同乗を判定します。
        private HashSet<GameObject> _rotatingBodies;

        // 現在の確定角度です。無制限回転では同じ向きになるステップを0～3に揃えます。
        private int _currentStep;

        // 回転後にプレイヤーの歩行用接続と遮蔽を更新するステージです。
        private BlockConnectionStage _stage;

        // 1回のドラッグ中は、同じカメラと登録済みブロックの一覧を使います。
        private UnityCamera _dragCamera;
        private IReadOnlyList<BlockAuthoring> _stageBlocks;

        // 乗っていないPlayerも、回転する足場がぶつかる相手として調べます。
        private Transform _player;
        private Bounds _playerBodyBounds;

        // 回転面と、その上で最後にマウスが指した方向です。
        private Plane _dragPlane;
        private Vector3 _lastPointerDirection;

        // 初期姿勢から数えた、ドラッグ中の角度です。確定前は90度刻みの途中も取ります。
        private float _previewAngle;

        // 最後のマウス移動が障害物で止められたかを、Sceneビューの表示に使います。
        private bool _previewBlocked;

        // グループに乗っているPlayerの位置を、確定角度からの変位で更新するため保持します。
        private Transform _rider;
        private Vector3 _riderStartPosition;

        // ドラッグ中断時は元の向きに復帰させるため、開始時の向きを保持します。
        private Quaternion _riderStartRotation;

        // X・Z軸回転では、開始時点で床の上方向と揃えた姿勢を一緒に回します。
        private Quaternion _riderAlignedRotation;

        /// <summary>Inspectorで選んだワールド軸を、回転計算に使う単位ベクトルへ変換します。</summary>
        private Vector3 ConfiguredAxis => _rotationAxis switch
        {
            RotationAxis.X => Vector3.right,
            RotationAxis.Z => Vector3.forward,
            _ => Vector3.up
        };

        /// <summary>このグループが1回のドラッグを処理しているときに true になります。</summary>
        public bool IsDragging { get; private set; }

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
            var bodies = new HashSet<GameObject>();
            for (int i = 0; i < _members.Length; i++)
            {
                BlockAuthoring member = _members[i];
                if (member == null || !bodies.Add(member.gameObject))
                {
                    Debug.LogWarning("Members には、ブロック本体ごとに1つずつ指定してください。", this);
                    return;
                }

                assigned.Add(member);
                starts[i] = new MemberStart(member.transform);
            }

            _centerPosition = _rotationCenter.position;
            _axisDirection = ConfiguredAxis;
            _starts = starts;
            _rotatingBlocks = assigned;
            _rotatingBodies = bodies;
            _stage = GetComponentInParent<BlockConnectionStage>();
        }

        /// <summary>無効化によって操作が中断されたら、確定済みの角度に戻します。</summary>
        private void OnDisable()
        {
            CancelDrag();
        }

        /// <summary>最初のマウス位置を回転面に投影し、回転の基準方向を記録します。</summary>
        internal bool TryBeginDrag(
            UnityCamera camera, Vector2 pressPosition, BlockAuthoring handle,
            BlockAuthoring riderBlock, Transform player, Bounds playerBodyBounds)
        {
            if (!isActiveAndEnabled || IsDragging || _starts == null || _stage == null ||
                !_stage.IsVisibilityReady || handle == null || !_rotatingBodies.Contains(handle.gameObject) ||
                !MembersAreAvailable())
            {
                return false;
            }

            _dragPlane = new Plane(_axisDirection, _centerPosition);
            if (!TryGetPointerDirection(camera, pressPosition, out _lastPointerDirection))
            {
                return false;
            }

            _dragCamera = camera;
            _stageBlocks = _stage.Blocks;
            _player = player;
            _playerBodyBounds = playerBodyBounds;
            _previewAngle = _currentStep * DegreesPerStep;
            _previewBlocked = false;
            _rider = riderBlock != null && _rotatingBodies.Contains(riderBlock.gameObject) ? player : null;
            if (_rider != null)
            {
                _riderStartPosition = _rider.position;
                _riderStartRotation = _rider.rotation;
                _riderAlignedRotation = _riderStartRotation;
                if (_axisDirection != Vector3.up && riderBlock.Pivot != null)
                {
                    Quaternion align = Quaternion.FromToRotation(_rider.up, riderBlock.Pivot.up);
                    _riderAlignedRotation = align * _riderStartRotation;
                }
            }

            IsDragging = true;
            return true;
        }

        /// <summary>マウスの方向の差から、衝突を通過しない範囲でプレビューを進めます。</summary>
        internal void DragTo(Vector2 pointerPosition)
        {
            if (!IsDragging)
            {
                return;
            }

            if (_dragCamera == null || !MembersAreAvailable())
            {
                CancelDrag();
                return;
            }

            if (!TryGetPointerDirection(_dragCamera, pointerPosition, out Vector3 pointerDirection))
            {
                return;
            }

            float angleDelta = Vector3.SignedAngle(_lastPointerDirection, pointerDirection, _axisDirection);
            _lastPointerDirection = pointerDirection;
            float delta = angleDelta;
            if (!_unlimitedRotation)
            {
                float target = Mathf.Clamp(
                    _previewAngle + angleDelta,
                    -_negativeSteps * DegreesPerStep, _positiveSteps * DegreesPerStep);
                delta = target - _previewAngle;
            }

            if (delta != 0f)
            {
                _previewBlocked = !IsPreviewPathClear(delta);
            }

            if (delta != 0f && _previewBlocked)
            {
                // 通過できる割合と通過できない割合の間を二分して、安全側の角度を求めます。
                float clear = 0f;
                float blocked = 1f;
                for (int i = 0; i < PreviewSearchSteps; i++)
                {
                    float middle = (clear + blocked) * 0.5f;
                    if (IsPreviewPathClear(delta * middle))
                    {
                        clear = middle;
                    }
                    else
                    {
                        blocked = middle;
                    }
                }

                delta *= clear;
            }

            _previewAngle += delta;
            if (_unlimitedRotation)
            {
                // 衝突判定が済んだ回転量だけを適用し、表示中の角度を0～360度に収めます。
                _previewAngle = Mathf.Repeat(_previewAngle, DegreesPerTurn);
            }

            ApplyAngle(_previewAngle);
        }

        /// <summary>到達できる90度刻みに揃え、確定角度が変わったかを返します。</summary>
        internal bool CommitDrag()
        {
            if (!IsDragging)
            {
                return false;
            }

            if (!MembersAreAvailable())
            {
                CancelDrag();
                return false;
            }

            bool moved = ApplyCommittedStep(GetReleaseStep());
            FinishDrag();
            return moved;
        }

        /// <summary>ボタンを離したときの確定角度を求めます。緑のギズモにも同じ結果を使います。</summary>
        private int GetReleaseStep()
        {
            float step = _previewAngle / DegreesPerStep;
            int nearest = Mathf.RoundToInt(step);
            if (!_unlimitedRotation)
            {
                nearest = Mathf.Clamp(nearest, -_negativeSteps, _positiveSteps);
            }

            // 359度から0度に揃える場合は、この時点では360度として扱い、1度だけ回して調べます。
            float snapDelta = nearest * DegreesPerStep - _previewAngle;
            if (IsPreviewPathClear(snapDelta))
            {
                return nearest;
            }

            // 最寄りの刻みへ届かなければ、現在角度を挟む反対側の刻みを試します。
            int other = snapDelta > 0f ? Mathf.FloorToInt(step) : Mathf.CeilToInt(step);
            return IsPreviewPathClear(other * DegreesPerStep - _previewAngle) ? other : _currentStep;
        }

        /// <summary>プレビューだけを取り消し、ブロックと同乗者を最後に確定した姿勢に戻します。</summary>
        internal void CancelDrag()
        {
            if (!IsDragging)
            {
                return;
            }

            ApplyAngle(_currentStep * DegreesPerStep);
            if (_rider != null)
            {
                _rider.rotation = _riderStartRotation;
            }

            FinishDrag();
        }

        /// <summary>プレイ中にメンバーが無効化されたとき、グループとして操作を続けられるか調べます。</summary>
        private bool MembersAreAvailable()
        {
            foreach (BlockAuthoring member in _rotatingBlocks)
            {
                if (member == null || !member.isActiveAndEnabled)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>マウスの画面座標から、回転軸に直交する面上で中心を起点とする方向を求めます。</summary>
        private bool TryGetPointerDirection(UnityCamera camera, Vector2 pointerPosition, out Vector3 direction)
        {
            Ray ray = camera.ScreenPointToRay(pointerPosition);
            direction = Vector3.zero;
            if (!_dragPlane.Raycast(ray, out float distance))
            {
                return false;
            }

            direction = ray.GetPoint(distance) - _centerPosition;
            return direction.sqrMagnitude >= MinPointerRadiusSquared;
        }

        /// <summary>表示中の姿勢から指定量だけ回る経路について、衝突判定を使います。</summary>
        private bool IsPreviewPathClear(float delta)
        {
            return delta == 0f || (BlockRotationCollision.FindBlocker(
                _rotatingBlocks, _rotatingBodies, _stageBlocks, _centerPosition, _axisDirection, delta) == null &&
                IsPlayerPathClear(delta));
        }

        /// <summary>Playerが同乗しているかに応じて、動く箱と止まっている箱を選びます。</summary>
        private bool IsPlayerPathClear(float delta)
        {
            if (_player == null)
            {
                return true;
            }

            bool turnsWithFloor = _rider != null && _axisDirection != Vector3.up;
            Quaternion rotation = _player.rotation;
            if (turnsWithFloor)
            {
                float relativeAngle = _previewAngle - _currentStep * DegreesPerStep;
                rotation = Quaternion.AngleAxis(relativeAngle, _axisDirection) * _riderAlignedRotation;
            }

            var playerBox = BlockDragLimits.CreatePlayerBox(_player, _playerBodyBounds, rotation);
            if (_rider == null)
            {
                foreach (BlockAuthoring member in _rotatingBlocks)
                {
                    if (BlockDragLimits.TryGetBox(member, out var box) &&
                        !BlockRotationCollision.IsSweepClear(box, playerBox, _centerPosition, _axisDirection, delta))
                    {
                        return false;
                    }
                }

                return true;
            }

            // Y軸で同乗するPlayerは向きを保ちます。体の中心と足元のずれを、回転中心にも加えます。
            Vector3 playerOrbitCenter = turnsWithFloor
                ? _centerPosition
                : _centerPosition + (playerBox.Center - _player.position);

            foreach (BlockAuthoring obstacle in _stageBlocks)
            {
                if (obstacle != null && !_rotatingBodies.Contains(obstacle.gameObject) &&
                    BlockDragLimits.TryGetBox(obstacle, out var box) &&
                    !BlockRotationCollision.IsSweepClear(
                        playerBox, box, playerOrbitCenter, _axisDirection, delta, turnsWithFloor))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>操作で使っていた参照を解放して、次のドラッグを受け付けます。</summary>
        private void FinishDrag()
        {
            IsDragging = false;
            _rider = null;
            _player = null;
            _dragCamera = null;
            _stageBlocks = null;
        }

        /// <summary>Play Modeでプラス方向の回転を1ステップ確認します。</summary>
        [ContextMenu("確認用 +90° 回転")]
        private void TestPositiveStep()
        {
            TryApplyStep(1);
        }

        /// <summary>Play Modeでマイナス方向の回転を1ステップ確認します。</summary>
        [ContextMenu("確認用 -90° 回転")]
        private void TestNegativeStep()
        {
            TryApplyStep(-1);
        }

        /// <summary>許可した角度範囲内で姿勢を変え、ブロックの位置が確定した後にステージを更新します。</summary>
        private void TryApplyStep(int direction)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || IsDragging ||
                _starts == null || !MembersAreAvailable())
            {
                return;
            }

            int nextStep = _currentStep + direction;
            if (!_unlimitedRotation)
            {
                nextStep = Mathf.Clamp(nextStep, -_negativeSteps, _positiveSteps);
            }

            if (nextStep == _currentStep)
            {
                return;
            }

            if (_stage == null)
            {
                Debug.LogWarning("回転グループを BlockConnectionStage のある BlocksRoot の子に置いてください。", this);
                return;
            }

            float stepAngle = (nextStep - _currentStep) * DegreesPerStep;
            BlockAuthoring blocker = BlockRotationCollision.FindBlocker(
                _rotatingBlocks, _rotatingBodies, _stage.Blocks, _centerPosition, _axisDirection, stepAngle);

            if (blocker != null)
            {
                Debug.Log($"回転を確定できません。経路上に {blocker.name} があります。", blocker);
                return;
            }

            ApplyCommittedStep(nextStep);
            Physics.SyncTransforms();
            _stage.RefreshAfterBlockMoved();
        }

        /// <summary>確定角度を保存し、グループの最終的な向きが変わったかを返します。</summary>
        private bool ApplyCommittedStep(int step)
        {
            if (_unlimitedRotation)
            {
                step = (step % StepsPerTurn + StepsPerTurn) % StepsPerTurn;
            }

            ApplyAngle(step * DegreesPerStep);
            bool changed = step != _currentStep;
            _currentStep = step;
            return changed;
        }

        /// <summary>初期姿勢に回転を適用し、乗っているPlayerも円弧に沿って運びます。</summary>
        private void ApplyAngle(float angle)
        {
            Quaternion turn = Quaternion.AngleAxis(angle, _axisDirection);
            foreach (MemberStart start in _starts)
            {
                if (start.BlockTransform == null)
                {
                    continue;
                }

                Vector3 position = RotatePosition(start.Position, _centerPosition, turn);
                Quaternion rotation = turn * start.Rotation;
                start.BlockTransform.SetPositionAndRotation(position, rotation);
            }

            if (_rider != null)
            {
                float relativeAngle = angle - _currentStep * DegreesPerStep;
                Quaternion riderTurn = Quaternion.AngleAxis(relativeAngle, _axisDirection);
                _rider.position = RotatePosition(_riderStartPosition, _centerPosition, riderTurn);
                if (_axisDirection != Vector3.up)
                {
                    // 足場と同じ回転量を加えると、上方向と床に対する正面を保てます。
                    _rider.rotation = riderTurn * _riderAlignedRotation;
                }
            }
        }

        /// <summary>点を共通の中心の周りで回します。実際の移動とギズモで同じ式を使います。</summary>
        private static Vector3 RotatePosition(Vector3 position, Vector3 center, Quaternion turn)
        {
            return center + turn * (position - center);
        }

        /// <summary>選択したグループの回転中心、設定上の軌道、離したときの位置を表示します。</summary>
        private void OnDrawGizmosSelected()
        {
            if (_rotationCenter == null)
            {
                return;
            }

            bool hasRuntimePose = Application.isPlaying && _starts != null;
            bool showPreview = hasRuntimePose && IsDragging && MembersAreAvailable();
            Vector3 center = hasRuntimePose ? _centerPosition : _rotationCenter.position;
            Vector3 axis = hasRuntimePose ? _axisDirection : ConfiguredAxis;
            float shownAngle = showPreview ? _previewAngle : _currentStep * DegreesPerStep;
            int stopStep = showPreview ? GetReleaseStep() : hasRuntimePose ? _currentStep : 0;

            Color previousColor = Gizmos.color;
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(center, CenterMarkerRadius);
            Gizmos.DrawLine(center - axis * CenterMarkerRadius,
                center + axis * CenterMarkerRadius);

#if UNITY_EDITOR
            string rangeLabel = _unlimitedRotation
                ? "範囲 無制限"
                : $"範囲 {-_negativeSteps * DegreesPerStep:0}° ～ {_positiveSteps * DegreesPerStep:0}°";
            float stopAngle = stopStep * DegreesPerStep;
            if (_unlimitedRotation)
            {
                stopAngle = Mathf.Repeat(stopAngle, DegreesPerTurn);
            }

            string axisLabel = axis == Vector3.right ? "X" : axis == Vector3.forward ? "Z" : "Y";
            UnityEditor.Handles.Label(center + Vector3.up * CenterMarkerRadius,
                $"回転中心（{axisLabel}軸）  現在 {shownAngle:0.#}° / 確定先 {stopAngle:0}°\n{rangeLabel}");
#endif

            if (hasRuntimePose)
            {
                foreach (MemberStart start in _starts)
                {
                    if (start.BlockTransform != null)
                    {
                        DrawMemberGizmos(center, axis, start.Position, start.Rotation, stopStep, showPreview);
                    }
                }
            }
            else if (_members != null)
            {
                foreach (BlockAuthoring member in _members)
                {
                    if (member != null)
                    {
                        DrawMemberGizmos(
                            center, axis, member.transform.position, member.transform.rotation, stopStep, showPreview);
                    }
                }
            }

            Gizmos.color = previousColor;
        }

        /// <summary>足場の軌道と各90度の位置を描き、現在の確定先を強調します。</summary>
        private void DrawMemberGizmos(
            Vector3 center, Vector3 axis, Vector3 start, Quaternion startRotation, int stopStep, bool showPreview)
        {
            // 1周を超える設定でも、同じ形の円弧は一度だけ描きます。
            int firstArcStep = _unlimitedRotation ? 0 : -Mathf.Clamp(_negativeSteps, 0, StepsPerTurn);
            int lastArcStep = _unlimitedRotation
                ? StepsPerTurn
                : Mathf.Clamp(_positiveSteps, 0, firstArcStep + StepsPerTurn);
            int segments = (lastArcStep - firstArcStep) * GizmoSegmentsPerStep;
            float firstAngle = firstArcStep * DegreesPerStep;
            float anglePerSegment = DegreesPerStep / GizmoSegmentsPerStep;

            Gizmos.color = Color.cyan;
            Vector3 previousPoint = RotatePosition(start, center, Quaternion.AngleAxis(firstAngle, axis));
            for (int segment = 1; segment <= segments; segment++)
            {
                float angle = firstAngle + segment * anglePerSegment;
                Vector3 next = RotatePosition(start, center, Quaternion.AngleAxis(angle, axis));
                Gizmos.DrawLine(previousPoint, next);
                previousPoint = next;
            }

            // 0度と±360度は同じ姿勢なので、1周につき最大4つの候補を描きます。
            int lastDistinctStep = Mathf.Min(lastArcStep, firstArcStep + StepsPerTurn - 1);
            for (int step = firstArcStep; step <= lastDistinctStep; step++)
            {
                Quaternion turn = Quaternion.AngleAxis(step * DegreesPerStep, axis);
                Vector3 point = RotatePosition(start, center, turn);
                Vector3 facing = turn * (startRotation * Vector3.forward);
                Gizmos.DrawWireSphere(point, StopMarkerRadius);
                Gizmos.DrawLine(point, point + facing * FacingMarkerLength);
            }

            Quaternion releaseTurn = Quaternion.AngleAxis(stopStep * DegreesPerStep, axis);
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(RotatePosition(start, center, releaseTurn), StopMarkerRadius);

            if (showPreview && _previewBlocked)
            {
                Quaternion previewTurn = Quaternion.AngleAxis(_previewAngle, axis);
                Gizmos.color = new Color(1f, 0.55f, 0.15f);
                Gizmos.DrawWireSphere(RotatePosition(start, center, previewTurn), CenterMarkerRadius);
            }
        }
    }
}

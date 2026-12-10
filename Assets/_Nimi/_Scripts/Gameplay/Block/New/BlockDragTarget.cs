using System.Collections.Generic;

using UnityEngine;

using UnityCamera = UnityEngine.Camera;

namespace AT.Block.New
{
    /// <summary>指定したワールド軸に沿って、足場1個または同じグループの足場を動かします。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BlockAuthoring))]
    public sealed class BlockDragTarget : MonoBehaviour
    {
        /// <summary>足場ごとに選べるワールド軸です。</summary>
        private enum SlideAxis
        {
            // ワールド座標の X 方向に動かします。
            X,
            // ワールド座標の Y 方向に動かします。
            Y,
            // ワールド座標の Z 方向に動かします。
            Z
        }

        // 可動軸が画面上でほぼ点に見える場合、マウスの移動量に換算できないための目安です。
        private const float ScreenAxisToleranceSquared = 0.0001f;

        // Scene ビューで可動区間の端を見つけやすくします。
        private const float EndpointRadius = 0.08f;

        // この足場が動けるワールド軸です。
        [SerializeField] private SlideAxis _axis = SlideAxis.X;

        // Play 開始時の位置から、軸のマイナス側へ動けるマス数です。
        [SerializeField, Min(0)] private int _negativeCells;

        // Play 開始時の位置から、軸のプラス側へ動けるマス数です。
        [SerializeField, Min(0)] private int _positiveCells = 1;

        // 子の Block モデルに付けた Collider を、ドラッグ開始の当たり判定に使います。
        [SerializeField] private Collider _dragCollider;

        // 設定されている場合、この足場をつかむと指定した回転グループを操作します。
        [SerializeField] private BlockRotationGroup _rotationGroup;

        // 同時に動かす足場には、同じグループ用 GameObject を指定します。
        [SerializeField] private GameObject _dragGroup;

        // ドラッグのたびに区間がずれないよう、開始時のワールド位置を固定します。
        private Vector3 _railOrigin;

        // 足場を動かすワールド軸の方向です。
        private Vector3 _railDirection;

        // レイと同じ Occupied Cells を使って足場の形を調べます。
        private BlockAuthoring _block;

        // 最後にボタンを離して確定した、区間内のマス位置です。
        private int _committedCell;

        // 通常接続と障害物から求めた、今回のドラッグの可動端です。
        private float _minimumDragOffset;
        private float _maximumDragOffset;

        // ドラッグ中に表示している、マスの途中も含めた位置です。
        private float _previewOffset;

        // ドラッグ開始時の画面座標と、1マスが画面で何ピクセル動くかを表すベクトルです。
        private Vector2 _pressPosition;
        private Vector2 _screenAxis;

        // 同乗者がいるとき、足場に対する位置関係を保つために開始位置を保持します。
        private Transform _rider;
        private Vector3 _riderStartPosition;

        // 操作を受け持つ足場です。どのメンバーが無効になっても操作全体を中断できます。
        private BlockDragTarget _dragOwner;

        // つかんだ足場が、今回一緒に動かす足場の一覧を保持します。
        private List<BlockDragTarget> _dragMembers;

        // 進行中の回転操作に、確定や中断を渡すために参照を保持します。
        private BlockRotationGroup _activeRotationGroup;

        /// <summary>つかんだときに回転グループを操作する設定かを返します。</summary>
        public bool UsesRotation => _rotationGroup != null;

        /// <summary>この足場が直線移動、または回転のドラッグを処理しているかを返します。</summary>
        public bool IsDragging => _dragOwner != null ||
            (_activeRotationGroup != null && _activeRotationGroup.IsDragging);

        /// <summary>Inspector の軸をワールドの単位ベクトルに変換します。</summary>
        private Vector3 AxisDirection => _axis switch
        {
            SlideAxis.Y => Vector3.up,
            SlideAxis.Z => Vector3.forward,
            _ => Vector3.right
        };

        /// <summary>Inspectorで指定したモデルのColliderを、今の操作に使えるかを返します。</summary>
        private bool HasActiveDragCollider => _dragCollider != null && _dragCollider.enabled &&
            _dragCollider.gameObject.activeInHierarchy;

        /// <summary>可動区間の起点と軸を初期化します。</summary>
        private void Awake()
        {
            _railOrigin = transform.position;
            _railDirection = AxisDirection;
            _block = GetComponent<BlockAuthoring>();
        }

        /// <summary>ドラッグ中に無効になったとき、確定済みの位置へ戻します。</summary>
        private void OnDisable()
        {
            CancelDrag();
        }

        /// <summary>指定したモデルのColliderに視線が当たるかを調べます。</summary>
        public bool TryRaycastDragCollider(Ray ray, float maxDistance, out RaycastHit hit)
        {
            hit = default;
            return isActiveAndEnabled && HasActiveDragCollider &&
                _dragCollider.Raycast(ray, out hit, maxDistance);
        }

        /// <summary>つかんだ足場の設定に応じて、回転または直線移動のドラッグを開始します。</summary>
        public bool TryBeginDrag(
            UnityCamera camera, Vector2 pressPosition, IReadOnlyList<BlockAuthoring> blocks,
            BlockAuthoring riderBlock, Transform player, Bounds playerBodyBounds)
        {
            if (!isActiveAndEnabled || IsDragging || !HasActiveDragCollider ||
                _block == null || !_block.IsActived || camera == null || !camera.orthographic)
            {
                return false;
            }

            if (UsesRotation)
            {
                if (!_rotationGroup.TryBeginDrag(camera, pressPosition, _block, riderBlock, player, playerBodyBounds))
                {
                    return false;
                }

                _activeRotationGroup = _rotationGroup;
                return true;
            }

            if (_dragGroup == null && _negativeCells == 0 && _positiveCells == 0)
            {
                return false;
            }

            Vector3 screenStart = camera.WorldToScreenPoint(transform.position);
            Vector3 screenEnd = camera.WorldToScreenPoint(transform.position + _railDirection);
            _screenAxis = (Vector2)(screenEnd - screenStart);

            if (_screenAxis.sqrMagnitude < ScreenAxisToleranceSquared ||
                !TryCollectDragMembers(blocks, out var members))
            {
                return false;
            }

            // 1つの本体に上面・側面など複数のBlockAuthoringが付いていても、物体としては同じ足場です。
            var movingBodies = new HashSet<GameObject>();
            foreach (BlockDragTarget member in members)
            {
                movingBodies.Add(member.gameObject);
            }

            // 同時に動く本体の面はすべて除外し、自分自身や同じグループに衝突しないようにします。
            var obstacles = new List<BlockAuthoring>(blocks.Count);
            foreach (BlockAuthoring block in blocks)
            {
                if (block != null && !movingBodies.Contains(block.gameObject))
                {
                    obstacles.Add(block);
                }
            }

            (_minimumDragOffset, _maximumDragOffset) = CalculateGroupLimits(members, blocks, obstacles);
            _pressPosition = pressPosition;
            _previewOffset = 0f;
            _rider = riderBlock != null && movingBodies.Contains(riderBlock.gameObject) ? player : null;
            if (player != null)
            {
                LimitAtPlayer(members, obstacles, player, playerBodyBounds);
            }

            if (_rider != null)
            {
                _riderStartPosition = _rider.position;
            }

            _dragMembers = members;
            foreach (BlockDragTarget member in members)
            {
                member._dragOwner = this;
            }

            return true;
        }

        /// <summary>同じグループと移動軸を持つ、操作可能な足場を集めます。</summary>
        private bool TryCollectDragMembers(
            IReadOnlyList<BlockAuthoring> blocks, out List<BlockDragTarget> members)
        {
            members = new List<BlockDragTarget> { this };
            if (_dragGroup == null)
            {
                return true;
            }

            foreach (BlockAuthoring block in blocks)
            {
                if (block == null || !block.isActiveAndEnabled ||
                    !block.TryGetComponent(out BlockDragTarget member) || !member.isActiveAndEnabled ||
                    member.UsesRotation || member._dragGroup != _dragGroup ||
                    member._railDirection != _railDirection || members.Contains(member))
                {
                    continue;
                }

                // 別の操作ですでに動いている足場は、二重に所有しないようにします。
                if (member.IsDragging)
                {
                    return false;
                }

                members.Add(member);
            }

            return true;
        }

        /// <summary>各足場のレールと停止点を調べ、全員が動ける範囲の共通部分を返します。</summary>
        private (float Minimum, float Maximum) CalculateGroupLimits(
            List<BlockDragTarget> members, IReadOnlyList<BlockAuthoring> blocks, List<BlockAuthoring> obstacles)
        {
            float minimum = float.NegativeInfinity;
            float maximum = float.PositiveInfinity;

            foreach (BlockDragTarget member in members)
            {
                // 各足場の確定マスから、今回のドラッグで追加できる移動量へ換算します。
                minimum = Mathf.Max(minimum, -member._negativeCells - member._committedCell);
                maximum = Mathf.Min(maximum, member._positiveCells - member._committedCell);
                (minimum, maximum) = BlockDragLimits.Calculate(
                    member._block, obstacles, _railDirection, minimum, maximum);

                // 本体の箱で衝突を調べたあと、追加した面についても接続点の一致を停止候補にします。
                foreach (BlockAuthoring surface in blocks)
                {
                    if (surface != null && surface != member._block && surface.isActiveAndEnabled &&
                        surface.gameObject == member.gameObject)
                    {
                        (minimum, maximum) = BlockDragLimits.LimitAtSurfaceConnections(
                            surface, obstacles, _railDirection, minimum, maximum);
                    }
                }
            }

            return (minimum, maximum);
        }

        /// <summary>同乗中と立ち止まっている場合を分け、Playerの体が埋まる前に全員を止めます。</summary>
        private void LimitAtPlayer(
            List<BlockDragTarget> members, List<BlockAuthoring> obstacles, Transform player, Bounds localBounds)
        {
            BlockDragLimits.OccupiedBox playerBox = BlockDragLimits.CreatePlayerBox(player, localBounds, player.rotation);
            if (_rider != null)
            {
                // 同乗中はPlayer自身が動く箱で、同時に動かないブロックが衝突相手です。
                foreach (BlockAuthoring obstacle in obstacles)
                {
                    if (BlockDragLimits.TryGetBox(obstacle, out var box))
                    {
                        BlockDragLimits.LimitAtCollision(
                            playerBox, box, _railDirection, ref _minimumDragOffset, ref _maximumDragOffset);
                    }
                }

                return;
            }

            // Playerが別の床に立っている場合は、各足場がPlayerに向かって動くと考えます。
            foreach (BlockDragTarget member in members)
            {
                if (BlockDragLimits.TryGetBox(member._block, out var box))
                {
                    BlockDragLimits.LimitAtCollision(
                        box, playerBox, _railDirection, ref _minimumDragOffset, ref _maximumDragOffset);
                }
            }
        }

        /// <summary>マウスの移動を、グループに共通する範囲内の移動量へ変換します。</summary>
        public void DragTo(Vector2 position)
        {
            if (_activeRotationGroup != null)
            {
                _activeRotationGroup.DragTo(position);
                return;
            }

            if (_dragOwner != this)
            {
                return;
            }

            Vector2 screenDelta = position - _pressPosition;
            float deltaCells = Vector2.Dot(screenDelta, _screenAxis) / _screenAxis.sqrMagnitude;
            _previewOffset = Mathf.Clamp(deltaCells, _minimumDragOffset, _maximumDragOffset);
            ApplyOffset(_previewOffset);
        }

        /// <summary>回転角または移動量を確定し、開始時から姿勢や位置が変わったかを返します。</summary>
        public bool CommitDrag()
        {
            if (_activeRotationGroup != null)
            {
                BlockRotationGroup group = _activeRotationGroup;
                _activeRotationGroup = null;
                return group.CommitDrag();
            }

            if (_dragOwner != this)
            {
                return false;
            }

            // 停止位置に端数がある場合も、共通範囲の内側にある整数マスを選びます。
            int firstReachableCell = Mathf.CeilToInt(_minimumDragOffset);
            int lastReachableCell = Mathf.FloorToInt(_maximumDragOffset);
            int cells = Mathf.Clamp(Mathf.RoundToInt(_previewOffset), firstReachableCell, lastReachableCell);

            ApplyOffset(cells);
            foreach (BlockDragTarget member in _dragMembers)
            {
                member._committedCell += cells;
            }

            FinishDrag();
            return cells != 0;
        }

        /// <summary>どのメンバーから呼ばれても、全員と同乗者を最後の確定位置へ戻します。</summary>
        public void CancelDrag()
        {
            if (_activeRotationGroup != null)
            {
                _activeRotationGroup.CancelDrag();
                _activeRotationGroup = null;
                return;
            }

            BlockDragTarget owner = _dragOwner;
            if (owner == null)
            {
                return;
            }

            owner.ApplyOffset(0f);
            owner.FinishDrag();
        }

        /// <summary>各足場の確定マスと同乗者の開始位置に、同じワールド変位を加えます。</summary>
        private void ApplyOffset(float offset)
        {
            foreach (BlockDragTarget member in _dragMembers)
            {
                member.transform.position =
                    member._railOrigin + _railDirection * (member._committedCell + offset);
            }

            if (_rider != null)
            {
                _rider.position = _riderStartPosition + _railDirection * offset;
            }
        }

        /// <summary>全員の操作状態を解除し、次のドラッグを受け付けられるようにします。</summary>
        private void FinishDrag()
        {
            foreach (BlockDragTarget member in _dragMembers)
            {
                member._dragOwner = null;
            }

            _dragMembers = null;
            _rider = null;
        }

        /// <summary>選択中の足場の可動区間を Scene ビューに表示します。</summary>
        private void OnDrawGizmosSelected()
        {
            if (UsesRotation)
            {
                return;
            }

            bool hasRail = _railDirection != Vector3.zero;
            Vector3 origin = hasRail ? _railOrigin : transform.position;
            Vector3 direction = hasRail ? _railDirection : AxisDirection;
            Vector3 start = origin - direction * _negativeCells;
            Vector3 end = origin + direction * _positiveCells;

            Color previousColor = Gizmos.color;
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(start, end);
            Gizmos.DrawWireSphere(start, EndpointRadius);
            Gizmos.DrawWireSphere(end, EndpointRadius);

            if (IsDragging)
            {
                // ドラッグ開始時の確定マスから、全員が届く共通範囲を表示します。
                Vector3 dragOrigin = origin + direction * _committedCell;
                Vector3 minimum = dragOrigin + direction * _dragOwner._minimumDragOffset;
                Vector3 maximum = dragOrigin + direction * _dragOwner._maximumDragOffset;
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(minimum, maximum);
                Gizmos.DrawWireSphere(minimum, EndpointRadius);
                Gizmos.DrawWireSphere(maximum, EndpointRadius);
            }

            Gizmos.color = previousColor;
        }
    }
}

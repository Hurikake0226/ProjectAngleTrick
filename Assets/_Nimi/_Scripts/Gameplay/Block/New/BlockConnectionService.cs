using System;
using System.Collections.Generic;

using UnityEngine;

namespace AT.Block.New
{
    /// <summary>
    /// ステージの配置と視点から、ブロックごとの通常接続・錯視接続・カーブ通過を作ります。
    /// </summary>
    public sealed class BlockConnectionService
    {
        /// <summary>出発ブロックから相手へ渡る1方向分の接続です。</summary>
        public readonly struct Connection
        {
            /// <summary>渡った先のブロックです。</summary>
            public BlockAuthoring Destination { get; }

            /// <summary>出発側の接続点です。</summary>
            public Transform FromMarker { get; }

            /// <summary>到着側の接続点です。</summary>
            public Transform ToMarker { get; }

            /// <summary>渡り口のいずれかが画面上の重なりで成立した接続です。</summary>
            public bool IsOptical { get; }

            /// <summary>カーブ通過では、出発側から進む順の円弧です。通常・錯視では null です。</summary>
            public IReadOnlyList<BlockCurvePathPreview.Arc> Curves { get; }

            /// <summary>両端の接続点と、その間を移動する方法を記録します。</summary>
            internal Connection(BlockAuthoring destination, Transform fromMarker,
                Transform toMarker, bool isOptical, IReadOnlyList<BlockCurvePathPreview.Arc> curves = null)
            {
                Destination = destination;
                FromMarker = fromMarker;
                ToMarker = toMarker;
                IsOptical = isOptical;
                Curves = curves;
            }
        }

        /// <summary>一度の計算で使う接続点の所属と座標を保持します。</summary>
        private readonly struct Marker
        {
            /// <summary>接続点を持つブロックです。</summary>
            public BlockAuthoring Block { get; }

            /// <summary>接続結果に保存するTransformです。</summary>
            public Transform Point { get; }

            /// <summary>計算を始めた時点のワールド座標です。</summary>
            public Vector3 Position { get; }

            /// <summary>座標を読み取り、組み合わせを比較する準備をします。</summary>
            public Marker(BlockAuthoring block, Transform point)
            {
                Block = block;
                Point = point;
                Position = point.position;
            }
        }

        /// <summary>円弧の片端に集まる、床と隣の円弧の候補を数えます。</summary>
        private sealed class CurveEnd
        {
            /// <summary>この端を入口として見た円弧です。</summary>
            public BlockCurvePathPreview.Arc Arc { get; }

            /// <summary>同じ円弧を出口まで進んだときに着く反対端です。</summary>
            public CurveEnd OtherEnd { get; set; }

            /// <summary>この端の所属本体です。遮蔽判定で渡り口自身を除外するために使います。</summary>
            public GameObject Body { get; }

            /// <summary>この端につながる床の接続点の番号です。床がない場合は -1 です。</summary>
            public int FloorIndex { get; set; } = -1;

            /// <summary>床とは3Dで離れていて、画面上の重なりで渡れる場合に true です。</summary>
            public bool IsFloorLinkOptical { get; set; }

            /// <summary>この端で物理的につながる別の円弧の候補です。</summary>
            public CurveEnd Neighbor { get; set; }

            /// <summary>床と円弧を合わせた候補数です。1つの場合だけ先へ進めます。</summary>
            public int MatchCount { get; set; }

            /// <summary>参照している端から進む円弧を保存します。</summary>
            public CurveEnd(BlockCurvePathPreview.Arc arc, GameObject body)
            {
                Arc = arc;
                Body = body;
            }
        }

        // カーブの端と接続点を比べるときに許容する座標の誤差です。
        private const float CurveJoinTolerance = 0.001f;

        // 床の上方向とカーブの進行方向が揃っているかを判断する内積のしきい値です。
        private const float CurveDirectionDot = 0.999f;

        // 浮動小数点の誤差で、ほぼ同じ奥行きを手前や奥と判定するのを防ぎます。
        private const float DepthTolerance = 0.00001f;

        // 計算後は出発ブロックをキーに、直接渡れる相手を取得できます。
        private Dictionary<BlockAuthoring, IReadOnlyList<Connection>> _connectionsByBlock =
            new Dictionary<BlockAuthoring, IReadOnlyList<Connection>>();

        /// <summary>登録済みの床、カーブ、視点を受け取り、今回使う接続一覧を確定します。</summary>
        internal void Build(
            IReadOnlyList<BlockAuthoring> blocks, Quaternion? viewRotation,
            IReadOnlyList<BlockCurvePathPreview> curves = null)
        {
            var pending = new Dictionary<BlockAuthoring, List<Connection>>(blocks.Count);
            var markers = new List<Marker>();

            foreach (BlockAuthoring block in blocks)
            {
                pending.Add(block, new List<Connection>());

                foreach (Transform point in block.EdgeMarkers)
                {
                    markers.Add(new Marker(block, point));
                }
            }

            bool[] hasNormalConnection = AddNormalConnections(markers, pending);
            var curveCountsByFloorMarker = new int[markers.Count];
            List<CurveEnd> ends = CollectCurveEnds(curves, markers, curveCountsByFloorMarker);
            RegisterCurvePassages(ends, markers, pending, curveCountsByFloorMarker,
                hasNormalConnection, requireOptical: false);

            if (viewRotation is Quaternion rotation)
            {
                AddOpticalConnections(markers, hasNormalConnection, pending, rotation, blocks,
                    ends, curveCountsByFloorMarker);
                RegisterCurvePassages(ends, markers, pending, curveCountsByFloorMarker,
                    hasNormalConnection, requireOptical: true);
            }

            var result = new Dictionary<BlockAuthoring, IReadOnlyList<Connection>>(blocks.Count);
            foreach (var entry in pending)
            {
                result.Add(entry.Key, entry.Value.AsReadOnly());
            }

            _connectionsByBlock = result;
        }

        /// <summary>指定ブロックから直接渡れる接続を返します。</summary>
        public IReadOnlyList<Connection> GetConnections(BlockAuthoring block)
        {
            if (block != null && _connectionsByBlock.TryGetValue(block, out var connections))
            {
                return connections;
            }

            return Array.Empty<Connection>();
        }

        /// <summary>床の上方向を変えずに渡れるかを調べます。</summary>
        internal static bool HaveSameFloorUp(BlockAuthoring first, BlockAuthoring second)
        {
            return first.Pivot.up == second.Pivot.up;
        }

        /// <summary>
        /// ワールド座標と床の向きが揃う組を、通常接続として記録します。
        /// </summary>
        private static bool[] AddNormalConnections(
            List<Marker> markers, Dictionary<BlockAuthoring, List<Connection>> pending)
        {
            var hasNormalConnection = new bool[markers.Count];

            for (int i = 0; i < markers.Count; i++)
            {
                Marker first = markers[i];

                for (int j = i + 1; j < markers.Count; j++)
                {
                    Marker second = markers[j];

                    if (first.Block == second.Block || first.Position != second.Position ||
                        !HaveSameFloorUp(first.Block, second.Block))
                    {
                        continue;
                    }

                    AddBothDirections(pending, first, second, isOptical: false);
                    hasNormalConnection[i] = true;
                    hasNormalConnection[j] = true;
                }
            }

            return hasNormalConnection;
        }

        /// <summary>
        /// 画面上の重なりと辺の向きから相手を決め、間に遮蔽物がない組を錯視接続にします。
        /// </summary>
        private static void AddOpticalConnections(
            List<Marker> markers, bool[] hasNormalConnection,
            Dictionary<BlockAuthoring, List<Connection>> pending, Quaternion viewRotation,
            IReadOnlyList<BlockAuthoring> blocks, List<CurveEnd> curveEnds, int[] curveCountsByFloorMarker)
        {
            Quaternion worldToCamera = Quaternion.Inverse(viewRotation);
            Vector3 cameraForward = viewRotation * Vector3.forward;

            // 既存の候補条件を満たす相手を数え、相手が1点に決まってから遮蔽を調べます。
            int endpointCount = markers.Count + curveEnds.Count;
            var candidateCounts = new int[endpointCount];
            var candidatePartners = new int[endpointCount];

            for (int i = 0; i < markers.Count; i++)
            {
                Marker first = markers[i];

                for (int j = i + 1; j < markers.Count; j++)
                {
                    Marker second = markers[j];
                    Vector3 worldDelta = second.Position - first.Position;

                    if (first.Block == second.Block || worldDelta == Vector3.zero)
                    {
                        continue;
                    }

                    Vector3 cameraDelta = worldToCamera * worldDelta;
                    if (!IsSameProjection(cameraDelta) || Mathf.Abs(cameraDelta.z) <= DepthTolerance)
                    {
                        continue;
                    }

                    // B が A より奥なら A が手前です。探索順によらず手前側の通常接続を確認します。
                    int nearIndex = cameraDelta.z > 0f ? i : j;
                    if (hasNormalConnection[nearIndex] ||
                        !HaveSameFloorUp(first.Block, second.Block) ||
                        !DoEdgesFaceAcrossDepth(first, second, cameraForward))
                    {
                        continue;
                    }

                    CountOpticalPair(i, j, candidateCounts, candidatePartners);
                }

                // カーブ側に物理接続がある場合は、円弧をそのまま通る経路を優先します。
                if (curveCountsByFloorMarker[i] != 0)
                {
                    continue;
                }

                for (int endIndex = 0; endIndex < curveEnds.Count; endIndex++)
                {
                    CurveEnd end = curveEnds[endIndex];
                    if (end.MatchCount == 0 &&
                        FloorJoinsCurveOptically(first, end, hasNormalConnection[i], worldToCamera, cameraForward))
                    {
                        CountOpticalPair(i, markers.Count + endIndex, candidateCounts, candidatePartners);
                    }
                }
            }

            // 床とカーブを同じ候補一覧で数え、両端とも相手が1点の場合だけ登録します。
            for (int i = 0; i < markers.Count; i++)
            {
                if (candidateCounts[i] != 1)
                {
                    continue;
                }

                int j = candidatePartners[i];
                if (j <= i || candidateCounts[j] != 1)
                {
                    continue;
                }

                Marker first = markers[i];
                if (j >= markers.Count)
                {
                    CurveEnd end = curveEnds[j - markers.Count];
                    if (!BlockVisibility.HasBlockerBetween(
                            first.Block.gameObject, first.Position, end.Body, end.Arc.Start, blocks))
                    {
                        end.FloorIndex = i;
                        end.IsFloorLinkOptical = true;
                        end.MatchCount++;
                        curveCountsByFloorMarker[i]++;
                    }

                    continue;
                }

                Marker second = markers[j];
                bool firstIsNear = Vector3.Dot(second.Position - first.Position, cameraForward) > 0f;
                Marker near = firstIsNear ? first : second;
                Marker far = firstIsNear ? second : first;

                // Pivot が見えていても、2つの接続点の間が塞がっていれば渡れません。
                if (BlockVisibility.HasBlockerBetween(
                        near.Block.gameObject, near.Position, far.Block.gameObject, far.Position, blocks))
                {
                    continue;
                }

                AddBothDirections(pending, first, second, isOptical: true);
            }
        }

        /// <summary>両端に錯視の相手候補を記録します。候補数が1の場合にだけ相手番号を使います。</summary>
        private static void CountOpticalPair(int first, int second, int[] counts, int[] partners)
        {
            counts[first]++;
            counts[second]++;
            partners[first] = second;
            partners[second] = first;
        }

        /// <summary>床とカーブの端が、同じ画面位置で進行方向も揃うかを調べます。</summary>
        private static bool FloorJoinsCurveOptically(
            Marker floor, CurveEnd end, bool floorHasNormalConnection,
            Quaternion worldToCamera, Vector3 cameraForward)
        {
            if (!FloorFacesCurve(floor, end.Arc))
            {
                return false;
            }

            Vector3 cameraDelta = worldToCamera * (end.Arc.Start - floor.Position);
            if (!IsSameProjection(cameraDelta) || Mathf.Abs(cameraDelta.z) <= DepthTolerance ||
                (cameraDelta.z > 0f && floorHasNormalConnection))
            {
                return false;
            }

            // 床の辺は Pivot から見た向き、カーブの辺は円弧の内側から渡り口へ向かう向きです。
            float floorEdgeDepth = Vector3.Dot(floor.Position - floor.Block.Pivot.position, cameraForward);
            float curveEdgeDepth = Vector3.Dot(-end.Arc.StartTangent, cameraForward);
            return EdgesFaceAcrossDepth(cameraDelta.z, floorEdgeDepth, curveEdgeDepth);
        }

        /// <summary>各カーブの両端を集め、3Dで連続する床と円弧を先に調べます。</summary>
        private static List<CurveEnd> CollectCurveEnds(
            IReadOnlyList<BlockCurvePathPreview> curves, List<Marker> floorMarkers, int[] curveCountsByFloorMarker)
        {
            var ends = new List<CurveEnd>();
            if (curves == null)
            {
                return ends;
            }

            foreach (BlockCurvePathPreview curve in curves)
            {
                if (curve == null || !curve.isActiveAndEnabled || !curve.TryGetArc(out var arc))
                {
                    continue;
                }

                var start = new CurveEnd(arc, curve.gameObject);
                var end = new CurveEnd(arc.Reversed(), curve.gameObject);
                start.OtherEnd = end;
                end.OtherEnd = start;
                ends.Add(start);
                ends.Add(end);
            }

            for (int i = 0; i < ends.Count; i++)
            {
                CurveEnd first = ends[i];
                for (int floorIndex = 0; floorIndex < floorMarkers.Count; floorIndex++)
                {
                    Marker floor = floorMarkers[floorIndex];
                    if (AreCurvePointsClose(floor.Position, first.Arc.Start) && FloorFacesCurve(floor, first.Arc))
                    {
                        first.FloorIndex = floorIndex;
                        first.MatchCount++;
                        curveCountsByFloorMarker[floorIndex]++;
                    }
                }

                for (int j = i + 1; j < ends.Count; j++)
                {
                    CurveEnd second = ends[j];
                    if (first.OtherEnd == second ||
                        !AreCurvePointsClose(first.Arc.Start, second.Arc.Start) ||
                        Vector3.Dot(first.Arc.StartUp, second.Arc.StartUp) < CurveDirectionDot ||
                        Vector3.Dot(-first.Arc.StartTangent, second.Arc.StartTangent) < CurveDirectionDot)
                    {
                        continue;
                    }

                    first.Neighbor = second;
                    second.Neighbor = first;
                    first.MatchCount++;
                    second.MatchCount++;
                }
            }

            return ends;
        }

        /// <summary>カーブをたどって別の床まで出られる経路だけを、ひと続きの接続として登録します。</summary>
        private static void RegisterCurvePassages(
            List<CurveEnd> ends, List<Marker> floorMarkers, Dictionary<BlockAuthoring, List<Connection>> pending,
            int[] curveCountsByFloorMarker, bool[] hasNormalConnection, bool requireOptical)
        {
            foreach (CurveEnd start in ends)
            {
                int fromIndex = start.FloorIndex;
                if (start.MatchCount != 1 || fromIndex < 0 || curveCountsByFloorMarker[fromIndex] != 1)
                {
                    continue;
                }

                Marker from = floorMarkers[fromIndex];

                // 両端の床からそれぞれたどるので、順向き・逆向きの円弧を同じ方法で作れます。
                var path = new List<BlockCurvePathPreview.Arc>();
                var visited = new HashSet<CurveEnd>();
                CurveEnd current = start;
                while (current != null && current.MatchCount == 1 && visited.Add(current))
                {
                    path.Add(current.Arc);
                    CurveEnd exit = current.OtherEnd;
                    if (exit.MatchCount != 1)
                    {
                        break;
                    }

                    int toIndex = exit.FloorIndex;
                    if (toIndex >= 0)
                    {
                        Marker to = floorMarkers[toIndex];
                        bool isOptical = start.IsFloorLinkOptical || exit.IsFloorLinkOptical;
                        if (to.Block != from.Block && curveCountsByFloorMarker[toIndex] == 1 &&
                            isOptical == requireOptical)
                        {
                            pending[from.Block].Add(new Connection(
                                to.Block, from.Point, to.Point, isOptical, curves: path.AsReadOnly()));

                            if (!isOptical)
                            {
                                // 物理的に通り抜けられる渡り口は、通常接続と同じ優先ルールに従います。
                                hasNormalConnection[fromIndex] = true;
                                hasNormalConnection[toIndex] = true;
                            }
                        }

                        break;
                    }

                    current = exit.Neighbor;
                }
            }
        }

        /// <summary>床の上方向と、床から進む向きがカーブの入口に揃うかを確かめます。</summary>
        private static bool FloorFacesCurve(Marker marker, BlockCurvePathPreview.Arc arc)
        {
            Transform pivot = marker.Block.Pivot;
            if (!marker.Block.isActiveAndEnabled || pivot == null ||
                Vector3.Dot(pivot.up, arc.StartUp) < CurveDirectionDot)
            {
                return false;
            }

            Vector3 approach = marker.Position - pivot.position;
            return AreCurvePointsClose(marker.Position, pivot.position) ||
                Vector3.Dot(approach.normalized, arc.StartTangent) >= CurveDirectionDot;
        }

        /// <summary>わずかな丸め誤差を許し、接続点が同じワールド座標にあるかを調べます。</summary>
        private static bool AreCurvePointsClose(Vector3 first, Vector3 second)
        {
            return (first - second).sqrMagnitude <= CurveJoinTolerance * CurveJoinTolerance;
        }

        /// <summary>平行投影で2点の横・縦が同じ位置に見えるかを判定します。</summary>
        private static bool IsSameProjection(Vector3 cameraDelta)
        {
            return new Vector3(cameraDelta.x, cameraDelta.y, 0f) == Vector3.zero;
        }

        /// <summary>
        /// 手前のブロックの奥側の辺と、奥のブロックの手前側の辺をつなぎます。
        /// </summary>
        private static bool DoEdgesFaceAcrossDepth(Marker first, Marker second, Vector3 cameraForward)
        {
            Vector3 firstPivot = first.Block.Pivot.position;
            Vector3 secondPivot = second.Block.Pivot.position;

            // カメラの前方を正とし、各差のうち奥行き方向の成分だけを取り出します。
            float blockDepth = Vector3.Dot(secondPivot - firstPivot, cameraForward);
            float firstEdgeDepth = Vector3.Dot(first.Position - firstPivot, cameraForward);
            float secondEdgeDepth = Vector3.Dot(second.Position - secondPivot, cameraForward);

            return EdgesFaceAcrossDepth(blockDepth, firstEdgeDepth, secondEdgeDepth);
        }

        /// <summary>手前の奥側の辺と、奥の手前側の辺が向かい合っているかを判定します。</summary>
        private static bool EdgesFaceAcrossDepth(float depth, float firstEdgeDepth, float secondEdgeDepth)
        {
            return (depth > DepthTolerance &&
                    firstEdgeDepth > DepthTolerance && secondEdgeDepth < -DepthTolerance) ||
                   (depth < -DepthTolerance &&
                    firstEdgeDepth < -DepthTolerance && secondEdgeDepth > DepthTolerance);
        }

        /// <summary>同じ組を往復できるよう、出発側と到着側を入れ替えて保存します。</summary>
        private static void AddBothDirections(
            Dictionary<BlockAuthoring, List<Connection>> pending,
            Marker first, Marker second, bool isOptical)
        {
            pending[first.Block].Add(new Connection(second.Block, first.Point, second.Point, isOptical));
            pending[second.Block].Add(new Connection(first.Block, second.Point, first.Point, isOptical));
        }
    }
}

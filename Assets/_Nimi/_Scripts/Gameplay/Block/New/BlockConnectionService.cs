using System;
using System.Collections.Generic;

using UnityEngine;

namespace AT.Block.New
{
    /// <summary>
    /// 起動時の配置と視点から、ブロックごとの通常接続と錯視接続を作ります。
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

            /// <summary>離れた接続点が画面上で重なって成立した接続です。</summary>
            public bool IsOptical { get; }

            /// <summary>両端の接続点と接続の種類を記録します。</summary>
            internal Connection(BlockAuthoring destination, Transform fromMarker,
                Transform toMarker, bool isOptical)
            {
                Destination = destination;
                FromMarker = fromMarker;
                ToMarker = toMarker;
                IsOptical = isOptical;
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

        // 浮動小数点の誤差で、ほぼ同じ奥行きを手前や奥と判定するのを防ぎます。
        private const float DepthTolerance = 0.00001f;

        // 計算後は出発ブロックをキーに、直接渡れる相手を取得できます。
        private Dictionary<BlockAuthoring, IReadOnlyList<Connection>> _connectionsByBlock =
            new Dictionary<BlockAuthoring, IReadOnlyList<Connection>>();

        /// <summary>検証済みのブロックと開始視点を受け取り、接続一覧を確定します。</summary>
        internal void Build(IReadOnlyList<BlockAuthoring> blocks, Quaternion? viewRotation)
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
            if (viewRotation is Quaternion rotation)
            {
                AddOpticalConnections(markers, hasNormalConnection, pending, rotation);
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

        /// <summary>
        /// 通常接続を登録し、通常接続に使われたマーカーを記録します。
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

                    if (first.Block == second.Block || first.Position != second.Position)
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
        /// 画面上の重なりと辺の向きを調べ、通常接続の優先ルールを通った組から錯視接続を作ります。
        /// </summary>
        private static void AddOpticalConnections(
            List<Marker> markers, bool[] hasNormalConnection,
            Dictionary<BlockAuthoring, List<Connection>> pending, Quaternion viewRotation)
        {
            Quaternion worldToCamera = Quaternion.Inverse(viewRotation);
            Vector3 cameraForward = viewRotation * Vector3.forward;

            // すべての条件を通った相手だけを数えます。
            var candidateCounts = new int[markers.Count];
            var candidatePartners = new int[markers.Count];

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
                        first.Block.Pivot.up != second.Block.Pivot.up ||
                        !DoEdgesFaceAcrossDepth(first, second, cameraForward))
                    {
                        continue;
                    }

                    candidateCounts[i]++;
                    candidateCounts[j]++;
                    candidatePartners[i] = j;
                    candidatePartners[j] = i;
                }
            }

            // 全候補が揃ってから、両端に相手が1点ずつある組を一度だけ登録します。
            for (int i = 0; i < markers.Count; i++)
            {
                if (candidateCounts[i] != 1)
                {
                    continue;
                }

                int j = candidatePartners[i];
                if (j > i && candidateCounts[j] == 1)
                {
                    AddBothDirections(pending, markers[i], markers[j], isOptical: true);
                }
            }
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

            return (blockDepth > DepthTolerance &&
                    firstEdgeDepth > DepthTolerance && secondEdgeDepth < -DepthTolerance) ||
                   (blockDepth < -DepthTolerance &&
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

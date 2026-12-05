using System.Collections.Generic;

using UnityEngine;

using AT.Camera.Core;

namespace AT.Block
{
    /// <summary>
    /// カメラ1視点分の「どこへ渡れるか」を調べるデータです。例えば、A の右端と B の左端が
    /// この視点で重なり、両方の歩行面が同じ向きなら、A から B に渡れる組として返します。
    /// </summary>
    public sealed class BlockConnectionGraph
    {
        /// <summary>ブロックの縁に置いた接続点1つの情報です。どの面から出入りする点かも一緒に覚えます。</summary>
        public readonly struct Marker
        {
            public WalkableSurface Surface { get; }
            public BlockAuthoring Block => Surface.Block;
            /// <summary>Prefab に置いた目印です。Scene ビューで接続を描くときなどに位置を読みます。</summary>
            public Transform Transform { get; }

            // 同じ面に複数ある接続点を、Inspector で指定した順に扱うための番号です。
            internal int PortIndex { get; }

            /// <summary>ステージ共通の原点から測った位置です。半マス離れていれば、座標の差は1になります。</summary>
            public Vector3Int HalfGridPosition { get; }

            internal Marker(WalkableSurface surface, Transform transform, Vector3Int halfGridPosition, int portIndex)
            {
                Surface = surface;
                Transform = transform;
                HalfGridPosition = halfGridPosition;
                PortIndex = portIndex;
            }
        }

        /// <summary>プレイヤーが渡れる接続点2つの組です。移動先を調べるとき、First が出発側、Second が到着側です。</summary>
        public readonly struct Connection
        {
            public Marker First { get; }
            public Marker Second { get; }
            /// <summary>2点が実際に同じ場所にあれば通常接続です。画面上で重なる離れた2点は錯視接続です。</summary>
            public bool IsPhysical => First.HalfGridPosition == Second.HalfGridPosition;

            internal Connection(Marker first, Marker second)
            {
                First = first;
                Second = second;
            }
        }

        // 画面上の同じ横・縦の位置に見える点を、1つのリストに入れます。
        // 今は1点だけの場所も覚えておくと、あとで別のブロックが動いて重なったときに使えます。
        private readonly SortedDictionary<(int X, int Y), List<Marker>> _markersByScreenPosition = new();
        // 「このブロックの接続点だけ」を、全グループを探さず取り出せるようにします。
        private readonly Dictionary<BlockAuthoring, List<Marker>> _markersByBlock = new();
        // ブロックを動かしたとき、その接続点が画面上にあった場所と移動先を記録します。
        private readonly HashSet<(int X, int Y)> _changedScreenPositions = new();
        // 階段など、同じブロックの中を通る経路を出発面ごとに引くための表です。
        private readonly IReadOnlyDictionary<SurfaceId, List<SurfacePassage>> _passages;

        public CameraViewKey ViewKey { get; }
        public CameraDirection Direction => (CameraDirection)ViewKey.Heading;

        // 例として、正面では離れていた床と階段が、右から見ると重なる場合があります。
        // それぞれの視点で接続点をまとめておくと、カメラを回したときは対応する表を選べます。
        internal static BlockConnectionGraph[] BuildForAllViews(List<Marker> markers,
            IReadOnlyDictionary<SurfaceId, List<SurfacePassage>> passages)
        {
            var graphs = new BlockConnectionGraph[CameraViewKey.Count];
            for (int i = 0; i < graphs.Length; i++)
            {
                var graph = new BlockConnectionGraph(new CameraViewKey(i), passages);
                foreach (Marker marker in markers)
                {
                    graph.AddMarker(marker);
                }

                graphs[i] = graph;
            }

            return graphs;
        }

        private readonly Vector3Int _screenHorizontal;
        private readonly Vector3Int _screenVertical;

        private BlockConnectionGraph(CameraViewKey view, IReadOnlyDictionary<SurfaceId, List<SurfacePassage>> passages)
        {
            ViewKey = view;
            _passages = passages;
            // このゲームの斜め見下ろしでは横位置を x - z、縦位置を 2y + x + z で比較できます。
            _screenHorizontal = view.Right - view.Forward;
            _screenVertical = 2 * view.Up + view.Right + view.Forward;
        }

        // 同じ接続点を画面上の位置と所属ブロックの両方から探せるように登録します。
        private (int X, int Y) AddMarker(Marker marker)
        {
            var key = GetScreenPosition(marker);
            if (!_markersByScreenPosition.TryGetValue(key, out List<Marker> group))
            {
                group = new List<Marker>();
                _markersByScreenPosition.Add(key, group);
            }

            group.Add(marker);
            if (!_markersByBlock.TryGetValue(marker.Block, out List<Marker> markers))
            {
                markers = new List<Marker>();
                _markersByBlock.Add(marker.Block, markers);
            }

            markers.Add(marker);
            return key;
        }

        /// <summary>指定した面から、階段や曲面を通って同じブロック内の別の面へ進む経路を返します。</summary>
        public IEnumerable<SurfacePassage> EnumeratePassagesFrom(WalkableSurface surface)
        {
            if (_passages != null && _passages.TryGetValue(surface.Id, out List<SurfacePassage> passages))
            {
                foreach (SurfacePassage passage in passages)
                {
                    yield return passage;
                }
            }
        }

        /// <summary>指定したブロックの各面から別のブロックへ渡れる組を返します。</summary>
        public IEnumerable<Connection> EnumerateConnectionsFrom(BlockAuthoring block)
        {
            return EnumerateConnectionsFrom(block, null);
        }

        /// <summary>指定した面の縁から別のブロックへ渡れる組を返します。経路探索で次に進める面を探すときに使います。</summary>
        public IEnumerable<Connection> EnumerateConnectionsFrom(WalkableSurface surface)
        {
            return EnumerateConnectionsFrom(surface.Block, surface.Id);
        }

        private IEnumerable<Connection> EnumerateConnectionsFrom(BlockAuthoring block, SurfaceId? surfaceId)
        {
            if (block == null || !_markersByBlock.TryGetValue(block, out List<Marker> markers))
            {
                yield break;
            }

            // 例えば A の右端から渡る先を探すとき、右端と同じ画面位置にある点だけを候補にします。
            foreach (Marker first in markers)
            {
                if (surfaceId.HasValue && !first.Surface.Id.Equals(surfaceId.Value))
                {
                    continue;
                }

                foreach (Marker second in _markersByScreenPosition[GetScreenPosition(first)])
                {
                    if (CanCrossBetween(first, second))
                    {
                        yield return new Connection(first, second);
                    }
                }
            }
        }

        // 呼び出し元で画面上の位置は一致済みです。ここで別ブロックか、歩行面の向きが同じかを確かめます。
        private static bool CanCrossBetween(Marker first, Marker second)
        {
            // 階段や曲面の入口・出口も、その場で重なった別ブロックの接続点と組になります。
            // 異なる向きの面へ渡るには、方向変更ギミックの専用経路が必要です。
            return first.Block != second.Block && first.Surface.Normal == second.Surface.Normal;
        }

        /// <summary>
        /// この視点で渡れる組を1組ずつ返します。A–B と B–A は同じ組として扱います。
        /// 例えば A・B・C の3点が重なる場所では、接続の条件を満たす A–B、A–C、B–C をここで作ります。
        /// </summary>
        public IEnumerable<Connection> EnumerateConnections()
        {
            foreach (List<Marker> group in _markersByScreenPosition.Values)
            {
                for (int firstIndex = 0; firstIndex < group.Count - 1; firstIndex++)
                {
                    Marker first = group[firstIndex];
                    for (int secondIndex = firstIndex + 1; secondIndex < group.Count; secondIndex++)
                    {
                        Marker second = group[secondIndex];
                        if (CanCrossBetween(first, second))
                        {
                            yield return new Connection(first, second);
                        }
                    }
                }
            }
        }

        // 横・縦が両方同じ点は、奥行きが違っても画面上で重なります。
        private (int X, int Y) GetScreenPosition(Marker marker)
        {
            Vector3Int position = marker.HalfGridPosition;
            return (Dot(_screenHorizontal, position), Dot(_screenVertical, position));
        }

        private static int Dot(Vector3Int first, Vector3Int second)
        {
            return first.x * second.x + first.y * second.y + first.z * second.z;
        }

        // 移動・回転したブロックの点を取り除き、確定した位置の点を入れ直します。
        internal void ReplaceMarkers(BlockAuthoring block, List<Marker> updated, HashSet<SurfaceId> dirtySurfaces)
        {
            _changedScreenPositions.Clear();
            if (_markersByBlock.Remove(block, out List<Marker> removed))
            {
                foreach (Marker marker in removed)
                {
                    var key = GetScreenPosition(marker);
                    _changedScreenPositions.Add(key);
                    List<Marker> group = _markersByScreenPosition[key];
                    dirtySurfaces.Add(marker.Surface.Id);
                    group.Remove(marker);
                    if (group.Count == 0)
                    {
                        _markersByScreenPosition.Remove(key);
                    }
                }
            }

            foreach (Marker marker in updated)
            {
                var key = AddMarker(marker);
                _changedScreenPositions.Add(key);
            }

            // 動いた点との接続ができたり切れたりするので、移動前後のグループに残っている他の面も記録します。
            foreach (var key in _changedScreenPositions)
            {
                if (_markersByScreenPosition.TryGetValue(key, out List<Marker> group))
                {
                    group.Sort(CompareMarkers);
                    foreach (Marker marker in group)
                    {
                        dirtySurfaces.Add(marker.Surface.Id);
                    }
                }
            }
        }

        private static int CompareMarkers(Marker first, Marker second)
        {
            int block = first.Surface.Id.BlockId.CompareTo(second.Surface.Id.BlockId);
            if (block != 0)
            {
                return block;
            }

            int surface = first.Surface.Id.LocalIndex.CompareTo(second.Surface.Id.LocalIndex);
            return surface != 0 ? surface : first.PortIndex.CompareTo(second.PortIndex);
        }
    }
}

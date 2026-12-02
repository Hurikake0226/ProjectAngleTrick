using System.Collections.Generic;

using UnityEngine;

using AT.Camera.Core;

namespace AT.Block
{
    /// <summary>ステージ初期化時に作る、カメラ1方向分の接続データです。</summary>
    public sealed class BlockConnectionGraph
    {
        /// <summary>接続点の所属ブロック、表示用 Transform、判定に使った座標を保持します。</summary>
        public readonly struct Marker
        {
            public WalkableSurface Surface { get; }
            public BlockAuthoring Block => Surface.Block;
            public Transform Transform { get; }
            internal int PortIndex { get; }
            /// <summary>ステージの共通原点から数えた座標です。整数の1が半マスを表します。</summary>
            public Vector3Int HalfGridPosition { get; }

            internal Marker(WalkableSurface surface, Transform transform, Vector3Int halfGridPosition, int portIndex)
            {
                Surface = surface;
                Transform = transform;
                HalfGridPosition = halfGridPosition;
                PortIndex = portIndex;
            }
        }

        /// <summary>同じ位置に投影された、異なるブロックのマーカー1組です。</summary>
        public readonly struct Connection
        {
            public Marker First { get; }
            public Marker Second { get; }
            /// <summary>3D 座標も同じなら通常接続です。投影位置だけが同じ場合は錯視接続です。</summary>
            public bool IsPhysical => First.HalfGridPosition == Second.HalfGridPosition;

            internal Connection(Marker first, Marker second)
            {
                First = first;
                Second = second;
            }
        }

        // 一点だけの区間も保持し、他のブロックが移動して重なったときに接続候補として使います。
        private readonly SortedDictionary<(int X, int Y), List<Marker>> _groups = new();
        private readonly Dictionary<BlockAuthoring, List<Marker>> _markersByBlock = new();
        private readonly HashSet<(int X, int Y)> _dirtyKeys = new();
        private IReadOnlyDictionary<SurfaceId, List<SurfacePassage>> _passages;

        public CameraViewKey ViewKey { get; }
        public CameraDirection Direction => (CameraDirection)ViewKey.Heading;

        internal BlockConnectionGraph(CameraViewKey view)
        {
            ViewKey = view;
        }

        internal void AddMarker(Marker marker, (int X, int Y) key)
        {
            if (!_groups.TryGetValue(key, out List<Marker> group))
            {
                group = new List<Marker>();
                _groups.Add(key, group);
            }

            group.Add(marker);
            if (!_markersByBlock.TryGetValue(marker.Block, out List<Marker> markers))
            {
                markers = new List<Marker>();
                _markersByBlock.Add(marker.Block, markers);
            }

            markers.Add(marker);
        }

        internal void FinishBuild()
        {
            foreach (List<Marker> markers in _markersByBlock.Values)
            {
                markers.Sort(CompareMarkers);
            }
        }

        internal void SetPassageIndex(IReadOnlyDictionary<SurfaceId, List<SurfacePassage>> passages)
        {
            _passages = passages;
        }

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

        internal void ReplaceMarkers(BlockAuthoring block, List<Marker> updated, HashSet<SurfaceId> dirtySurfaces)
        {
            _dirtyKeys.Clear();
            if (_markersByBlock.Remove(block, out List<Marker> removed))
            {
                foreach (Marker marker in removed)
                {
                    var key = Project(marker);
                    _dirtyKeys.Add(key);
                    List<Marker> group = _groups[key];
                    dirtySurfaces.Add(marker.Surface.Id);
                    group.Remove(marker);
                    if (group.Count == 0)
                    {
                        _groups.Remove(key);
                    }
                }
            }

            foreach (Marker marker in updated)
            {
                var key = Project(marker);
                _dirtyKeys.Add(key);
                AddMarker(marker, key);
            }

            // 旧位置・新位置の両方を見るため、世界座標で離れている錯視の相手側も更新範囲に含まれます。
            foreach (var key in _dirtyKeys)
            {
                if (_groups.TryGetValue(key, out List<Marker> group))
                {
                    group.Sort(CompareMarkers);
                    foreach (Marker marker in group)
                    {
                        dirtySurfaces.Add(marker.Surface.Id);
                    }
                }
            }
        }

        /// <summary>指定ブロックが First になるように、隣接する接続を列挙します。</summary>
        public IEnumerable<Connection> EnumerateConnectionsFrom(BlockAuthoring block)
        {
            return EnumerateConnectionsFrom(block, null);
        }

        /// <summary>現在いる面から渡れる接続だけを列挙します。</summary>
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

            foreach (Marker first in markers)
            {
                if (surfaceId.HasValue && !first.Surface.Id.Equals(surfaceId.Value))
                {
                    continue;
                }

                foreach (Marker second in _groups[Project(first)])
                {
                    if (Connects(first, second))
                    {
                        yield return new Connection(first, second);
                    }
                }
            }
        }

        /// <summary>
        /// マーカーの組を一度ずつ列挙します。接続をすべて保存すると重なった点の数に対して二次的に増えるため、
        /// グラフには同じ位置に投影された点のまとまりを保存し、列挙時にペアを作ります。
        /// </summary>
        public IEnumerable<Connection> EnumerateConnections()
        {
            foreach (List<Marker> group in _groups.Values)
            {
                for (int firstIndex = 0; firstIndex < group.Count - 1; firstIndex++)
                {
                    Marker first = group[firstIndex];
                    for (int secondIndex = firstIndex + 1; secondIndex < group.Count; secondIndex++)
                    {
                        Marker second = group[secondIndex];
                        if (Connects(first, second))
                        {
                            yield return new Connection(first, second);
                        }
                    }
                }
            }
        }

        private (int X, int Y) Project(Marker marker)
        {
            Vector3Int position = marker.HalfGridPosition;
            int x = Dot(ViewKey.Right, position);
            int y = Dot(ViewKey.Up, position);
            int z = Dot(ViewKey.Forward, position);
            return (x - z, 2 * y + x + z);
        }

        private static int Dot(Vector3Int first, Vector3Int second)
        {
            return first.x * second.x + first.y * second.y + first.z * second.z;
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

        private static bool Connects(Marker first, Marker second)
        {
            // 異なる向きの面へ渡るには、方向変更ギミックの専用経路が必要です。
            return first.Block != second.Block && first.Surface.Normal == second.Surface.Normal;
        }
    }
}

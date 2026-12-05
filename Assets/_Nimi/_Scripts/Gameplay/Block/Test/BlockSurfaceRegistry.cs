using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using AT.Camera.Core;

namespace AT.Block
{
    // シーンのブロックを読み、プレイヤーが立てる面と、その縁の接続点を集めます。
    // 通常の床は1面、階段は上下の2面です。この段階で使うのは3Dでの位置と向きです。
    internal sealed class BlockSurfaceRegistry
    {
        // このステージではワールド座標の1が1マスです。2倍すると半マス刻みを整数で扱えます。
        private const float HalfGridUnitsPerWorldUnit = 2f;
        // 例えばワールド座標で半マスから0.001以内のずれは、Transform の計算誤差として扱います。
        private const float SnapToleranceHalfGridUnits = 0.002f;
        // 画面上の位置を計算する際に整数の上限を超えないよう、元の座標を制限します。
        private const int MaxHalfGridCoordinate = 1_000_000;

        private readonly Dictionary<BlockAuthoring, int> _blockIds = new();
        private readonly Dictionary<BlockAuthoring, GridBlockPose> _poses = new();
        private readonly Dictionary<SurfaceId, WalkableSurface> _surfaces = new();
        // クリックが当たった Collider を手がかりに、その Collider に属する歩行面を探します。
        private readonly Dictionary<Collider, List<WalkableSurface>> _surfacesByCollider = new();
        private readonly Dictionary<BlockAuthoring, List<WalkableSurface>> _surfacesByBlock = new();
        private readonly Dictionary<SurfaceId, List<SurfacePassage>> _passages = new();
        private Vector3? _gridOrigin;

        public Vector3 GridOrigin => _gridOrigin ?? Vector3.zero;
        public IEnumerable<BlockAuthoring> RegisteredBlocks => _blockIds.Keys;
        public IReadOnlyDictionary<BlockAuthoring, GridBlockPose> Poses => _poses;
        public IReadOnlyDictionary<SurfaceId, WalkableSurface> Surfaces => _surfaces;
        public IReadOnlyDictionary<SurfaceId, List<SurfacePassage>> Passages => _passages;

        // このステージと同じシーンからブロックを集め、それぞれに番号をつけます。
        public void RegisterBlocks(Scene scene)
        {
            var rootBlocks = new List<BlockAuthoring>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(true, rootBlocks);
                foreach (BlockAuthoring block in rootBlocks)
                {
                    _blockIds.Add(block, _blockIds.Count + 1);
                    // 最初に見つかった有効な Pivot を、全ブロックの位置を測る共通の原点にします。
                    if (!_gridOrigin.HasValue && block.isActiveAndEnabled && block.Pivot != null)
                    {
                        _gridOrigin = block.Pivot.position;
                    }
                }
            }
        }

        public List<BlockConnectionGraph.Marker> CollectAllMarkers()
        {
            _poses.Clear();
            _surfaces.Clear();
            _surfacesByCollider.Clear();
            _surfacesByBlock.Clear();
            _passages.Clear();

            var markers = new List<BlockConnectionGraph.Marker>();
            foreach (var entry in _blockIds)
            {
                AppendBlock(entry.Key, entry.Value, markers);
            }

            return markers;
        }

        // 移動した1個を読み直します。無効になったブロックも、空のリストで古い接続点を置き換えます。
        public bool TryRefreshBlock(BlockAuthoring block, List<BlockConnectionGraph.Marker> markers, HashSet<SurfaceId> changed)
        {
            if (!_blockIds.TryGetValue(block, out int blockId))
            {
                return false;
            }

            MarkUpdatedSurfaces(block, changed);
            RemoveSurfaces(block);
            _poses.Remove(block);

            markers.Clear();
            AppendBlock(block, blockId, markers);
            MarkUpdatedSurfaces(block, changed);
            return true;
        }

        // ブロック1個から、プレイヤーが立てる面と、その面にある接続点を取り出します。
        private void AppendBlock(BlockAuthoring block, int blockId, List<BlockConnectionGraph.Marker> markers)
        {
            if (block == null || !block.isActiveAndEnabled)
            {
                return;
            }

            // Pivot の位置を半マス刻みに直し、上下・前後がステージの軸に揃っていることを確かめます。
            Transform pivot = block.Pivot;
            if (pivot == null || !TryQuantize(pivot.position - GridOrigin, out Vector3Int position) ||
                !CameraViewKey.TryGetAxis(pivot.up, out Vector3Int up) ||
                !CameraViewKey.TryGetAxis(pivot.forward, out Vector3Int forward))
            {
                Debug.LogWarning("ブロックの Pivot を半マス単位のグリッドと直交姿勢に揃えてください。", block);
                return;
            }

            _poses.Add(block, new GridBlockPose(position, CameraViewKey.FromAxes(up, forward)));
            IReadOnlyList<WalkableSurfaceAuthoring> authoring = block.Surfaces;
            // 通常ブロックでは Pivot を立つ場所、EdgeMarkers を縁の接続点とする1面を登録します。
            if (authoring == null || authoring.Count == 0)
            {
                AppendSurface(new SurfaceId(blockId, 0), block, pivot, block.SelectionCollider,
                    block.EdgeMarkers, WalkableSurfaceType.Normal, markers);
                return;
            }

            // 階段の上下などを指定してある場合は、Inspector で歩行可能にした面を1つずつ登録します。
            for (int index = 0; index < authoring.Count; index++)
            {
                WalkableSurfaceAuthoring source = authoring[index];
                if (source != null && source.IsWalkable)
                {
                    AppendSurface(new SurfaceId(blockId, index), block, source.Anchor, source.Collider,
                        source.Ports, source.Type, markers);
                }
            }

            AppendPassages(block, blockId);
        }

        // 面を1つ登録します。足元の位置と向きは Anchor、出入りできる縁の位置は ports から取ります。
        private void AppendSurface(SurfaceId id, BlockAuthoring block, Transform anchor, Collider collider,
            IReadOnlyList<Transform> ports, WalkableSurfaceType type, List<BlockConnectionGraph.Marker> markers)
        {
            if (anchor == null || collider == null || !CameraViewKey.TryGetAxis(anchor.up, out Vector3Int normal))
            {
                Debug.LogWarning("歩行面に Collider と直交する上方向の Anchor を設定してください。", block);
                return;
            }

            var surface = new WalkableSurface(id, block, anchor, collider, normal, type);
            if (TryCollectEdgeMarkers(surface, ports, markers))
            {
                RegisterSurface(surface);
            }
        }

        // 面の縁に置いた各目印を、全ブロック共通のマス目で測ります。
        private bool TryCollectEdgeMarkers(WalkableSurface surface, IReadOnlyList<Transform> ports,
            List<BlockConnectionGraph.Marker> markers)
        {
            BlockAuthoring block = surface.Block;
            int startIndex = markers.Count;
            for (int i = 0; ports != null && i < ports.Count; i++)
            {
                Transform marker = ports[i];
                if (marker == null || !marker.IsChildOf(block.transform) ||
                    !TryQuantize(marker.position - GridOrigin, out Vector3Int position))
                {
                    // 設定に問題があれば、ここまでに加えた分も取り消して、この面全体の登録を止めます。
                    markers.RemoveRange(startIndex, markers.Count - startIndex);
                    Debug.LogWarning("辺マーカーをブロックの子に配置し、半マス単位で揃えてください。", block);
                    return false;
                }

                markers.Add(new BlockConnectionGraph.Marker(surface, marker, position, i));
            }

            return true;
        }

        // 移動中は面番号、クリック時は Collider、ブロックを動かしたときは所属ブロックから探せます。
        private void RegisterSurface(WalkableSurface surface)
        {
            BlockAuthoring block = surface.Block;
            Collider collider = surface.Collider;
            _surfaces.Add(surface.Id, surface);
            if (!_surfacesByCollider.TryGetValue(collider, out List<WalkableSurface> surfaces))
            {
                surfaces = new List<WalkableSurface>();
                _surfacesByCollider.Add(collider, surfaces);
            }

            surfaces.Add(surface);
            if (!_surfacesByBlock.TryGetValue(block, out List<WalkableSurface> blockSurfaces))
            {
                blockSurfaces = new List<WalkableSurface>();
                _surfacesByBlock.Add(block, blockSurfaces);
            }

            blockSurfaces.Add(surface);
        }

        // 原点からの距離を半マス単位の整数にします。例えば横に1.5マスなら x は3です。
        // 丸めた位置から大きく離れていれば false を返し、ずれた目印が別の点と誤ってつながるのを防ぎます。
        public static bool TryQuantize(Vector3 position, out Vector3Int halfGridPosition)
        {
            Vector3 scaled = position * HalfGridUnitsPerWorldUnit;
            halfGridPosition = default;
            if (!(Mathf.Abs(scaled.x) <= MaxHalfGridCoordinate &&
                  Mathf.Abs(scaled.y) <= MaxHalfGridCoordinate &&
                  Mathf.Abs(scaled.z) <= MaxHalfGridCoordinate))
            {
                return false;
            }

            halfGridPosition = Vector3Int.RoundToInt(scaled);
            return (scaled - (Vector3)halfGridPosition).sqrMagnitude <=
                   SnapToleranceHalfGridUnits * SnapToleranceHalfGridUnits;
        }

        // 階段の上り・下りなど、同じブロック内で通れる方向を登録します。
        private void AppendPassages(BlockAuthoring block, int blockId)
        {
            IReadOnlyList<SurfacePassageAuthoring> passages = block.Passages;
            for (int index = 0; passages != null && index < passages.Count; index++)
            {
                SurfacePassageAuthoring source = passages[index];
                if (source == null ||
                    !_surfaces.TryGetValue(new SurfaceId(blockId, source.Entrance), out WalkableSurface entrance) ||
                    !_surfaces.TryGetValue(new SurfaceId(blockId, source.Exit), out WalkableSurface exit) ||
                    entrance == exit || !source.CanConnect(entrance, exit))
                {
                    Debug.LogWarning("通路の入口・出口を確認してください。階段には同じ法線、曲面には直交する法線と円弧の中心が必要です。", block);
                    continue;
                }

                if (source.Direction != PassageDirection.ExitToEntrance)
                {
                    AddPassage(new SurfacePassage(entrance, exit, source, reverse: false));
                }

                if (source.Direction != PassageDirection.EntranceToExit)
                {
                    AddPassage(new SurfacePassage(exit, entrance, source, reverse: true));
                }
            }
        }

        // 出発する面が分かれば、そこから通れる経路のリストを取り出せるようにします。
        private void AddPassage(SurfacePassage passage)
        {
            if (!_passages.TryGetValue(passage.From.Id, out List<SurfacePassage> passages))
            {
                passages = new List<SurfacePassage>();
                _passages.Add(passage.From.Id, passages);
            }

            passages.Add(passage);
        }

        // 移動前の歩行面を、面番号・Collider・ブロック内通路から引ける表から外します。
        private void RemoveSurfaces(BlockAuthoring block)
        {
            if (!_surfacesByBlock.Remove(block, out List<WalkableSurface> oldSurfaces))
            {
                return;
            }

            foreach (WalkableSurface surface in oldSurfaces)
            {
                _surfaces.Remove(surface.Id);
                _passages.Remove(surface.Id);
                List<WalkableSurface> shared = _surfacesByCollider[surface.Collider];
                shared.Remove(surface);
                if (shared.Count == 0)
                {
                    _surfacesByCollider.Remove(surface.Collider);
                }
            }
        }

        // 更新の影響を受けた面を記録します。Scene ビューやデバッグ表示で対象を確認できます。
        private void MarkUpdatedSurfaces(BlockAuthoring block, HashSet<SurfaceId> changed)
        {
            if (_surfacesByBlock.TryGetValue(block, out List<WalkableSurface> surfaces))
            {
                foreach (WalkableSurface surface in surfaces)
                {
                    changed.Add(surface.Id);
                }
            }
        }

        public WalkableSurface GetSurface(BlockAuthoring block, int localIndex = 0)
        {
            return block != null && _blockIds.TryGetValue(block, out int blockId) &&
                   _surfaces.TryGetValue(new SurfaceId(blockId, localIndex), out WalkableSurface surface) ? surface : null;
        }

        public bool HasAvailableSpecialSurface(BlockAuthoring block)
        {
            return _surfacesByBlock.TryGetValue(block, out List<WalkableSurface> surfaces) &&
                   surfaces.Exists(surface => surface.Type != WalkableSurfaceType.Normal && surface.IsAvailable);
        }

        // 同じ Collider を複数の面で使う場合も、当たった向きから歩行面を特定します。
        public WalkableSurface GetWalkableSurface(RaycastHit hit)
        {
            if (!_surfacesByCollider.TryGetValue(hit.collider, out List<WalkableSurface> surfaces))
            {
                return null;
            }

            foreach (WalkableSurface candidate in surfaces)
            {
                if (candidate.IsAvailable && Vector3.Dot(hit.normal, candidate.Normal) > 0.999f)
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}

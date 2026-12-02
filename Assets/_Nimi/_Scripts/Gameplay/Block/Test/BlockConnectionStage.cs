using System;
using System.Collections.Generic;
using UnityEngine;
using UnityCamera = UnityEngine.Camera;
using Stopwatch = System.Diagnostics.Stopwatch;
using AT.Camera.Core;

namespace AT.Block
{
    /// <summary>
    /// 同じシーンにあるブロックから24視点の接続を作り、現在のカメラ姿勢に応じてグラフを公開します。
    /// ブロックのクリック選択もこのコンポーネントが担当します。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class BlockConnectionStage : MonoBehaviour
    {
        private const float HalfGridUnitsPerWorldUnit = 2f;
        // Transform の誤差を吸収します。半マスを1とした座標の0.002は、ワールド座標の0.001に相当します。
        private const float SnapToleranceHalfGridUnits = 0.002f;
        // 投影キーの加減算が int の範囲に収まるよう、整数化した座標の絶対値を制限します。
        private const int MaxHalfGridCoordinate = 1_000_000;

        [SerializeField]
        [Tooltip("ICameraDirectionService を実装するステージのカメラコンポーネント")]
        private MonoBehaviour _cameraDirectionSource;

        private ICameraDirectionService _camera;
        private BlockConnectionGraph[] _graphs;
        private readonly Dictionary<BlockAuthoring, int> _blockIds = new();
        private readonly Dictionary<BlockAuthoring, GridBlockPose> _poses = new();
        private readonly Dictionary<SurfaceId, WalkableSurface> _surfaces = new();
        private readonly Dictionary<Collider, List<WalkableSurface>> _surfacesByCollider = new();
        private readonly Dictionary<BlockAuthoring, List<WalkableSurface>> _surfacesByBlock = new();
        private readonly Dictionary<SurfaceId, List<SurfacePassage>> _passages = new();
        private Vector3? _gridOrigin;
        private readonly HashSet<SurfaceId> _lastUpdated = new();
        private readonly SurfaceVisibilityCache _visibility = new();

        public int GraphVersion { get; private set; }
        public bool IsUpdating { get; private set; }
        public bool IsPreviewing { get; private set; }
        public Vector3 GridOrigin => _gridOrigin ?? Vector3.zero;
        public IEnumerable<BlockAuthoring> Blocks => _poses.Keys;
        public IEnumerable<WalkableSurface> Surfaces => _surfaces.Values;
        public CameraViewKey CurrentView => _camera?.ViewKey ?? default;
        public int UpdatedSurfaceCount => _lastUpdated.Count;
        public double LastBuildMilliseconds { get; private set; }
        public double LastRefreshMilliseconds { get; private set; }

        /// <summary>最後に確定したカメラ方位のグラフです。初期化前は null です。</summary>
        public BlockConnectionGraph ActiveGraph =>
            !IsUpdating && _cameraDirectionSource != null ? _graphs?[_camera.ViewKey.Index] : null;

        /// <summary>クリックで選択中のブロックです。選択がなければ null です。</summary>
        public BlockAuthoring SelectedBlock { get; private set; }

        /// <summary>選択が変わったときに通知します。選択解除時の引数は null です。</summary>
        public event Action<BlockAuthoring> SelectionChanged;

        private void Start()
        {
            if (_cameraDirectionSource == null || _cameraDirectionSource is not ICameraDirectionService camera)
            {
                Debug.LogError("BlockConnectionStage に ICameraDirectionService を実装するカメラを設定してください。", this);
                enabled = false;
                return;
            }

            _camera = camera;
            RegisterBlocks();
            RebuildGraphs();
            _camera.DirectionChangeStarted += OnDirectionChangeStarted;
        }

        private void OnEnable()
        {
            // 初回は Start で参照を設定し、再有効化時は購読だけを再開します。
            if (_camera != null)
            {
                _camera.DirectionChangeStarted += OnDirectionChangeStarted;
            }
        }

        private void OnDisable()
        {
            if (_camera != null)
            {
                _camera.DirectionChangeStarted -= OnDirectionChangeStarted;
            }

            SetSelection(null);
        }

        /// <summary>ステージ初期化後に、指定方位の事前計算済みグラフを取得します。</summary>
        public BlockConnectionGraph GetGraph(CameraDirection direction)
        {
            return GetGraph(new CameraViewKey((int)direction));
        }

        public BlockConnectionGraph GetGraph(CameraViewKey view) => _graphs?[view.Index];

        public void SetPlayerUp(Vector3Int up) => _camera?.SetOrbitAxis(up);

        public void SetBlockPreview(bool active)
        {
            IsPreviewing = active;
            if (active)
            {
                SetSelection(null);
            }
        }

        public WalkableSurface GetSurface(BlockAuthoring block, int localIndex = 0)
        {
            return block != null && _blockIds.TryGetValue(block, out int blockId) &&
                   _surfaces.TryGetValue(new SurfaceId(blockId, localIndex), out WalkableSurface surface) ? surface : null;
        }

        public WalkableSurface GetSurface(SurfaceId id) => _surfaces.GetValueOrDefault(id);

        /// <summary>指定視点での面の代表点の奥行きと遮蔽です。画面上のクリックは実際に当たった位置で判定します。</summary>
        public bool TryGetSurfaceVisibility(SurfaceId id, CameraViewKey view, out (float Depth, bool Visible) sample)
        {
            return _visibility.TryGet(id, view, out sample);
        }

        public bool TryGetPose(BlockAuthoring block, out GridBlockPose pose)
        {
            return _poses.TryGetValue(block, out pose);
        }

        public bool IsGridPosition(Vector3 worldPosition) => TryQuantize(worldPosition - GridOrigin, out _);

        public bool SnapGroupToGrid(Transform group, BlockAuthoring reference)
        {
            Transform pivot = reference.Pivot;
            if (!TryQuantize(pivot.position - GridOrigin, out Vector3Int position) ||
                !CameraViewKey.TryGetAxis(pivot.up, out Vector3Int up) ||
                !CameraViewKey.TryGetAxis(pivot.forward, out Vector3Int forward))
            {
                return false;
            }

            // グループ原点が任意座標でも、歩行面の基準を整数グリッドから復元できます。
            Quaternion basis = CameraViewKey.FromAxes(up, forward).Rotation;
            group.rotation = (basis * Quaternion.Inverse(pivot.rotation)) * group.rotation;
            group.position += GridOrigin + (Vector3)position * 0.5f - pivot.position;
            return true;
        }

        /// <summary>画面上の座標から、その位置で選択できるブロックを調べます。</summary>
        /// <param name="screenPosition">画面左下を原点とするピクセル座標です。</param>
        /// <param name="block">選択できるブロックです。選択不可の場合は null です。</param>
        /// <returns>レイが最初に当たった面が、登録済みブロックの歩行面なら true です。</returns>
        public bool TryPick(Vector2 screenPosition, out BlockAuthoring block)
        {
            return TryPick(screenPosition, out block, out _);
        }

        /// <summary>クリック対象を記録し、選択したブロックと歩行面上の正確な位置を返します。</summary>
        public bool TrySelect(Vector2 screenPosition, out BlockAuthoring block, out Vector3 position)
        {
            bool found = TryPick(screenPosition, out block, out position);
            SetSelection(block);
            return found;
        }

        /// <summary>クリック位置で選べる面と、そのワールド座標を調べます。</summary>
        public bool TryPick(Vector2 screenPosition, out BlockAuthoring block, out Vector3 position)
        {
            bool picked = TryPickSurface(screenPosition, out WalkableSurface surface, out position);
            block = surface?.Block;
            return picked;
        }

        public bool TrySelectSurface(Vector2 screenPosition, out WalkableSurface surface)
        {
            bool found = TryPickSurface(screenPosition, out surface, out _);
            SetSelection(surface?.Block);
            return found;
        }

        public bool TryPickSurface(Vector2 screenPosition, out WalkableSurface surface, out Vector3 position)
        {
            surface = null;
            position = default;
            if (IsUpdating || IsPreviewing || !TryGetView(out UnityCamera camera, out bool isRotating) || isRotating ||
                !camera.pixelRect.Contains(screenPosition))
            {
                return false;
            }

            // 一番手前の Collider だけを調べます。手前の側面や地形も奥の面へのクリックを遮ります。
            // クリックの遮蔽は接続グラフと独立しているため、奥に隠れたブロックの接続も保持されます。
            Ray ray = camera.ScreenPointToRay(screenPosition);
            if (!TryGetWalkableHit(ray, camera.farClipPlane - camera.nearClipPlane, camera.cullingMask, out surface, out RaycastHit hit))
            {
                return false;
            }

            position = hit.point;
            return true;
        }

        /// <summary>ステージの描画カメラと、視点が回転中かどうかを取得します。</summary>
        public bool TryGetView(out UnityCamera camera, out bool isRotating)
        {
            camera = null;
            isRotating = false;
            if (!isActiveAndEnabled || _cameraDirectionSource == null || !_cameraDirectionSource.isActiveAndEnabled || _camera == null)
            {
                return false;
            }

            camera = _camera.MainCamera;
            isRotating = _camera.IsRotating;
            return camera != null;
        }

        /// <summary>平行投影カメラの視線方向に、指定位置の後ろにある最初の歩行面を探します。</summary>
        public bool TryProjectOntoWalkableFace(Vector3 worldPosition, out RaycastHit hit)
        {
            hit = default;
            if (!TryGetView(out UnityCamera camera, out _) || !camera.orthographic)
            {
                return false;
            }

            Vector3 forward = camera.transform.forward;
            float depth = Vector3.Dot(worldPosition - camera.transform.position, forward);
            if (depth < camera.nearClipPlane || depth >= camera.farClipPlane)
            {
                return false;
            }

            // 基準点が面と同じ位置でも拾えるように、レイをわずかにカメラ側から開始します。
            float offset = Mathf.Min(0.001f, depth - camera.nearClipPlane);
            Ray ray = new Ray(worldPosition - forward * offset, forward);
            return TryGetWalkableHit(ray, camera.farClipPlane - depth + offset, camera.cullingMask, out _, out hit);
        }

        private bool TryGetWalkableHit(Ray ray, float maxDistance, int cullingMask, out WalkableSurface surface, out RaycastHit hit)
        {
            surface = null;
            hit = default;
            if (!Physics.Raycast(ray, out hit, maxDistance, Physics.DefaultRaycastLayers & cullingMask, QueryTriggerInteraction.Ignore) ||
                !_surfacesByCollider.TryGetValue(hit.collider, out List<WalkableSurface> surfaces))
            {
                return false;
            }

            foreach (WalkableSurface candidate in surfaces)
            {
                if (candidate.IsAvailable && Vector3.Dot(hit.normal, candidate.Normal) > 0.999f)
                {
                    surface = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>取得したハンドルを解放するまで、カメラの方位を固定します。</summary>
        public ICameraRotationLock TryLockCameraRotation()
        {
            return isActiveAndEnabled && _cameraDirectionSource != null && _cameraDirectionSource.isActiveAndEnabled
                ? _camera?.TryLockRotation()
                : null;
        }

        private void RegisterBlocks()
        {
            var rootBlocks = new List<BlockAuthoring>();
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(true, rootBlocks);
                foreach (BlockAuthoring block in rootBlocks)
                {
                    _blockIds.Add(block, _blockIds.Count + 1);
                    if (!_gridOrigin.HasValue && block.isActiveAndEnabled && block.Pivot != null)
                    {
                        _gridOrigin = block.Pivot.position;
                    }
                }
            }
        }

        /// <summary>確定したグリッド姿勢を取り込み、全視点のグラフを一括で公開します。</summary>
        public void RebuildGraphs()
        {
            long start = Stopwatch.GetTimestamp();
            IsUpdating = true;
            try
            {
                _lastUpdated.Clear();
                _poses.Clear();
                _surfaces.Clear();
                _surfacesByCollider.Clear();
                _surfacesByBlock.Clear();
                _passages.Clear();
                var markers = new List<BlockConnectionGraph.Marker>();
                foreach (KeyValuePair<BlockAuthoring, int> entry in _blockIds)
                {
                    AppendBlock(entry.Key, entry.Value, markers);
                }

                _graphs = BlockConnectionBuilder.Build(markers.ToArray());
                foreach (BlockConnectionGraph graph in _graphs)
                {
                    graph.SetPassageIndex(_passages);
                }

                if (TryGetView(out UnityCamera camera, out _))
                {
                    _visibility.Rebuild(_blockIds.Keys, _surfaces, Physics.DefaultRaycastLayers & camera.cullingMask, camera.farClipPlane);
                }
                _lastUpdated.UnionWith(_surfaces.Keys);
                GraphVersion++;
            }
            finally
            {
                IsUpdating = false;
                LastBuildMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            }
        }

        /// <summary>移動したブロックの投影位置だけを更新します。旧位置と新位置の両方が対象です。</summary>
        public void RefreshBlocks(IReadOnlyList<BlockAuthoring> blocks)
        {
            if (_graphs == null)
            {
                RebuildGraphs();
                return;
            }

            long start = Stopwatch.GetTimestamp();
            IsUpdating = true;
            try
            {
                _lastUpdated.Clear();
                var markers = new List<BlockConnectionGraph.Marker>();
                foreach (BlockAuthoring block in blocks)
                {
                    if (!_blockIds.TryGetValue(block, out int blockId))
                    {
                        continue;
                    }

                    MarkUpdatedSurfaces(block);
                    RemoveSurfaces(block);
                    _poses.Remove(block);
                    markers.Clear();
                    AppendBlock(block, blockId, markers);
                    MarkUpdatedSurfaces(block);
                    foreach (BlockConnectionGraph graph in _graphs)
                    {
                        graph.ReplaceMarkers(block, markers, _lastUpdated);
                    }
                }

                if (TryGetView(out UnityCamera camera, out _))
                {
                    _visibility.Refresh(blocks, _surfaces, _lastUpdated, Physics.DefaultRaycastLayers & camera.cullingMask, camera.farClipPlane);
                }

                GraphVersion++;
            }
            finally
            {
                IsUpdating = false;
                LastRefreshMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            }
        }

        private void MarkUpdatedSurfaces(BlockAuthoring block)
        {
            if (_surfacesByBlock.TryGetValue(block, out List<WalkableSurface> surfaces))
            {
                foreach (WalkableSurface surface in surfaces)
                {
                    _lastUpdated.Add(surface.Id);
                }
            }
        }

        private void AppendBlock(BlockAuthoring block, int blockId, List<BlockConnectionGraph.Marker> markers)
        {
            if (block == null || !block.isActiveAndEnabled)
            {
                return;
            }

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
            if (authoring == null || authoring.Count == 0)
            {
                AppendSurface(new SurfaceId(blockId, 0), block, pivot, block.SelectionCollider,
                    block.EdgeMarkers, WalkableSurfaceType.Normal, markers);
                return;
            }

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

        private void AddPassage(SurfacePassage passage)
        {
            if (!_passages.TryGetValue(passage.From.Id, out List<SurfacePassage> passages))
            {
                passages = new List<SurfacePassage>();
                _passages.Add(passage.From.Id, passages);
            }

            passages.Add(passage);
        }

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

        private void AppendSurface(SurfaceId id, BlockAuthoring block, Transform anchor, Collider collider,
            IReadOnlyList<Transform> ports, WalkableSurfaceType type, List<BlockConnectionGraph.Marker> markers)
        {
            if (anchor == null || collider == null || !CameraViewKey.TryGetAxis(anchor.up, out Vector3Int normal))
            {
                Debug.LogWarning("歩行面に Collider と直交する上方向の Anchor を設定してください。", block);
                return;
            }

            var surface = new WalkableSurface(id, block, anchor, collider, normal, type);
            int startIndex = markers.Count;
            for (int i = 0; ports != null && i < ports.Count; i++)
            {
                Transform marker = ports[i];
                if (marker == null || !marker.IsChildOf(block.transform) ||
                    !TryQuantize(marker.position - GridOrigin, out Vector3Int position))
                {
                    markers.RemoveRange(startIndex, markers.Count - startIndex);
                    Debug.LogWarning("辺マーカーをブロックの子に配置し、半マス単位で揃えてください。", block);
                    return;
                }

                markers.Add(new BlockConnectionGraph.Marker(surface, marker, position, i));
            }

            _surfaces.Add(id, surface);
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

        private static bool TryQuantize(Vector3 position, out Vector3Int halfGridPosition)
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


        private void OnDirectionChangeStarted(CameraDirection _)
        {
            // 視点が変わると同じ画面位置でも別の面が見えるため、前の視点での選択を解除します。
            SetSelection(null);
        }

        private void SetSelection(BlockAuthoring block)
        {
            if (SelectedBlock == block)
            {
                return;
            }

            SelectedBlock = block;
            SelectionChanged?.Invoke(block);
        }

        private void DrawConnections()
        {
            // 接続、歩行面の法線、占有セルをステージ選択時に確認できます。
            BlockConnectionGraph graph = ActiveGraph;
            if (graph == null)
            {
                return;
            }

            foreach (BlockConnectionGraph.Connection connection in graph.EnumerateConnections())
            {
                Vector3 first = connection.First.Transform.position;
                Vector3 second = connection.Second.Transform.position;
                Gizmos.color = connection.IsPhysical ? Color.blue : new Color(0.65f, 0.35f, 1f);
                if (connection.IsPhysical)
                {
                    Gizmos.DrawSphere(first, 0.05f);
                }
                else
                {
                    Gizmos.DrawLine(first, second);
                    Gizmos.DrawWireSphere(first, 0.05f);
                    Gizmos.DrawWireSphere(second, 0.05f);
                }
            }

            if (SelectedBlock != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(SelectedBlock.Pivot.position, 0.2f);
            }
        }

        private void OnDrawGizmosSelected()
        {
            DrawConnections();
            foreach (WalkableSurface surface in _surfaces.Values)
            {
                if (surface.Anchor == null)
                {
                    continue;
                }

                bool obscured = TryGetSurfaceVisibility(surface.Id, CurrentView, out var sample) && !sample.Visible;
                Gizmos.color = !surface.IsAvailable ? Color.red : obscured ? Color.gray : Color.green;
                Vector3 origin = surface.Anchor.position;
                float radius = _lastUpdated.Contains(surface.Id) ? 0.1f : 0.06f;
                Gizmos.DrawWireSphere(origin, radius);
                Gizmos.DrawRay(origin, (Vector3)surface.Normal * 0.4f);
            }

            Gizmos.color = Color.gray;
            foreach (var pair in _poses)
            {
                foreach (Vector3Int center in GridOccupancy.EnumerateCenters(pair.Key, pair.Value))
                {
                    Gizmos.DrawWireCube(GridOrigin + (Vector3)center * 0.5f, Vector3.one);
                }
            }
        }
    }
}

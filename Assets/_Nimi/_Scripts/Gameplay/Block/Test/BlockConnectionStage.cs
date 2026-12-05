using System;
using System.Collections.Generic;
using UnityEngine;
using UnityCamera = UnityEngine.Camera;
using Stopwatch = System.Diagnostics.Stopwatch;
using AT.Camera.Core;

namespace AT.Block
{
    /// <summary>
    /// シーンに置いたブロックを集め、プレイヤーがどこへ渡れるかを調べる入口です。
    /// ゲーム開始時は Start → RegisterBlocks → RebuildGraphs の順に進みます。
    /// RebuildGraphs で各ブロックの接続点を集め、BlockConnectionGraph に渡します。
    /// クリック処理は BlockConnectionStage.Selection.cs、Scene ビューの描画は BlockConnectionStage.Gizmos.cs にあります。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed partial class BlockConnectionStage : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("ICameraDirectionService を実装するステージのカメラコンポーネント")]
        private MonoBehaviour _cameraDirectionSource;

        private ICameraDirectionService _camera;
        // カメラの上方向と方位で選べる、視点ごとの接続データです。
        private BlockConnectionGraph[] _graphs;
        private readonly BlockSurfaceRegistry _registry = new();
        private readonly HashSet<SurfaceId> _lastUpdated = new();
        private readonly SurfaceVisibilityCache _visibility = new();

        /// <summary>接続を更新するたびに増えます。移動中のプレイヤーが、保存した経路を使い続けられるか確認します。</summary>
        public int GraphVersion { get; private set; }
        public bool IsUpdating { get; private set; }
        public bool IsPreviewing { get; private set; }
        public Vector3 GridOrigin => _registry.GridOrigin;
        public IEnumerable<BlockAuthoring> Blocks => _registry.Poses.Keys;
        public IEnumerable<WalkableSurface> Surfaces => _registry.Surfaces.Values;
        public CameraViewKey CurrentView => _camera?.ViewKey ?? default;
        public int UpdatedSurfaceCount => _lastUpdated.Count;
        public double LastBuildMilliseconds { get; private set; }
        public double LastRefreshMilliseconds { get; private set; }

        /// <summary>現在の確定視点で使う接続データです。初回の計算が済むまでは null です。</summary>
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

            // 先に全ブロックとマス目の原点を確定し、それを使って最初の接続を作ります。
            _camera = camera;
            _registry.RegisterBlocks(gameObject.scene);
            RebuildGraphs();
            _camera.DirectionChangeStarted += OnDirectionChangeStarted;
        }

        /// <summary>
        /// 全ブロックから設定を読み直し、どの視点でどこへ渡れるかを作り直します。
        /// </summary>
        public void RebuildGraphs()
        {
            long start = Stopwatch.GetTimestamp();
            IsUpdating = true;
            try
            {
                _lastUpdated.Clear();
                var markers = _registry.CollectAllMarkers();
                _graphs = BlockConnectionGraph.BuildForAllViews(markers, _registry.Passages);

                if (TryGetView(out UnityCamera camera, out _))
                {
                    _visibility.Rebuild(_registry.RegisteredBlocks, _registry.Surfaces, Physics.DefaultRaycastLayers & camera.cullingMask, camera.farClipPlane);
                }
                _lastUpdated.UnionWith(_registry.Surfaces.Keys);
                GraphVersion++;
            }
            finally
            {
                IsUpdating = false;
                LastBuildMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            }
        }

        /// <summary>
        /// ブロックの移動や回転が確定したときに呼びます。例えば A を B の横から C の横へ動かすと、
        /// A と B の接続が消えるか、A と C が新たに接続するかを各視点で判定できるようにします。
        /// </summary>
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
                    if (!_registry.TryRefreshBlock(block, markers, _lastUpdated))
                    {
                        continue;
                    }

                    foreach (BlockConnectionGraph graph in _graphs)
                    {
                        graph.ReplaceMarkers(block, markers, _lastUpdated);
                    }
                }

                if (TryGetView(out UnityCamera camera, out _))
                {
                    _visibility.Refresh(blocks, _registry.Surfaces, _lastUpdated, Physics.DefaultRaycastLayers & camera.cullingMask, camera.farClipPlane);
                }

                GraphVersion++;
            }
            finally
            {
                IsUpdating = false;
                LastRefreshMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            }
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

        /// <summary>上方向と方位を指定して、その視点用の接続データを取得します。</summary>
        public BlockConnectionGraph GetGraph(CameraViewKey view) => _graphs?[view.Index];

        /// <summary>壁や天井へ移動したとき、プレイヤーの足元から頭への向きをカメラの回転軸にします。</summary>
        public void SetPlayerUp(Vector3Int up) => _camera?.SetOrbitAxis(up);

        /// <summary>ブロックを操作している最中は、確定前の配置へのクリック選択を止めます。</summary>
        public void SetBlockPreview(bool active)
        {
            IsPreviewing = active;
            if (active)
            {
                SetSelection(null);
            }
        }

        /// <summary>指定したブロックにある面を番号で調べます。普通のブロックの上面は0番です。</summary>
        public WalkableSurface GetSurface(BlockAuthoring block, int localIndex = 0) => _registry.GetSurface(block, localIndex);

        /// <summary>ブロックの移動後や接続の更新後に、同じ面の最新のデータを調べます。</summary>
        public WalkableSurface GetSurface(SurfaceId id) => _registry.Surfaces.GetValueOrDefault(id);

        /// <summary>指定視点での面の代表点の奥行きと遮蔽です。画面上のクリックは実際に当たった位置で判定します。</summary>
        public bool TryGetSurfaceVisibility(SurfaceId id, CameraViewKey view, out (float Depth, bool Visible) sample)
        {
            return _visibility.TryGet(id, view, out sample);
        }

        /// <summary>接続や重なりの判定に使った、確定済みの位置と向きを取得します。</summary>
        public bool TryGetPose(BlockAuthoring block, out GridBlockPose pose)
        {
            return _registry.Poses.TryGetValue(block, out pose);
        }

        /// <summary>ワールド座標が、ステージ共通の半マス刻みの位置に乗っているかを調べます。</summary>
        public bool IsGridPosition(Vector3 worldPosition) => BlockSurfaceRegistry.TryQuantize(worldPosition - GridOrigin, out _);

        /// <summary>基準ブロックの Pivot がマス目に揃うように、操作対象のグループ全体を補正します。</summary>
        public bool SnapGroupToGrid(Transform group, BlockAuthoring reference)
        {
            Transform pivot = reference.Pivot;
            if (!BlockSurfaceRegistry.TryQuantize(pivot.position - GridOrigin, out Vector3Int position) ||
                !CameraViewKey.TryGetAxis(pivot.up, out Vector3Int up) ||
                !CameraViewKey.TryGetAxis(pivot.forward, out Vector3Int forward))
            {
                return false;
            }

            // 基準ブロックの位置と向きのずれだけを補正して、グループ内の並びを保ちます。
            Quaternion basis = CameraViewKey.FromAxes(up, forward).Rotation;
            group.rotation = (basis * Quaternion.Inverse(pivot.rotation)) * group.rotation;
            group.position += GridOrigin + (Vector3)position * 0.5f - pivot.position;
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

        /// <summary>取得したハンドルを解放するまで、カメラの方位を固定します。</summary>
        public ICameraRotationLock TryLockCameraRotation()
        {
            return isActiveAndEnabled && _cameraDirectionSource != null && _cameraDirectionSource.isActiveAndEnabled
                ? _camera?.TryLockRotation()
                : null;
        }
    }
}

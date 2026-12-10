using System.Collections;
using System.Collections.Generic;

using UnityEngine;

using VContainer;

using AT.Camera.Core;

namespace AT.Block.New
{
    /// <summary>
    /// プレイ用ブロックを集め、カメラの確定視点に対応する接続と表示状態を更新します。
    /// </summary>
    [DisallowMultipleComponent]
    public class BlockConnectionStage : MonoBehaviour
    {
        // 直線上でも接続点が分かるよう、共有位置を小さな球で表示します。
        private const float ConnectionPointRadius = 0.05f;

        // マーカー間を等分し、1区間おきに描いて奥行きの差を点線で示します。
        private const int OpticalDepthSegmentCount = 16;

        // 接続点の投影を計算するときに参照するカメラの Transform です。
        [SerializeField] private Transform _projectionCamera;

        // Console で接続先を確認したいブロックを Inspector から指定します。
        [SerializeField] private BlockAuthoring _debugBlock;

        // 参照の確認を通過したブロックを登録順に保持します。
        private readonly List<BlockAuthoring> _blocks = new List<BlockAuthoring>();

        // このステージの接続計算に使う、VContainer 管理のサービスです。
        private BlockConnectionService _connectionService;

        // 描画カメラの取得と、回転完了の通知に使います。
        private ICameraDirectionService _cameraDirectionService;

        /// <summary>
        /// 接続計算の対象を取得します。リストをコピーして返します。
        /// </summary>
        public IReadOnlyList<BlockAuthoring> Blocks => new List<BlockAuthoring>(_blocks);

        /// <summary>
        /// 現在の確定視点について、登録済みブロックの IsActived をすべて更新したかを示します。
        /// </summary>
        public bool IsVisibilityReady { get; private set; }

        /// <summary>
        /// GameplayLifetimeScope に登録された接続サービスとカメラを受け取ります。
        /// </summary>
        [Inject]
        private void Construct(
            BlockConnectionService connectionService, ICameraDirectionService cameraDirectionService)
        {
            _connectionService = connectionService;
            _cameraDirectionService = cameraDirectionService;
        }

        /// <summary>
        /// ステージを再有効化したときに、描画カメラから遮蔽状態を取り直します。
        /// </summary>
        private void OnEnable()
        {
            if (_blocks.Count > 0)
            {
                StartCoroutine(RefreshVisibilityNextFrame());
            }
        }

        /// <summary>
        /// 一時的に無効になったステージの遮蔽状態を、移動判定から外します。
        /// </summary>
        private void OnDisable()
        {
            IsVisibilityReady = false;
        }

        /// <summary>
        /// ブロックを一度登録し、開始視点の接続と遮蔽状態を用意します。
        /// </summary>
        private void Start()
        {
            RegisterBlocks();

            if (_connectionService == null || _cameraDirectionService == null)
            {
                Debug.LogError("GameplayLifetimeScope の Blocks と Camera Controller を確認してください。", this);
                return;
            }

            _cameraDirectionService.DirectionChangeCompleted += OnDirectionChangeCompleted;

            if (_projectionCamera == null)
            {
                Debug.LogWarning("Projection Camera が未設定なので、通常接続を計算します。", this);
            }

            RebuildConnections();
            StartCoroutine(RefreshVisibilityNextFrame());
        }

        /// <summary>
        /// ステージの破棄時に通知を解除し、以降の回転でこのステージが呼ばれないようにします。
        /// </summary>
        private void OnDestroy()
        {
            if (_cameraDirectionService != null)
            {
                _cameraDirectionService.DirectionChangeCompleted -= OnDirectionChangeCompleted;
            }
        }

        /// <summary>
        /// 回転完了の通知を受け取り、確定した視点の接続と遮蔽状態を更新します。
        /// </summary>
        private void OnDirectionChangeCompleted(CameraDirection direction)
        {
            // 新しい接続を作る前に、前の視点の遮蔽状態を移動判定から外します。
            IsVisibilityReady = false;

            if (_projectionCamera != null)
            {
                RebuildConnections();
            }

            if (isActiveAndEnabled)
            {
                StartCoroutine(RefreshVisibilityNextFrame());
            }
        }

        /// <summary>足場の位置が確定したとき、現在の視点の接続と遮蔽状態を取り直します。</summary>
        public void RefreshAfterBlockMoved()
        {
            if (!isActiveAndEnabled || _connectionService == null || _cameraDirectionService == null)
            {
                return;
            }

            IsVisibilityReady = false;
            RebuildConnections();
            StartCoroutine(RefreshVisibilityNextFrame());
        }

        /// <summary>
        /// 描画カメラの姿勢が反映されたあと、登録済みブロックの IsActived を更新します。
        /// </summary>
        private IEnumerator RefreshVisibilityNextFrame()
        {
            // Cinemachine がフレーム後半で描画カメラを更新するため、次のフレームまで待ちます。
            yield return null;

            var camera = _cameraDirectionService.MainCamera;
            if (!isActiveAndEnabled || camera == null || _cameraDirectionService.IsRotating)
            {
                yield break;
            }

            foreach (BlockAuthoring block in _blocks)
            {
                if (block == null)
                {
                    continue;
                }

                bool isVisible = block.isActiveAndEnabled && block.Pivot != null &&
                    BlockVisibility.FindBlocker(camera, block, _blocks) == null;
                block.SetActive(isVisible);
            }

            // すべてのブロックを更新し終えてから、経路探索に使えるようにします。
            IsVisibilityReady = true;
        }

        /// <summary>
        /// 登録済みのブロックと確定したカメラ姿勢を使い、問い合わせ結果を更新します。
        /// </summary>
        private void RebuildConnections()
        {
            Quaternion? viewRotation = _projectionCamera != null ? _projectionCamera.rotation : null;
            // カーブは停止できる床とは別に集め、今の配置から通り抜けられる経路を計算します。
            BlockCurvePathPreview[] curves = GetComponentsInChildren<BlockCurvePathPreview>();
            _connectionService.Build(_blocks, viewRotation, curves);
            LogDebugConnections();
        }

        /// <summary>
        /// Play Modeで、計算済みの通常接続と錯視接続をSceneビューに表示します。
        /// </summary>
        private void OnDrawGizmos()
        {
            if (!Application.isPlaying || _connectionService == null)
            {
                return;
            }

            Color previousColor = Gizmos.color;

            foreach (BlockAuthoring source in _blocks)
            {
                if (source == null || source.Pivot == null)
                {
                    continue;
                }

                foreach (BlockConnectionService.Connection connection in _connectionService.GetConnections(source))
                {
                    BlockAuthoring destination = connection.Destination;

                    // 往復分のデータがあるので、IDが小さい側からの接続だけを描きます。
                    if (destination == null || source.Id >= destination.Id ||
                        destination.Pivot == null || connection.FromMarker == null || connection.ToMarker == null)
                    {
                        continue;
                    }

                    if (connection.Curves != null)
                    {
                        // 円弧は各カーブで描いているので、ここでは床から出入りする部分を描きます。
                        Gizmos.color = Color.cyan;
                        Gizmos.DrawLine(source.Pivot.position, connection.FromMarker.position);
                        Gizmos.DrawLine(connection.ToMarker.position, destination.Pivot.position);
                        if (connection.IsOptical)
                        {
                            Gizmos.color = Color.magenta;
                            DrawDottedDepth(connection.FromMarker.position, connection.Curves[0].Start);
                            DrawDottedDepth(connection.Curves[connection.Curves.Count - 1].End, connection.ToMarker.position);
                        }

                        continue;
                    }

                    if (connection.IsOptical)
                    {
                        DrawOpticalConnection(
                            source.Pivot.position, destination.Pivot.position,
                            connection.FromMarker.position, connection.ToMarker.position);
                        continue;
                    }

                    // 通常接続の2点は同じ位置にあるため、中点を共通の接続点として使います。
                    Gizmos.color = Color.green;
                    Vector3 connectionPoint = (connection.FromMarker.position + connection.ToMarker.position) * 0.5f;
                    Gizmos.DrawLine(source.Pivot.position, connectionPoint);
                    Gizmos.DrawLine(connectionPoint, destination.Pivot.position);
                    Gizmos.DrawSphere(connectionPoint, ConnectionPointRadius);
                }
            }

            Gizmos.color = previousColor;
        }

        /// <summary>
        /// 各ブロックの Pivot から接続点までを実線で描き、2点の奥行きの差を点線で示します。
        /// </summary>
        private static void DrawOpticalConnection(
            Vector3 fromPivot, Vector3 toPivot, Vector3 fromMarker, Vector3 toMarker)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(fromPivot, fromMarker);
            Gizmos.DrawLine(toPivot, toMarker);
            Gizmos.DrawSphere(fromMarker, ConnectionPointRadius);
            Gizmos.DrawSphere(toMarker, ConnectionPointRadius);
            DrawDottedDepth(fromMarker, toMarker);
        }

        /// <summary>画面では重なる2点の、奥行き方向の間隔を点線で示します。</summary>
        private static void DrawDottedDepth(Vector3 fromMarker, Vector3 toMarker)
        {
            for (int segmentIndex = 0; segmentIndex < OpticalDepthSegmentCount; segmentIndex += 2)
            {
                float start = (float)segmentIndex / OpticalDepthSegmentCount;
                float end = (float)(segmentIndex + 1) / OpticalDepthSegmentCount;

                Gizmos.DrawLine(
                    Vector3.Lerp(fromMarker, toMarker, start),
                    Vector3.Lerp(fromMarker, toMarker, end));
            }
        }

        /// <summary>
        /// BlocksRoot の配下から、接続計算に必要な参照を持つブロックを登録します。
        /// </summary>
        private void RegisterBlocks()
        {
            var rootBlocks = new List<BlockAuthoring>();
            GetComponentsInChildren(true, rootBlocks);

            foreach (BlockAuthoring block in rootBlocks)
            {
                if (block == null || !block.isActiveAndEnabled)
                {
                    continue;
                }

                // カーブ本体に停止用の Pivot がない場合は、通過用データとしてだけ扱います。
                if ((block.Pivot == null && block.TryGetComponent<BlockCurvePathPreview>(out _)) ||
                    !HasRequiredReferences(block))
                {
                    continue;
                }

                block.SetId(_blocks.Count);
                _blocks.Add(block);
            }

            Debug.Log($"接続計算の対象として {_blocks.Count} 個のブロックを登録しました。", this);
        }

        /// <summary>
        /// 後続の計算が、立つ位置とすべての接続点を読み取れることを確認します。
        /// </summary>
        private static bool HasRequiredReferences(BlockAuthoring block)
        {
            if (block.Pivot == null)
            {
                Debug.LogWarning($"{block.name} の Pivot が未設定です。", block);
                return false;
            }

            IReadOnlyList<Transform> markers = block.EdgeMarkers;
            if (markers == null || markers.Count == 0)
            {
                Debug.LogWarning($"{block.name} に Edge Markers が設定されていません。", block);
                return false;
            }

            for (int index = 0; index < markers.Count; index++)
            {
                if (markers[index] == null)
                {
                    Debug.LogWarning($"{block.name} の Edge Markers の要素 {index} が未設定です。", block);
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 確認対象のブロックから渡れる相手と、渡る両端の接続点を表示します。
        /// </summary>
        private void LogDebugConnections()
        {
            if (_debugBlock == null)
            {
                return;
            }

            IReadOnlyList<BlockConnectionService.Connection> connections =
                _connectionService.GetConnections(_debugBlock);

            int viewIndex = _cameraDirectionService.ViewKey.Index;
            Debug.Log($"視点 {viewIndex} で {_debugBlock.name} の接続数は {connections.Count} です。", _debugBlock);

            foreach (BlockConnectionService.Connection connection in connections)
            {
                string kind = connection.IsOptical ? "錯視" : "通常";
                if (connection.Curves != null)
                {
                    kind = $"カーブ通過・{kind}";
                }

                Debug.Log(
                    $"[{kind}] {_debugBlock.name} [{connection.FromMarker.name}] → " +
                    $"{connection.Destination.name} [{connection.ToMarker.name}]",
                    _debugBlock);
            }
        }
    }
}

using System;
using System.Collections.Generic;

using UnityEngine;
using UnityCamera = UnityEngine.Camera;

using AT.Block;
using AT.Player;

namespace AT.Crystal
{
    /// <summary>ステージ内のクリスタルを、カメラ平面上でプレイヤーと照合します。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class CrystalCollectionStage : MonoBehaviour
    {
        [SerializeField] private BlockConnectionStage _blocks;
        [SerializeField] private PlayerClickMovement _player;
        [SerializeField, Min(0f), Tooltip("カメラ平面に投影した足元とクリスタルの取得許容距離。単位はワールド座標です。")]
        private float _pickupRadius = 0.2f;

        private readonly List<CrystalCollectible> _crystals = new();
        private readonly HashSet<CrystalCollectible> _waitForSeparation = new();
        private int _resumePickupFrame;

        public int CollectedCount { get; private set; }
        public event Action<CrystalCollectible> CrystalCollected;

        private void Start()
        {
            if (_blocks == null || _player == null)
            {
                Debug.LogError("CrystalCollectionStage にブロック管理とプレイヤーを設定してください。", this);
                enabled = false;
                return;
            }

            var rootCrystals = new List<CrystalCollectible>();
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(true, rootCrystals);
                _crystals.AddRange(rootCrystals);
            }
        }

        public bool[] CaptureCollected()
        {
            var collected = new bool[_crystals.Count];
            for (int i = 0; i < _crystals.Count; i++)
            {
                collected[i] = _crystals[i] != null && _crystals[i].IsCollected;
            }

            return collected;
        }

        /// <summary>取得演出と通知を発火させず、履歴に保存した取得状態へ戻します。</summary>
        public void RestoreCollected(bool[] collected)
        {
            if (collected == null || collected.Length != _crystals.Count)
            {
                return;
            }

            CollectedCount = 0;
            _resumePickupFrame = Time.frameCount + 1;
            for (int i = 0; i < _crystals.Count; i++)
            {
                CrystalCollectible crystal = _crystals[i];
                if (crystal == null)
                {
                    continue;
                }

                if (crystal.IsCollected && !collected[i])
                {
                    _waitForSeparation.Add(crystal);
                }
                else if (collected[i])
                {
                    _waitForSeparation.Remove(crystal);
                }

                crystal.RestoreCollected(collected[i]);
                CollectedCount += collected[i] ? 1 : 0;
            }
        }

        private void OnDisable()
        {
            HideShadows();
        }

        private void LateUpdate()
        {
            // 描画カメラとプレイヤーの位置がそのフレームで更新されてから、取得と影の判定を行います。
            if (_blocks == null || !_blocks.TryGetView(out UnityCamera camera, out bool isRotating) || !camera.orthographic)
            {
                HideShadows();
                return;
            }

            Transform view = camera.transform;
            Vector3 playerPosition = default;
            bool canCollect = Time.frameCount >= _resumePickupFrame && !isRotating && !_blocks.IsPreviewing && !_blocks.IsUpdating &&
                              _player != null && _player.isActiveAndEnabled && _player.CurrentBlock != null;
            if (canCollect)
            {
                playerPosition = _player.transform.position;
                canCollect = IsDepthVisible(camera, playerPosition);
            }

            foreach (CrystalCollectible crystal in _crystals)
            {
                if (crystal == null || !crystal.isActiveAndEnabled || crystal.IsCollected)
                {
                    continue;
                }

                Vector3 anchor = crystal.AnchorPosition;
                bool overlaps = canCollect && IsDepthVisible(camera, anchor) && OverlapsInView(playerPosition - anchor, view);
                if (canCollect && !overlaps)
                {
                    _waitForSeparation.Remove(crystal);
                }

                if (overlaps && !_waitForSeparation.Contains(crystal) && crystal.TryCollect())
                {
                    CollectedCount++;
                    CrystalCollected?.Invoke(crystal);
                    continue;
                }

                if (_blocks.TryProjectOntoWalkableFace(anchor, out RaycastHit hit))
                {
                    crystal.PlaceShadow(hit);
                }
                else
                {
                    crystal.HideShadow();
                }
            }
        }

        private bool OverlapsInView(Vector3 offset, Transform view)
        {
            // 平行投影の横と縦の差だけを比較すると、奥行き、ズーム、解像度に関係なく重なりを判定できます。
            float horizontal = Vector3.Dot(offset, view.right);
            float vertical = Vector3.Dot(offset, view.up);
            return horizontal * horizontal + vertical * vertical <= _pickupRadius * _pickupRadius;
        }

        private static bool IsDepthVisible(UnityCamera camera, Vector3 worldPosition)
        {
            float depth = Vector3.Dot(worldPosition - camera.transform.position, camera.transform.forward);
            return depth >= camera.nearClipPlane && depth <= camera.farClipPlane;
        }

        private void HideShadows()
        {
            foreach (CrystalCollectible crystal in _crystals)
            {
                if (crystal != null)
                {
                    crystal.HideShadow();
                }
            }
        }
    }
}

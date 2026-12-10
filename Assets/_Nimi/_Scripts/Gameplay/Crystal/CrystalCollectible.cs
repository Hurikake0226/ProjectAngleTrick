using System;

using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AT.Crystal
{
    /// <summary>クリスタルの基準点と、影・取得演出を管理します。</summary>
    [DisallowMultipleComponent]
    public sealed class CrystalCollectible : MonoBehaviour
    {
        private const float ShadowProjectionDepth = 0.02f;
        private const float CollectionEffectLifetime = 2f;

        [SerializeField] private DecalProjector _shadow;
        [SerializeField] private ParticleSystem _collectionEffect;
        [SerializeField] private Vector3 _effectLocalOffset = new Vector3(0f, 0.5f, 0f);

        /// <summary>モデルの演出位置とは別に、Prefab のルートを取得と影の共通基準にします。</summary>
        public Vector3 AnchorPosition => transform.position;

        /// <summary>このクリスタルを取得したかを示します。</summary>
        public bool IsCollected { get; private set; }

        /// <summary>取得済み状態と取得演出を設定したあと、その取得を通知します。</summary>
        public event Action Collected;

        private void Awake()
        {
            if (_shadow != null)
            {
                // 薄い投影範囲にし、選んだ上面より下にあるブロックや側面への影の回り込みを抑えます。
                _shadow.pivot = Vector3.zero;
                Vector3 size = _shadow.size;
                _shadow.size = new Vector3(size.x, size.y, ShadowProjectionDepth);
                HideShadow();
            }
        }

        private void OnDisable()
        {
            HideShadow();
        }

        internal void PlaceShadow(RaycastHit hit)
        {
            if (_shadow != null)
            {
                Quaternion rotation = Quaternion.FromToRotation(Vector3.forward, -hit.normal);
                _shadow.transform.SetPositionAndRotation(hit.point, rotation);
                _shadow.enabled = true;
            }
        }

        internal void HideShadow()
        {
            if (_shadow != null)
            {
                _shadow.enabled = false;
            }
        }

        internal bool TryCollect()
        {
            if (IsCollected || !isActiveAndEnabled)
            {
                return false;
            }

            IsCollected = true;
            gameObject.SetActive(false);

            if (_collectionEffect != null)
            {
                ParticleSystem effect = Instantiate(
                    _collectionEffect, transform.TransformPoint(_effectLocalOffset), Quaternion.identity);

                if (effect.gameObject.scene != gameObject.scene)
                {
                    SceneManager.MoveGameObjectToScene(effect.gameObject, gameObject.scene);
                }

                // ルートの短い再生時間で削除されると、子のパーティクルが最後まで表示されません。
                ParticleSystem.MainModule effectSettings = effect.main;
                effectSettings.stopAction = ParticleSystemStopAction.None;
                effect.Play(withChildren: true);
                Destroy(effect.gameObject, CollectionEffectLifetime);
            }

            Collected?.Invoke();
            return true;
        }

        internal void RestoreCollected(bool collected)
        {
            if (IsCollected != collected)
            {
                IsCollected = collected;
                gameObject.SetActive(!collected);
            }
        }
    }
}

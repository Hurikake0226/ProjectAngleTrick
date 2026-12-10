using System;

using UnityEngine;

namespace AT.Crystal.New
{
    /// <summary>このステージのクリスタルを数え、全取得したときにクリアを通知します。</summary>
    [DisallowMultipleComponent]
    public sealed class CrystalStageProgress : MonoBehaviour
    {
        // Crystals 配下を開始時に登録し、取得で非表示になったあとも参照を保持します。
        private CrystalCollectible[] _crystals = Array.Empty<CrystalCollectible>();

        /// <summary>このステージで取得するクリスタルの総数です。</summary>
        public int TotalCount => _crystals.Length;

        /// <summary>登録したクリスタルのうち、取得済みの数です。</summary>
        public int CollectedCount { get; private set; }

        /// <summary>全取得を判定したあと、同じプレイ中の重複通知を防ぎます。</summary>
        public bool IsCleared { get; private set; }

        /// <summary>最後の1個を取得してクリアしたとき、一度だけ通知します。</summary>
        public event Action StageCleared;

        /// <summary>この親オブジェクトの配下から、クリア対象を集めます。</summary>
        private void Awake()
        {
            _crystals = GetComponentsInChildren<CrystalCollectible>(includeInactive: true);

            if (TotalCount == 0)
            {
                Debug.LogWarning("Crystal Stage Progress はクリスタルの親に追加してください。", this);
            }
        }

        /// <summary>各クリスタルの取得通知を受け取り、現在の進捗を読み取ります。</summary>
        private void OnEnable()
        {
            foreach (CrystalCollectible crystal in _crystals)
            {
                if (crystal != null)
                {
                    crystal.Collected += RefreshProgress;
                }
            }

            RefreshProgress();
        }

        /// <summary>無効になったときに購読を解除し、再有効化で通知が重複するのを防ぎます。</summary>
        private void OnDisable()
        {
            foreach (CrystalCollectible crystal in _crystals)
            {
                if (crystal != null)
                {
                    crystal.Collected -= RefreshProgress;
                }
            }
        }

        /// <summary>取得済み状態を数え直し、全取得に達したときクリアに切り替えます。</summary>
        private void RefreshProgress()
        {
            int count = 0;
            foreach (CrystalCollectible crystal in _crystals)
            {
                if (crystal != null && crystal.IsCollected)
                {
                    count++;
                }
            }

            CollectedCount = count;

            if (TotalCount == 0)
            {
                return;
            }

            Debug.Log($"クリスタル {CollectedCount}/{TotalCount}", this);

            if (IsCleared || CollectedCount < TotalCount)
            {
                return;
            }

            IsCleared = true;
            Debug.Log("ステージクリア", this);
            StageCleared?.Invoke();
        }
    }
}

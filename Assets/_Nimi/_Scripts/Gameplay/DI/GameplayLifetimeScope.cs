using UnityEngine;
using VContainer;
using VContainer.Unity;
using AT.Camera;
using AT.Camera.Core;
using AT.Block.New;

namespace AT.Gameplay.DI
{
    /// <summary>
    /// ゲームシーン内のライフタイムスコープ
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameplayLifetimeScope : LifetimeScope
    {
        [SerializeField] private GameCameraController _cameraController;
        [SerializeField] private BlockConnectionStage _blocks;


        protected override void Configure(IContainerBuilder builder)
        {
            // カメラ関連登録
            if (_cameraController != null)
            {
                builder.RegisterComponent(_cameraController).As<ICameraDirectionService>();
            }

            RegisterIfPresent(builder, _blocks);



            // ブロック接続サービスを登録 (ブロック同士の接続計算)
            builder.Register<BlockConnectionService>(Lifetime.Scoped);
        }


        // Inspecterにコンポーネントを登録しているか確認する。null の場合は警告を出します。
        private static void RegisterIfPresent<T>(IContainerBuilder builder, T component) where T : MonoBehaviour
        {
            if (component != null)
            {
                builder.RegisterComponent(component);
            }
            else
            {
                Debug.LogWarning($"Component of type {typeof(T).Name} is not present in the scene.");
            }   
        }
    }
}

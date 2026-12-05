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
            // シーンが所有するコンポーネントを登録します。既存シーンの任意参照は空でも起動できます。
            if (_cameraController != null)
            {
                builder.RegisterComponent(_cameraController).As<ICameraDirectionService>();
            }


            RegisterIfPresent(builder, _blocks);

        }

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

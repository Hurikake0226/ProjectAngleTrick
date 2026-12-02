using UnityEngine;
using VContainer;
using VContainer.Unity;
using AT.Camera;
using AT.Camera.Core;
using AT.Block;
using AT.Crystal;
using AT.Gimmick;
using AT.Player;

namespace AT.Gameplay.DI
{
    [DisallowMultipleComponent]
    public sealed class GameplayLifetimeScope : LifetimeScope
    {
        [SerializeField] private GameCameraController _cameraController;
        [SerializeField] private BlockConnectionStage _blocks;
        [SerializeField] private PlayerClickMovement _player;
        [SerializeField] private CrystalCollectionStage _crystals;

        protected override void Configure(IContainerBuilder builder)
        {
            // シーンが所有するコンポーネントを登録します。既存シーンの任意参照は空でも起動できます。
            if (_cameraController != null)
            {
                builder.RegisterComponent(_cameraController).As<ICameraDirectionService>();
            }

            RegisterIfPresent(builder, _blocks);
            RegisterIfPresent(builder, _player);
            RegisterIfPresent(builder, _crystals);
            RegisterIfPresent(builder, GetComponent<BlockDragStage>());
            RegisterIfPresent(builder, GetComponent<BlockRotationStage>());
            RegisterIfPresent(builder, GetComponent<StageHistory>());
        }

        private static void RegisterIfPresent<T>(IContainerBuilder builder, T component) where T : MonoBehaviour
        {
            if (component != null)
            {
                builder.RegisterComponent(component);
            }
        }
    }
}

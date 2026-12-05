using UnityEngine;
using System.Collections.Generic;
using VContainer;
using AT.Camera.Core;


namespace AT.Block.New
{
    public class BlockConnectionStage : MonoBehaviour
    {
        private readonly List<BlockAuthoring> _blocks = new List<BlockAuthoring>();


        [Inject] private ICameraDirectionService _camera;



        /// <summary>
        /// ステージ内のすべてのブロックを取得します。ブロックのIDは、辞書に登録された順序で割り当てられます。
        /// </summary>
        public IReadOnlyList<BlockAuthoring> Blocks => new List<BlockAuthoring>(_blocks);


        private void Awake()
        {
            RegisterBlocks();
        }


        // 子オブジェクトにあるブロックを取得する
        private void RegisterBlocks()
        {
            var rootBlocks = new List<BlockAuthoring>();

            // シーン内のすべてのルートオブジェクトを取得し、それぞれのルートオブジェクトから子オブジェクトにあるBlockAuthoringコンポーネントを取得する
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                // ルートオブジェクトの子オブジェクトにあるBlockAuthoringコンポーネントを取得する
                root.GetComponentsInChildren(true, rootBlocks);

                // 取得したブロックを辞書に登録し、IDを割り当てる
                foreach (BlockAuthoring block in rootBlocks)
                {
                    _blocks.Add(block);
                }
            }

            Debug.Log($"Registered {_blocks.Count} blocks.");
        }


        // ブロック同士の接続状況を表示する
        private void OnDrawGizmos()
        {
            
        }
    }
}

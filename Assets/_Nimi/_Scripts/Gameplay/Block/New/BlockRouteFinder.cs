using System;
using System.Collections.Generic;

namespace AT.Block.New
{
    /// <summary>
    /// 確定済みの接続一覧から、渡る回数が最少の経路を探します。
    /// </summary>
    public sealed class BlockRouteFinder
    {
        // 探索のたびに、ステージが確定した最新の接続一覧を参照します。
        private readonly BlockConnectionService _connectionService;

        /// <summary>
        /// ブロックごとの接続一覧を取得するため、ステージの接続サービスを受け取ります。
        /// </summary>
        public BlockRouteFinder(BlockConnectionService connectionService)
        {
            _connectionService = connectionService;
        }

        /// <summary>
        /// 登録済みの出発地点と目的地の間で、進入条件を満たすブロックを通る経路を返します。
        /// includeOptical を false にすると、通常接続だけを探索します。
        /// 到達できない場合は false、既に目的地にいる場合は空の経路で true を返します。
        /// </summary>
        public bool TryFindRoute(
            BlockAuthoring startBlock,
            BlockAuthoring goalBlock,
            Func<BlockAuthoring, bool> canEnter,
            out IReadOnlyList<BlockConnectionService.Connection> route,
            bool includeOptical = true)
        {
            route = Array.Empty<BlockConnectionService.Connection>();

            if (startBlock == null || goalBlock == null || canEnter == null)
            {
                return false;
            }

            if (startBlock == goalBlock)
            {
                return true;
            }

            // 先に見つけたブロックから調べると、渡る回数が少ない順になります。
            var queue = new Queue<BlockAuthoring>();

            // 出発地点は既に立っている場所です。進入条件を調べた候補もここに記録します。
            var checkedBlocks = new HashSet<BlockAuthoring> { startBlock };

            // 到着できたブロックごとに、直前のブロックと使った接続を覚えます。
            var previous = new Dictionary<BlockAuthoring,
                (BlockAuthoring From, BlockConnectionService.Connection Connection)>();
            queue.Enqueue(startBlock);

            while (queue.Count > 0)
            {
                BlockAuthoring current = queue.Dequeue();

                foreach (BlockConnectionService.Connection connection in _connectionService.GetConnections(current))
                {
                    // 今回使えない接続を除外してから、到着先を探索済みとして記録します。
                    if (!includeOptical && connection.IsOptical)
                    {
                        continue;
                    }

                    BlockAuthoring next = connection.Destination;
                    if (next == null || !checkedBlocks.Add(next) || !canEnter(next))
                    {
                        continue;
                    }

                    previous.Add(next, (current, connection));

                    if (next == goalBlock)
                    {
                        route = RestoreRoute(startBlock, goalBlock, previous);
                        return true;
                    }

                    queue.Enqueue(next);
                }
            }

            return false;
        }

        /// <summary>
        /// 目的地から記録を逆にたどり、出発地点から渡る順番に並べ直します。
        /// </summary>
        private static IReadOnlyList<BlockConnectionService.Connection> RestoreRoute(
            BlockAuthoring startBlock,
            BlockAuthoring goalBlock,
            Dictionary<BlockAuthoring, (BlockAuthoring From, BlockConnectionService.Connection Connection)> previous)
        {
            var route = new List<BlockConnectionService.Connection>();
            BlockAuthoring current = goalBlock;

            while (current != startBlock)
            {
                var step = previous[current];
                route.Add(step.Connection);
                current = step.From;
            }

            route.Reverse();
            return route.AsReadOnly();
        }
    }
}

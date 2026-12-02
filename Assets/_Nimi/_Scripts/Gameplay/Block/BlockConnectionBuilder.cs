using System;
using System.Collections.Generic;

using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

using AT.Camera.Core;

namespace AT.Block
{
    // 24方向分の接続を「投影位置が同じマーカーのまとまり」として作ります。
    internal static class BlockConnectionBuilder
    {
        internal const int DirectionCount = CameraViewKey.Count;

        private struct ViewBasis
        {
            public int3 Right;
            public int3 Up;
            public int3 Forward;
        }

        private struct ProjectedMarker : IComparable<ProjectedMarker>
        {
            public int Direction;
            public int2 Key;
            public int MarkerIndex;

            public int CompareTo(ProjectedMarker other)
            {
                int order = Direction.CompareTo(other.Direction);
                if (order != 0)
                {
                    return order;
                }

                order = Key.x.CompareTo(other.Key.x);
                if (order != 0)
                {
                    return order;
                }

                order = Key.y.CompareTo(other.Key.y);
                // 投影位置まで同じときは、ステージでマーカーを集めた順に並べます。
                return order != 0 ? order : MarkerIndex.CompareTo(other.MarkerIndex);
            }
        }

        [BurstCompile]
        private struct ProjectMarkersJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<int3> Positions;
            [ReadOnly] public NativeArray<ViewBasis> Views;
            [WriteOnly] public NativeArray<ProjectedMarker> Output;

            public void Execute(int index)
            {
                // 各 Job の実行は「1方向・1マーカー」分の出力だけを書き込みます。
                int direction = index / Positions.Length;
                int markerIndex = index % Positions.Length;
                int3 position = Positions[markerIndex];

                ViewBasis view = Views[direction];
                int x = Dot(view.Right, position);
                int y = Dot(view.Up, position);
                int z = Dot(view.Forward, position);

                // 斜め45度・俯角 atan(1/√2) の平行投影では、軸ごとに定数倍して整数化すると
                // 投影座標は (x - z, 2y + x + z) になります。同じキーなら奥行きが違っても接続候補です。
                Output[index] = new ProjectedMarker
                {
                    Direction = direction,
                    Key = new int2(x - z, 2 * y + x + z),
                    MarkerIndex = markerIndex
                };
            }

            private static int Dot(int3 first, int3 second)
            {
                return first.x * second.x + first.y * second.y + first.z * second.z;
            }
        }

        internal static BlockConnectionGraph[] Build(BlockConnectionGraph.Marker[] markers)
        {
            int markerCount = markers.Length;
            var positions = new NativeArray<int3>(markerCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            using (positions)
            {
                return Build(markers, positions);
            }
        }

        private static BlockConnectionGraph[] Build(BlockConnectionGraph.Marker[] markers, NativeArray<int3> positions)
        {
            int markerCount = markers.Length;
            using var projected = new NativeArray<ProjectedMarker>(checked(markerCount * DirectionCount), Allocator.TempJob, NativeArrayOptions.UninitializedMemory);

            // Job に渡すのは整数座標だけです。Transform 参照はメインスレッド側のマーカーに残します。
            for (int index = 0; index < markerCount; index++)
            {
                Vector3Int position = markers[index].HalfGridPosition;
                positions[index] = new int3(position.x, position.y, position.z);
            }

            if (markerCount > 0)
            {
                var views = new NativeArray<ViewBasis>(DirectionCount, Allocator.TempJob);
                using (views)
                {
                    ProjectAndSort(positions, projected, views);
                }
            }

            var graphs = new BlockConnectionGraph[DirectionCount];
            for (int direction = 0; direction < graphs.Length; direction++)
            {
                graphs[direction] = BuildGraph(new CameraViewKey(direction), markers, projected);
            }

            return graphs;
        }

        private static void ProjectAndSort(NativeArray<int3> positions, NativeArray<ProjectedMarker> projected,
            NativeArray<ViewBasis> views)
        {
            for (int i = 0; i < views.Length; i++)
            {
                var key = new CameraViewKey(i);
                views[i] = new ViewBasis
                {
                    Right = ToInt3(key.Right),
                    Up = ToInt3(key.Up),
                    Forward = ToInt3(key.Forward)
                };
            }

            // 投影の書き込みが終わってからソートします。全方向分をまとめて待機します。
            var sort = projected.SortJob();
            JobHandle projection = new ProjectMarkersJob { Positions = positions, Views = views, Output = projected }.Schedule(projected.Length, 64);
            JobHandle completedGraph = projection;
            try
            {
                completedGraph = sort.Schedule(projection);
            }
            finally
            {
                // ソートを予約できなかったときも、投影が終わってから一時配列を解放します。
                completedGraph.Complete();
            }
        }

        private static int3 ToInt3(Vector3Int axis) => new int3(axis.x, axis.y, axis.z);

        private static BlockConnectionGraph BuildGraph(CameraViewKey direction, BlockConnectionGraph.Marker[] markers, NativeArray<ProjectedMarker> projected)
        {
            var graph = new BlockConnectionGraph(direction);

            // ソート後は方向ごとに連続し、同じ投影キーも隣り合います。
            int viewOffset = direction.Index * markers.Length;
            for (int index = 0; index < markers.Length; index++)
            {
                ProjectedMarker current = projected[viewOffset + index];
                graph.AddMarker(markers[current.MarkerIndex], (current.Key.x, current.Key.y));
            }

            graph.FinishBuild();
            return graph;
        }
    }
}

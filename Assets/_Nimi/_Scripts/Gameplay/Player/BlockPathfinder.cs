using System;
using System.Collections.Generic;
using AT.Block;
using AT.Camera.Core;

namespace AT.Player
{
    /// <summary>各歩行面と確定カメラ姿勢の組を頂点として、通過コストが最小の経路を探索します。</summary>
    internal sealed class BlockPathfinder
    {
        internal readonly struct Step
        {
            public BlockConnectionGraph.Connection Seam { get; }
            public SurfacePassage Passage { get; }
            public WalkableSurface From => Passage != null ? Passage.From : Seam.First.Surface;
            public WalkableSurface To => Passage != null ? Passage.To : Seam.Second.Surface;
            public float Cost => Passage?.Cost ?? 1f;
            public CameraViewKey DepartureView { get; }
            public CameraViewKey ArrivalView => Passage?.GetArrivalView(DepartureView) ?? DepartureView;

            public Step(BlockConnectionGraph.Connection seam, CameraViewKey view)
            {
                Seam = seam;
                Passage = null;
                DepartureView = view;
            }

            public Step(SurfacePassage passage, CameraViewKey view)
            {
                Seam = default;
                Passage = passage;
                DepartureView = view;
            }
        }

        private readonly struct FrontierEntry : IComparable<FrontierEntry>
        {
            public float Cost { get; }
            public int Sequence { get; }
            public WalkableSurface Surface { get; }
            public CameraViewKey View { get; }

            public FrontierEntry(float cost, int sequence, WalkableSurface surface, CameraViewKey view)
            {
                Cost = cost;
                Sequence = sequence;
                Surface = surface;
                View = view;
            }

            public int CompareTo(FrontierEntry other)
            {
                // 取り出す順番はコストと登録順で確定します。歩行面と視点は経路の情報として保持します。
                int costOrder = Cost.CompareTo(other.Cost);
                return costOrder != 0 ? costOrder : Sequence.CompareTo(other.Sequence);
            }
        }

        private readonly SortedSet<FrontierEntry> _frontier = new();
        private readonly Dictionary<(SurfaceId Surface, CameraViewKey View), float> _costs = new();
        private readonly Dictionary<(SurfaceId Surface, CameraViewKey View), Step> _previous = new();
        private int _nextSequence;

        internal bool TryFind(BlockConnectionStage stage, WalkableSurface start, WalkableSurface destination, List<Step> path)
        {
            path.Clear();
            _previous.Clear();
            _costs.Clear();
            _frontier.Clear();
            _nextSequence = 0;
            var origin = (start.Id, stage.CurrentView);
            _costs.Add(origin, 0f);
            _frontier.Add(new FrontierEntry(0f, _nextSequence++, start, origin.Item2));

            // 先に確定した低コストの経路だけを採用します。同コストは登録順で決まります。
            while (_frontier.Count > 0)
            {
                var entry = _frontier.Min;
                _frontier.Remove(entry);
                WalkableSurface current = entry.Surface;
                var state = (current.Id, entry.View);
                if (entry.Cost != _costs[state])
                {
                    continue;
                }

                if (current.Id.Equals(destination.Id))
                {
                    for (var node = state; !node.Equals(origin);)
                    {
                        Step step = _previous[node];
                        path.Add(step);
                        node = (step.From.Id, step.DepartureView);
                    }

                    path.Reverse();
                    return true;
                }

                // 通常辺はこの視点の投影を使い、円弧の出口からは別の視点の投影を使います。
                BlockConnectionGraph graph = stage.GetGraph(entry.View);
                foreach (BlockConnectionGraph.Connection seam in graph.EnumerateConnectionsFrom(current))
                {
                    Consider(new Step(seam, entry.View), entry.Cost);
                }

                foreach (SurfacePassage passage in graph.EnumeratePassagesFrom(current))
                {
                    Consider(new Step(passage, entry.View), entry.Cost);
                }
            }

            return false;
        }

        private void Consider(Step step, float currentCost)
        {
            WalkableSurface next = step.To;
            var state = (next.Id, step.ArrivalView);
            float cost = currentCost + step.Cost;
            if (!next.IsAvailable || (_costs.TryGetValue(state, out float previousCost) && previousCost <= cost))
            {
                return;
            }

            _costs[state] = cost;
            _previous[state] = step;
            _frontier.Add(new FrontierEntry(cost, _nextSequence++, next, state.Item2));
        }
    }
}

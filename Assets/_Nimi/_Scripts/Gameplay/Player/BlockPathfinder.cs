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

        // クリックした面を優先します。階段や曲面では、同じブロックの別の面も移動先の候補にできます。
        internal bool TryFind(BlockConnectionStage stage, WalkableSurface start, BlockAuthoring targetBlock,
            WalkableSurface preferredSurface, List<Step> path, out WalkableSurface destination)
        {
            destination = null;
            path.Clear();
            _previous.Clear();
            _costs.Clear();
            _frontier.Clear();
            _nextSequence = 0;
            var origin = (start.Id, stage.CurrentView);
            _costs.Add(origin, 0f);
            _frontier.Add(new FrontierEntry(0f, _nextSequence++, start, origin.Item2));
            FrontierEntry? closestArrival = null;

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

                if (current.Block == targetBlock)
                {
                    if (preferredSurface == null || current.Id.Equals(preferredSurface.Id))
                    {
                        destination = BuildPath(entry, origin, path);
                        return true;
                    }

                    // 先に見つけた面ほど移動コストが小さいため、別の面へ着く場合の候補として覚えておきます。
                    if (preferredSurface.Type != WalkableSurfaceType.Normal)
                    {
                        closestArrival ??= entry;
                    }
                }

                ExploreNextSteps(stage.GetGraph(entry.View), entry);
            }

            if (closestArrival is not FrontierEntry arrival)
            {
                return false;
            }

            destination = BuildPath(arrival, origin, path);
            return true;
        }

        // 到着面から「どこから来たか」を辿り、出発から到着の順に並べ直します。
        private WalkableSurface BuildPath(FrontierEntry arrival, (SurfaceId, CameraViewKey) origin, List<Step> path)
        {
            for (var node = (arrival.Surface.Id, arrival.View); !node.Equals(origin);)
            {
                Step step = _previous[node];
                path.Add(step);
                node = (step.From.Id, step.DepartureView);
            }

            path.Reverse();
            return arrival.Surface;
        }

        // 次の一歩には、縁を渡って別のブロックへ進む道と、同じ階段や曲面の中を進む道があります。
        private void ExploreNextSteps(BlockConnectionGraph graph, FrontierEntry entry)
        {
            foreach (BlockConnectionGraph.Connection crossing in graph.EnumerateConnectionsFrom(entry.Surface))
            {
                RecordCheaperRoute(new Step(crossing, entry.View), entry.Cost);
            }

            foreach (SurfacePassage passage in graph.EnumeratePassagesFrom(entry.Surface))
            {
                RecordCheaperRoute(new Step(passage, entry.View), entry.Cost);
            }
        }

        // 曲面を通ると視点が変わり、そこから渡れる先も変わるため、面と到着視点の組ごとに道を覚えます。
        private void RecordCheaperRoute(Step step, float currentCost)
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

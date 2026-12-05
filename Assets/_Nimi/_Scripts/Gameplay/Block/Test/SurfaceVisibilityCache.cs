using System.Collections.Generic;
using AT.Camera.Core;
using UnityEngine;

namespace AT.Block
{
    /// <summary>
    /// 各歩行面の中央付近を、カメラ24視点から見えるか調べて覚えておきます。
    /// Scene ビューで隠れている面を色分けするために使います。クリックした瞬間の判定は BlockConnectionStage が行います。
    /// </summary>
    internal sealed class SurfaceVisibilityCache
    {
        private readonly Dictionary<BlockAuthoring, Bounds> _blockBounds = new();
        private readonly Dictionary<SurfaceId, (float Depth, bool Visible)>[] _samples =
            new Dictionary<SurfaceId, (float Depth, bool Visible)>[CameraViewKey.Count];
        private readonly HashSet<BlockAuthoring> _changed = new();
        private readonly List<Bounds> _dirtyBounds = new();
        private readonly List<Rect> _dirtyProjections = new();
        private readonly List<Collider> _colliders = new();
        private readonly List<SurfaceId> _removed = new();

        // ステージの初回計算では、全ての視点から全ての歩行面を調べます。
        public void Rebuild(IEnumerable<BlockAuthoring> blocks, IReadOnlyDictionary<SurfaceId, WalkableSurface> surfaces,
            int layerMask, float rayDistance)
        {
            Physics.SyncTransforms();
            _blockBounds.Clear();
            foreach (BlockAuthoring block in blocks)
            {
                CaptureBounds(block);
            }

            for (int i = 0; i < CameraViewKey.Count; i++)
            {
                Dictionary<SurfaceId, (float Depth, bool Visible)> samples = _samples[i] ??= new();
                samples.Clear();
                var view = new CameraViewKey(i);
                foreach (WalkableSurface surface in surfaces.Values)
                {
                    Sample(samples, surface, view, SelectablePoint(surface), layerMask, rayDistance);
                }
            }
        }

        // ブロックが動いたときは、その面と、他のブロックに隠れたり見えるようになったりする面を調べ直します。
        public void Refresh(IReadOnlyList<BlockAuthoring> changed, IReadOnlyDictionary<SurfaceId, WalkableSurface> surfaces,
            HashSet<SurfaceId> dirtySurfaces, int layerMask, float rayDistance)
        {
            Physics.SyncTransforms();
            _changed.Clear();
            _dirtyBounds.Clear();
            foreach (BlockAuthoring block in changed)
            {
                if (block == null || !_changed.Add(block))
                {
                    continue;
                }

                // 箱の移動前と移動後の両方を記録します。移動前の範囲では、奥の面が見えるようになったかを調べます。
                if (_blockBounds.Remove(block, out Bounds before))
                {
                    _dirtyBounds.Add(before);
                }

                if (CaptureBounds(block))
                {
                    _dirtyBounds.Add(_blockBounds[block]);
                }
            }

            for (int i = 0; i < CameraViewKey.Count; i++)
            {
                Dictionary<SurfaceId, (float Depth, bool Visible)> samples = _samples[i];
                if (samples == null)
                {
                    continue;
                }

                _removed.Clear();
                foreach (SurfaceId id in samples.Keys)
                {
                    if (!surfaces.ContainsKey(id))
                    {
                        _removed.Add(id);
                    }
                }

                foreach (SurfaceId id in _removed)
                {
                    samples.Remove(id);
                }

                var view = new CameraViewKey(i);
                _dirtyProjections.Clear();
                foreach (Bounds bounds in _dirtyBounds)
                {
                    _dirtyProjections.Add(ProjectBounds(view, bounds));
                }

                // 3D で離れていても画面で重なれば隠れます。面の代表点が移動前後の箱と画面で重なるかを見ます。
                foreach (WalkableSurface surface in surfaces.Values)
                {
                    Vector3 point = SelectablePoint(surface);
                    if (_changed.Contains(surface.Block) || ContainsProjection(ProjectPoint(view, point)))
                    {
                        Sample(samples, surface, view, point, layerMask, rayDistance);
                        dirtySurfaces.Add(surface.Id);
                    }
                }
            }
        }

        // 計算済みなら、指定した面がその視点で見えるかと、視線方向の座標を返します。
        public bool TryGet(SurfaceId surface, CameraViewKey view, out (float Depth, bool Visible) sample)
        {
            sample = default;
            return _samples[view.Index]?.TryGetValue(surface, out sample) ?? false;
        }

        // ブロック自身の Collider 全体を囲む箱を作ります。歩行面を隠しうる範囲を調べるためです。
        private bool CaptureBounds(BlockAuthoring block)
        {
            if (block == null || !block.isActiveAndEnabled)
            {
                return false;
            }

            _colliders.Clear();
            block.GetComponentsInChildren(false, _colliders);
            Bounds? result = null;
            foreach (Collider collider in _colliders)
            {
                if (!collider.enabled || collider.isTrigger || collider.GetComponentInParent<BlockAuthoring>() != block)
                {
                    continue;
                }

                Bounds bounds = result ?? collider.bounds;
                bounds.Encapsulate(collider.bounds);
                result = bounds;
            }

            if (result is Bounds combined)
            {
                _blockBounds.Add(block, combined);
                return true;
            }

            return false;
        }

        private bool ContainsProjection(Vector2 point)
        {
            foreach (Rect projection in _dirtyProjections)
            {
                if (projection.Contains(point))
                {
                    return true;
                }
            }

            return false;
        }

        // カメラ側から面の代表点に向けて線を飛ばし、最初に当たる Collider と面の向きを確認します。
        private static void Sample(Dictionary<SurfaceId, (float Depth, bool Visible)> samples, WalkableSurface surface,
            CameraViewKey view, Vector3 point, int layerMask, float rayDistance)
        {
            Vector3 direction = ((Vector3)(view.Right - view.Up + view.Forward)).normalized;
            Vector3 start = point - direction * rayDistance;
            bool visible = surface.IsAvailable && Vector3.Dot(direction, surface.Normal) < 0f &&
                Physics.Raycast(start, direction, out RaycastHit hit, rayDistance + 0.01f, layerMask, QueryTriggerInteraction.Ignore) &&
                hit.collider == surface.Collider && Vector3.Dot(hit.normal, surface.Normal) > 0.999f;
            samples[surface.Id] = (Vector3.Dot(point, direction), visible);
        }

        private static Vector3 SelectablePoint(WalkableSurface surface)
        {
            Vector3 point = surface.Anchor.position;
            // 立つ位置が面の端にある場合も、Collider の中心を面まで移した点で、見えるかを調べます。
            return surface.Collider != null ? point + Vector3.ProjectOnPlane(surface.Collider.bounds.center - point, surface.Normal) : point;
        }

        // 3D の点が画面上のどこに見えるかを、横と縦の2つの値で表します。
        private static Vector2 ProjectPoint(CameraViewKey view, Vector3 point)
        {
            return new Vector2(Vector3.Dot(view.Right - view.Forward, point), Vector3.Dot(view.Right + 2 * view.Up + view.Forward, point));
        }

        // ブロックを囲む箱が、画面上でどこまで広がるかを長方形で表します。
        private static Rect ProjectBounds(CameraViewKey view, Bounds bounds)
        {
            Vector2 center = ProjectPoint(view, bounds.center);
            Vector3 extents = bounds.extents;
            float x = Vector3.Dot(Abs(view.Right - view.Forward), extents) + 0.001f;
            float y = Vector3.Dot(Abs(view.Right + 2 * view.Up + view.Forward), extents) + 0.001f;
            return Rect.MinMaxRect(center.x - x, center.y - y, center.x + x, center.y + y);
        }

        private static Vector3 Abs(Vector3Int value) => new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
    }
}

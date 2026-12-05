using UnityEngine;

namespace AT.Block
{
    public sealed partial class BlockConnectionStage
    {
        private void DrawConnections()
        {
            // 接続、歩行面の法線、占有セルをステージ選択時に確認できます。
            BlockConnectionGraph graph = ActiveGraph;
            if (graph == null)
            {
                return;
            }

            foreach (BlockConnectionGraph.Connection connection in graph.EnumerateConnections())
            {
                Vector3 first = connection.First.Transform.position;
                Vector3 second = connection.Second.Transform.position;
                Gizmos.color = connection.IsPhysical ? Color.blue : new Color(0.65f, 0.35f, 1f);
                if (connection.IsPhysical)
                {
                    Gizmos.DrawSphere(first, 0.05f);
                }
                else
                {
                    Gizmos.DrawLine(first, second);
                    Gizmos.DrawWireSphere(first, 0.05f);
                    Gizmos.DrawWireSphere(second, 0.05f);
                }
            }

            if (SelectedBlock != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(SelectedBlock.Pivot.position, 0.2f);
            }
        }

        private void OnDrawGizmosSelected()
        {
            DrawConnections();
            foreach (WalkableSurface surface in Surfaces)
            {
                if (surface.Anchor == null)
                {
                    continue;
                }

                bool obscured = TryGetSurfaceVisibility(surface.Id, CurrentView, out var sample) && !sample.Visible;
                Gizmos.color = !surface.IsAvailable ? Color.red : obscured ? Color.gray : Color.green;
                Vector3 origin = surface.Anchor.position;
                float radius = _lastUpdated.Contains(surface.Id) ? 0.1f : 0.06f;
                Gizmos.DrawWireSphere(origin, radius);
                Gizmos.DrawRay(origin, (Vector3)surface.Normal * 0.4f);
            }

            Gizmos.color = Color.gray;
            foreach (var pair in _registry.Poses)
            {
                foreach (Vector3Int center in GridOccupancy.EnumerateCenters(pair.Key, pair.Value))
                {
                    Gizmos.DrawWireCube(GridOrigin + (Vector3)center * 0.5f, Vector3.one);
                }
            }
        }
    }
}

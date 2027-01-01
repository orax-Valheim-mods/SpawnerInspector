using UnityEngine;

namespace SpawnerInspector
{
    // Draws the attempts recorded by SpawnPointTrace, so the random sampling of a spawner can
    // be read in the world instead of only in the log. The line summarising them is drawn by
    // HudHeader, with the spawn zone's own line right under it.
    internal class SpawnPointDebugHud : MonoBehaviour
    {
        private HudPainter _draw;
        private GUIStyle _label;

        private void Awake()
        {
            _draw = new HudPainter();
        }

        private void OnDestroy()
        {
            _draw?.Dispose();
            _draw = null;
        }

        private void OnGUI()
        {
            // Only the Repaint event draws; the Layout event would repeat the same work for
            // nothing.
            if (Event.current.type != EventType.Repaint)
                return;

            bool recent = SpawnPointTrace.TryGetRecent(
                HudPainter.MarkerLifetime,
                out var points,
                out float age
            );
            if (!recent)
                return;

            Camera cam = Camera.main;
            if (cam == null)
                return;

            EnsureStyles();

            float alpha = HudPainter.Fade(age);

            bool originVisible = HudPainter.Project(
                cam,
                SpawnPointTrace.Origin,
                out Vector2 origin
            );

            for (int i = 0; i < points.Count; i++)
            {
                SpawnPointTrace.Point point = points[i];

                if (!HudPainter.Project(cam, point.DrawPosition, out Vector2 pos))
                    continue;

                Color color = ColorFor(point.State);
                float radius = point.State == SpawnPointTrace.PointState.Accepted ? 6f : 4f;

                if (originVisible && ShowLine(point.State))
                {
                    _draw.DrawLine(origin, pos, new Color(color.r, color.g, color.b, 0.5f * alpha));
                }

                if (ShowMarker(point.State))
                {
                    _draw.DrawSolid(
                        new Rect(
                            pos.x - radius - 1f,
                            pos.y - radius - 1f,
                            radius * 2f + 2f,
                            radius * 2f + 2f
                        ),
                        new Color(0f, 0f, 0f, 0.7f * alpha)
                    );
                    _draw.DrawSolid(
                        new Rect(pos.x - radius, pos.y - radius, radius * 2f, radius * 2f),
                        new Color(color.r, color.g, color.b, alpha)
                    );
                }

                if (ShowLabel(point.State))
                {
                    _draw.DrawLabel(
                        _label,
                        new Vector2(pos.x + radius + 5f, pos.y - 7f),
                        $"#{i + 1} {SpawnPointTrace.StateText(point.State)}",
                        alpha
                    );
                }
            }
        }

        private void EnsureStyles()
        {
            if (_label != null)
                return;

            _label = HudPainter.CreateLabelStyle(12, TextAnchor.UpperLeft);
        }

        private static Color ColorFor(SpawnPointTrace.PointState state)
        {
            switch (state)
            {
                case SpawnPointTrace.PointState.Accepted:
                    return new Color(0.35f, 0.95f, 1f);
                case SpawnPointTrace.PointState.OnGround:
                    return new Color(0.45f, 1f, 0.45f);
                case SpawnPointTrace.PointState.Blocked:
                    return new Color(1f, 0.7f, 0.2f);
                default:
                    return new Color(1f, 0.35f, 0.3f);
            }
        }

        // The blocked points and the accepted one have their own switches, apart from the points
        // that reached neither check, so a crowded zone can show only what matters.
        private static bool ShowMarker(SpawnPointTrace.PointState state)
        {
            switch (state)
            {
                case SpawnPointTrace.PointState.Blocked:
                    return SpawnerInspector.ShowBlockedPointMarkers.Value;
                case SpawnPointTrace.PointState.Accepted:
                    return SpawnerInspector.ShowAcceptedPointMarkers.Value;
                default:
                    return SpawnerInspector.ShowPointMarkers.Value;
            }
        }

        private static bool ShowLine(SpawnPointTrace.PointState state)
        {
            switch (state)
            {
                case SpawnPointTrace.PointState.Blocked:
                    return SpawnerInspector.ShowBlockedPointLines.Value;
                case SpawnPointTrace.PointState.Accepted:
                    return SpawnerInspector.ShowAcceptedPointLines.Value;
                default:
                    return SpawnerInspector.ShowPointLines.Value;
            }
        }

        // The per-point labels the two settings toggle; the other states stay labelled so the
        // overlay keeps telling what every marker is.
        private static bool ShowLabel(SpawnPointTrace.PointState state)
        {
            switch (state)
            {
                case SpawnPointTrace.PointState.Blocked:
                    return SpawnerInspector.ShowBlockedLabels.Value;
                case SpawnPointTrace.PointState.Accepted:
                    return SpawnerInspector.ShowAcceptedLabels.Value;
                default:
                    return true;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpawnerInspector
{
    // Fills the region captured by SpawnZoneMap: green where a spawn can land, orange where an
    // object blocks it, and red where the terrain stands higher than the floor check reaches. The
    // disc and the outlines are projected as polygons and rasterized into screen-space spans, so
    // the shape is the zone's real one, not a grid. The seven tints, the six outlines and the ring
    // come from the Colors settings, and each kind of area and of beam has its own switch, so all
    // of them are read every frame. The area or the beam under the cursor is named at a fixed
    // spot on the screen by SpawnZoneHover, and the summary line of the zone is drawn by HudHeader
    // together with the spawn point overlay's own line.
    internal class SpawnZoneHud : MonoBehaviour
    {
        // Vertical resolution of the fill; each row is drawn once per state, so neighbouring rows
        // meet exactly and the tint never stacks.
        private const float ScanlineStep = 2f;

        // Height of the beams marking each area's middle; the hover picking measures against the
        // same segment.
        internal const float BeamHeight = 3f;

        private static readonly Comparison<Vector2> ByLeftEdge = (a, b) => a.x.CompareTo(b.x);

        private readonly List<Vector3> _polygon = new List<Vector3>();
        private readonly List<Vector2> _screen = new List<Vector2>();
        private readonly List<Vector2> _open = new List<Vector2>();
        private readonly List<Vector2> _unburned = new List<Vector2>();
        private readonly List<Vector2> _blocked = new List<Vector2>();
        private readonly List<Vector2> _buried = new List<Vector2>();
        private readonly List<Vector2> _burned = new List<Vector2>();
        private readonly List<Vector2> _beyond = new List<Vector2>();
        private readonly List<Vector2> _outBurned = new List<Vector2>();
        private readonly List<Vector2> _outBeyond = new List<Vector2>();
        private readonly List<Vector2> _creatureBurned = new List<Vector2>();
        private readonly List<Vector2> _rest = new List<Vector2>();

        private HudPainter _draw;
        private GUIStyle _hover;
        private int _hoverSize;
        private List<Vector2>[] _discRows;
        private List<Vector2>[] _blockedRows;
        private List<Vector2>[] _noGroundRows;
        private List<Vector2>[] _burnRows;
        private List<Vector2>[] _outFireRows;
        private List<Vector2>[] _creatureRows;
        private List<Vector2>[] _shelterRows;
        private readonly List<Vector2> _shelterFill = new List<Vector2>();
        private readonly List<Vector2> _shelterBeyond = new List<Vector2>();

        // Startup check: a wrong span would paint ground an object blocks as open, which nothing
        // else would catch until someone looks at the screen.
        internal static void SelfCheck()
        {
            List<Vector2> merged = Spans(2f, 4f, 0f, 3f, 5f, 6f);
            Merge(merged);

            List<Vector2> touching = Spans(0f, 2f, 2f, 4f);
            Merge(touching);

            var hole = new List<Vector2>();
            Subtract(Spans(0f, 10f), Spans(2f, 4f), hole);

            var covered = new List<Vector2>();
            Subtract(Spans(0f, 10f), Spans(0f, 10f), covered);

            var overlap = new List<Vector2>();
            Intersect(Spans(0f, 6f), Spans(4f, 10f), overlap);

            bool ok =
                Same(hole, 0f, 2f, 4f, 10f)
                && Same(covered)
                && Same(overlap, 4f, 6f)
                && Same(merged, 0f, 4f, 5f, 6f)
                && Same(touching, 0f, 4f);

            if (!ok)
            {
                SpawnerInspector.Log.LogError("SpawnZoneHud span self-check failed.");
            }
        }

        private static List<Vector2> Spans(params float[] edges)
        {
            var spans = new List<Vector2>();

            for (int i = 0; i < edges.Length; i += 2)
            {
                spans.Add(new Vector2(edges[i], edges[i + 1]));
            }

            return spans;
        }

        private static bool Same(List<Vector2> spans, params float[] edges)
        {
            if (spans.Count * 2 != edges.Length)
                return false;

            for (int i = 0; i < spans.Count; i++)
            {
                if (spans[i].x != edges[i * 2] || spans[i].y != edges[i * 2 + 1])
                    return false;
            }

            return true;
        }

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
            // Only the Repaint event draws; the Layout event would run the same rasterization
            // for nothing.
            if (Event.current.type != EventType.Repaint)
                return;

            Camera cam = Camera.main;
            if (cam == null)
                return;

            // A spawner's own settings are read from a live component, so pointing at one answers
            // without a captured zone; only the areas need one, and they fade with it.
            bool recent = SpawnZoneMap.TryGetRecent(HudPainter.MarkerLifetime, out float age);
            float alpha = recent ? HudPainter.Fade(age) : 1f;

            string hover = SpawnZoneHover.Describe(cam, recent);

            int hoverSize = SpawnerInspector.HoverFontSize.Value;
            if (_hover == null || _hoverSize != hoverSize)
            {
                _hover = HudPainter.CreateLabelStyle(hoverSize, TextAnchor.UpperLeft);
                _hoverSize = hoverSize;
            }

            // Assigned every frame, so a colour edited in the config applies on the next one.
            _hover.normal.textColor = SpawnZoneColors.Hover.Value;

            if (recent)
            {
                Fill(cam, alpha);
                DrawContours(cam, alpha);
                DrawRing(cam, alpha);
                DrawBeams(cam, alpha);
            }

            PaintHover(hover, alpha);
        }

        // The spawner, area or beam under the cursor, named at a fixed spot on the screen:
        // following the cursor made the text tremble with every mouse move, so only the content
        // changes now.
        // The configured origin is the screen centre, so 0 / 0 puts the label there.
        private void PaintHover(string text, float alpha)
        {
            if (text == null || _hover == null)
                return;

            var position = new Vector2(
                Screen.width * 0.5f + SpawnerInspector.HoverX.Value,
                Screen.height * 0.5f + SpawnerInspector.HoverY.Value
            );

            _draw.DrawLabel(_hover, position, text, alpha);
        }

        // Green is the disc with the blocked footprints and the terrain-covered ground removed,
        // orange is the footprints' intersection with it and red the terrain's: the tints never
        // overlap, so the fill is exactly the part of the zone a spawn can land on.
        private void Fill(Camera cam, float alpha)
        {
            int rows = Mathf.CeilToInt(Screen.height / ScanlineStep) + 1;
            EnsureRows(rows);
            ClearRows(rows);

            AddSpans(cam, SpawnZoneMap.Ring, _discRows, rows);

            for (int i = 0; i < SpawnZoneMap.Obstacles.Count; i++)
            {
                AddSpans(cam, SpawnZoneMap.Obstacles[i], _blockedRows, rows);
            }

            for (int i = 0; i < SpawnZoneMap.NoGround.Count; i++)
            {
                AddSpans(cam, SpawnZoneMap.NoGround[i], _noGroundRows, rows);
            }

            for (int i = 0; i < SpawnZoneMap.Burn.Count; i++)
            {
                AddSpans(cam, SpawnZoneMap.Burn[i], _burnRows, rows);
            }

            for (int i = 0; i < SpawnZoneMap.BurnOut.Count; i++)
            {
                AddSpans(cam, SpawnZoneMap.BurnOut[i], _outFireRows, rows);
            }

            for (int i = 0; i < SpawnZoneMap.CreatureBurn.Count; i++)
            {
                AddSpans(cam, SpawnZoneMap.CreatureBurn[i], _creatureRows, rows);
            }

            if (SpawnerInspector.ShowShelterAreas.Value)
            {
                for (int i = 0; i < SpawnZoneMap.ShelterOutlines.Count; i++)
                {
                    AddSpans(cam, SpawnZoneMap.ShelterOutlines[i], _shelterRows, rows);
                }
            }

            Color open = SpawnZoneColors.Faded(SpawnZoneColors.Open, alpha);
            Color blocked = SpawnZoneColors.Faded(SpawnZoneColors.Blocked, alpha);
            Color buried = SpawnZoneColors.Faded(SpawnZoneColors.NoGround, alpha);
            Color fire = SpawnZoneColors.Faded(SpawnZoneColors.Burn, alpha);
            Color embers = SpawnZoneColors.Faded(SpawnZoneColors.BurnOut, alpha);
            Color body = SpawnZoneColors.Faded(SpawnZoneColors.CreatureBurn, alpha);
            Color shelter = SpawnZoneColors.Faded(SpawnZoneColors.Sheltered, alpha);

            bool showOpen = SpawnerInspector.ShowOpenAreas.Value;
            bool showBlocked = SpawnerInspector.ShowBlockedAreas.Value;
            bool showBuried = SpawnerInspector.ShowNoGroundAreas.Value;
            bool showBurn = SpawnerInspector.ShowBurnAreas.Value;
            bool showCreature = SpawnerInspector.ShowCreatureBurnAreas.Value;
            bool showShelter = SpawnerInspector.ShowShelterAreas.Value;

            // The sheltered fill is the open spans cut to the sheltered areas, so it has nothing to
            // paint until an area was found: without a creature body, or with every open spot
            // inside a fire's reach, the green stays instead of an empty zone.
            bool paintShelter = showShelter && SpawnZoneMap.ShelterOutlines.Count > 0;

            for (int row = 0; row < rows; row++)
            {
                List<Vector2> disc = _discRows[row];
                List<Vector2> obstacles = _blockedRows[row];
                List<Vector2> terrain = _noGroundRows[row];
                List<Vector2> burn = _burnRows[row];
                List<Vector2> outFire = _outFireRows[row];
                List<Vector2> creature = _creatureRows[row];
                List<Vector2> sheltered = _shelterRows[row];

                Merge(disc);
                Merge(obstacles);
                Merge(terrain);
                Merge(burn);
                Merge(outFire);
                Merge(creature);
                Merge(sheltered);

                Intersect(disc, obstacles, _blocked);
                Subtract(disc, obstacles, _rest);
                Intersect(_rest, terrain, _buried);
                Subtract(_rest, terrain, _open);

                // A fire does not block a spawn, so its ground stays spawnable ground: it is only
                // cut out of the green while the tint is shown, and hiding it leaves the green
                // whole instead of punched with holes. A fire that is out gets the same treatment,
                // in its own colour.
                Intersect(_open, burn, _burned);
                Intersect(_open, outFire, _outBurned);

                // The subtraction clears the list it writes into, so the open spans are cut into
                // a list of their own before replacing them.
                if (showBurn)
                {
                    Subtract(_open, burn, _unburned);
                    _open.Clear();
                    _open.AddRange(_unburned);
                    Subtract(_open, outFire, _unburned);
                    _open.Clear();
                    _open.AddRange(_unburned);
                }

                // The same fires fitted against the creature's body reach wider than the flame
                // does, and a body the fire never touches is what a spawner needs: that ground is
                // cut out of the open fill like the fires' own. What is left is the sheltered
                // ground, painted in its own colour while its layer is shown and left green
                // otherwise; either way it is cut, so the sheltered colour never covers ground a
                // fire reaches. It is read after the fire layers, so ground they already paint is
                // not painted twice.
                Intersect(_open, creature, _creatureBurned);

                if (showCreature || paintShelter)
                {
                    Subtract(_open, creature, _unburned);
                    _open.Clear();
                    _open.AddRange(_unburned);
                }

                // A fire is not confined to the disc, so the part of its reach that falls outside
                // it is painted on its own: a fire standing next to the zone shows its whole
                // circle instead of only the slice inside the ring.
                Subtract(burn, disc, _beyond);
                Subtract(outFire, disc, _outBeyond);

                // The sheltered ground is a part of the open ground, so while its own layer is
                // shown it takes the tint instead of the green: two fills of the same spans would
                // stack their alpha. Only the sheltered areas are painted, so ground a body there
                // would burn on stays green instead of promising a spot the spawn would burn at.
                DrawSpans(row, _open, open, showOpen && !paintShelter);

                // The sheltered areas are followed past the disc by a short strip, and the green
                // fill stops at the ring: the strip is added back on its own, so a pocket the disc
                // cuts carries on outside it instead of ending at the game's edge.
                Intersect(_open, sheltered, _shelterFill);
                Subtract(sheltered, disc, _shelterBeyond);
                _shelterFill.AddRange(_shelterBeyond);
                Merge(_shelterFill);
                DrawSpans(row, _shelterFill, shelter, paintShelter);
                DrawSpans(row, _blocked, blocked, showBlocked);
                DrawSpans(row, _buried, buried, showBuried);
                DrawSpans(row, _burned, fire, showBurn);
                DrawSpans(row, _beyond, fire, showBurn);
                DrawSpans(row, _outBurned, embers, showBurn);
                DrawSpans(row, _outBeyond, embers, showBurn);
                DrawSpans(row, _creatureBurned, body, showCreature);
            }
        }

        // Collects, per screen row, the horizontal extents a polygon covers. The polygon is
        // clipped against the camera's near plane first: a zone the player stands in reaches
        // behind the camera, and those points cannot be projected.
        private void AddSpans(
            Camera cam,
            IList<Vector3> polygon,
            List<Vector2>[] rows,
            int rowCount
        )
        {
            if (!Project(cam, polygon))
                return;

            float minY = float.MaxValue;
            float maxY = float.MinValue;

            for (int i = 0; i < _screen.Count; i++)
            {
                minY = Mathf.Min(minY, _screen[i].y);
                maxY = Mathf.Max(maxY, _screen[i].y);
            }

            int firstRow = Mathf.Max(0, Mathf.FloorToInt(minY / ScanlineStep));
            int lastRow = Mathf.Min(rowCount - 1, Mathf.FloorToInt(maxY / ScanlineStep));

            for (int row = firstRow; row <= lastRow; row++)
            {
                if (!SpanAt(row * ScanlineStep, out float left, out float right))
                    continue;

                rows[row].Add(new Vector2(left, right));
            }
        }

        // World polygon to GUI points, through the near-plane clip.
        private bool Project(Camera cam, IList<Vector3> polygon)
        {
            _polygon.Clear();

            for (int i = 0; i < polygon.Count; i++)
            {
                _polygon.Add(polygon[i]);
            }

            HudPainter.ClipToNearPlane(cam, _polygon);
            if (_polygon.Count < 3)
                return false;

            _screen.Clear();

            for (int i = 0; i < _polygon.Count; i++)
            {
                if (!HudPainter.TryProject(cam, _polygon[i], out Vector2 gui))
                    return false;

                _screen.Add(gui);
            }

            return true;
        }

        // Outermost edge crossings of the projected polygon at the given screen y.
        private bool SpanAt(float y, out float left, out float right)
        {
            left = float.MaxValue;
            right = float.MinValue;
            int crossings = 0;

            for (int i = 0; i < _screen.Count; i++)
            {
                Vector2 from = _screen[i];
                Vector2 to = _screen[(i + 1) % _screen.Count];

                if ((from.y <= y) == (to.y <= y))
                    continue;

                float x = from.x + (to.x - from.x) * (y - from.y) / (to.y - from.y);
                left = Mathf.Min(left, x);
                right = Mathf.Max(right, x);
                crossings++;
            }

            return crossings >= 2;
        }

        // Sorts the row's extents and joins the ones that touch, so overlapping footprints do not
        // stack their alpha.
        private static void Merge(List<Vector2> spans)
        {
            if (spans.Count < 2)
                return;

            spans.Sort(ByLeftEdge);

            int write = 0;
            Vector2 current = spans[0];

            for (int i = 1; i < spans.Count; i++)
            {
                Vector2 span = spans[i];

                if (span.x <= current.y + 0.5f)
                {
                    current.y = Mathf.Max(current.y, span.y);
                    continue;
                }

                spans[write++] = current;
                current = span;
            }

            spans[write++] = current;

            if (write < spans.Count)
            {
                spans.RemoveRange(write, spans.Count - write);
            }
        }

        private static void Subtract(List<Vector2> from, List<Vector2> cut, List<Vector2> result)
        {
            result.Clear();
            int next = 0;

            for (int i = 0; i < from.Count; i++)
            {
                float start = from[i].x;
                float end = from[i].y;

                while (next < cut.Count && cut[next].y <= start)
                {
                    next++;
                }

                float cursor = start;
                int k = next;

                while (k < cut.Count && cut[k].x < end)
                {
                    if (cut[k].x > cursor)
                    {
                        result.Add(new Vector2(cursor, cut[k].x));
                    }

                    cursor = Mathf.Max(cursor, cut[k].y);

                    if (cursor >= end)
                        break;

                    k++;
                }

                if (cursor < end)
                {
                    result.Add(new Vector2(cursor, end));
                }
            }
        }

        private static void Intersect(List<Vector2> a, List<Vector2> b, List<Vector2> result)
        {
            result.Clear();
            int i = 0;
            int j = 0;

            while (i < a.Count && j < b.Count)
            {
                float start = Mathf.Max(a[i].x, b[j].x);
                float end = Mathf.Min(a[i].y, b[j].y);

                if (end > start)
                {
                    result.Add(new Vector2(start, end));
                }

                if (a[i].y < b[j].y)
                {
                    i++;
                }
                else
                {
                    j++;
                }
            }
        }

        // A kind that is switched off is only left off the screen: it still cuts itself out of the
        // kinds subtracted before it, so ground that is blocked or buried is never painted as if a
        // spawn could land on it.
        private void DrawSpans(int row, List<Vector2> spans, Color color, bool visible)
        {
            if (!visible)
                return;

            for (int i = 0; i < spans.Count; i++)
            {
                DrawSpan(row, spans[i].x, spans[i].y, color);
            }
        }

        private void DrawSpan(int row, float left, float right, Color color)
        {
            float x0 = Mathf.Max(0f, Mathf.Round(left));
            float x1 = Mathf.Min(Screen.width, Mathf.Round(right));
            if (x1 - x0 < 0.5f)
                return;

            _draw.DrawSolid(new Rect(x0, row * ScanlineStep, x1 - x0, ScanlineStep), color);
        }

        private void EnsureRows(int rows)
        {
            if (_discRows != null && _discRows.Length >= rows)
                return;

            _discRows = new List<Vector2>[rows];
            _blockedRows = new List<Vector2>[rows];
            _noGroundRows = new List<Vector2>[rows];
            _burnRows = new List<Vector2>[rows];
            _outFireRows = new List<Vector2>[rows];
            _creatureRows = new List<Vector2>[rows];
            _shelterRows = new List<Vector2>[rows];

            for (int i = 0; i < rows; i++)
            {
                _discRows[i] = new List<Vector2>();
                _blockedRows[i] = new List<Vector2>();
                _noGroundRows[i] = new List<Vector2>();
                _burnRows[i] = new List<Vector2>();
                _outFireRows[i] = new List<Vector2>();
                _creatureRows[i] = new List<Vector2>();
                _shelterRows[i] = new List<Vector2>();
            }
        }

        private void ClearRows(int rows)
        {
            for (int i = 0; i < rows; i++)
            {
                _discRows[i].Clear();
                _blockedRows[i].Clear();
                _noGroundRows[i].Clear();
                _burnRows[i].Clear();
                _outFireRows[i].Clear();
                _creatureRows[i].Clear();
                _shelterRows[i].Clear();
            }
        }

        // Outline of each blocked silhouette, so the objects inside the zone are readable even when
        // the orange fill is partly hidden by the terrain, and of each terrain-covered region.
        private void DrawContours(Camera cam, float alpha)
        {
            // The outline belongs to its area, so it is switched off with it.
            if (SpawnerInspector.ShowBlockedAreas.Value)
            {
                Color color = SpawnZoneColors.Faded(SpawnZoneColors.BlockedOutline, alpha);

                for (int i = 0; i < SpawnZoneMap.Obstacles.Count; i++)
                {
                    DrawOutline(cam, SpawnZoneMap.Obstacles[i], color);
                }
            }

            if (SpawnerInspector.ShowNoGroundAreas.Value)
            {
                Color buried = SpawnZoneColors.Faded(SpawnZoneColors.NoGroundOutline, alpha);

                for (int i = 0; i < SpawnZoneMap.NoGround.Count; i++)
                {
                    DrawOutline(cam, SpawnZoneMap.NoGround[i], buried);
                }
            }

            if (SpawnerInspector.ShowBurnAreas.Value)
            {
                Color fire = SpawnZoneColors.Faded(SpawnZoneColors.BurnOutline, alpha);
                Color embers = SpawnZoneColors.Faded(SpawnZoneColors.BurnOutOutline, alpha);

                for (int i = 0; i < SpawnZoneMap.Burn.Count; i++)
                {
                    DrawOutline(cam, SpawnZoneMap.Burn[i], fire);
                }

                for (int i = 0; i < SpawnZoneMap.BurnOut.Count; i++)
                {
                    DrawOutline(cam, SpawnZoneMap.BurnOut[i], embers);
                }
            }

            if (SpawnerInspector.ShowCreatureBurnAreas.Value)
            {
                Color body = SpawnZoneColors.Faded(SpawnZoneColors.CreatureBurnOutline, alpha);

                for (int i = 0; i < SpawnZoneMap.CreatureBurn.Count; i++)
                {
                    DrawOutline(cam, SpawnZoneMap.CreatureBurn[i], body);
                }
            }

            if (SpawnerInspector.ShowShelterAreas.Value)
            {
                Color shelter = SpawnZoneColors.Faded(SpawnZoneColors.ShelteredOutline, alpha);

                for (int i = 0; i < SpawnZoneMap.ShelterOutlines.Count; i++)
                {
                    DrawOutline(cam, SpawnZoneMap.ShelterOutlines[i], shelter);
                }
            }
        }

        private void DrawOutline(Camera cam, IList<Vector3> polygon, Color color)
        {
            _polygon.Clear();

            for (int i = 0; i < polygon.Count; i++)
            {
                _polygon.Add(polygon[i]);
            }

            HudPainter.ClipToNearPlane(cam, _polygon);
            if (_polygon.Count < 2)
                return;

            if (!HudPainter.TryProject(cam, _polygon[0], out Vector2 previous))
                return;

            for (int i = 1; i <= _polygon.Count; i++)
            {
                if (!HudPainter.TryProject(cam, _polygon[i % _polygon.Count], out Vector2 gui))
                    return;

                _draw.DrawLine(previous, gui, color);
                previous = gui;
            }
        }

        // One vertical beam through the middle of every area, so each of the counts can be found
        // on the ground even when two areas are close together. Each kind is drawn from its own
        // setting, so a crowded zone can show only the kind being looked at.
        private void DrawBeams(Camera cam, float alpha)
        {
            if (SpawnerInspector.ShowOpenBeams.Value)
            {
                DrawBeams(
                    cam,
                    SpawnZoneMap.FreeCenters,
                    SpawnZoneColors.Beam(SpawnZoneColors.Open, alpha)
                );
            }

            if (SpawnerInspector.ShowBlockedBeams.Value)
            {
                DrawBeams(
                    cam,
                    SpawnZoneMap.BlockedCenters,
                    SpawnZoneColors.Beam(SpawnZoneColors.Blocked, alpha)
                );
            }

            if (SpawnerInspector.ShowNoGroundBeams.Value)
            {
                DrawBeams(
                    cam,
                    SpawnZoneMap.NoGroundCenters,
                    SpawnZoneColors.Beam(SpawnZoneColors.NoGround, alpha)
                );
            }

            // The shelter of a spawner is its point: one beam per open area a creature could
            // stand on out of every fire, so the answer is read on the ground and not just in the
            // summary line.
            if (SpawnerInspector.ShowShelterBeams.Value)
            {
                DrawBeams(
                    cam,
                    SpawnZoneMap.ShelterCenters,
                    SpawnZoneColors.Beam(SpawnZoneColors.Sheltered, alpha)
                );
            }
        }

        private void DrawBeams(Camera cam, List<Vector3> centers, Color color)
        {
            for (int i = 0; i < centers.Count; i++)
            {
                DrawBeam(cam, centers[i], color);
            }
        }

        private void DrawBeam(Camera cam, Vector3 center, Color color)
        {
            if (
                !HudPainter.TryProject(cam, center, out Vector2 bottom)
                || !HudPainter.TryProject(cam, center + Vector3.up * BeamHeight, out Vector2 top)
            )
            {
                return;
            }

            // A soft halo around a brighter core, so the beam reads as a laser rather than a line.
            _draw.DrawThickLine(
                bottom,
                top,
                new Color(color.r, color.g, color.b, 0.3f * color.a),
                7f
            );
            _draw.DrawThickLine(
                bottom,
                top,
                new Color(color.r, color.g, color.b, 0.6f * color.a),
                3f
            );
            _draw.DrawThickLine(bottom, top, color, 1.5f);
        }

        // The spawn circle itself, so the radius the game samples stays readable.
        private void DrawRing(Camera cam, float alpha)
        {
            List<Vector3> ring = SpawnZoneMap.Ring;
            if (ring.Count < 2)
                return;

            Color color = SpawnZoneColors.Faded(SpawnZoneColors.Ring, alpha);

            bool hasPrevious = HudPainter.Project(cam, ring[0], out Vector2 previous);

            for (int i = 1; i <= ring.Count; i++)
            {
                if (!HudPainter.Project(cam, ring[i % ring.Count], out Vector2 gui))
                {
                    hasPrevious = false;
                    continue;
                }

                if (hasPrevious)
                {
                    _draw.DrawLine(previous, gui, color);
                }

                previous = gui;
                hasPrevious = true;
            }
        }
    }
}

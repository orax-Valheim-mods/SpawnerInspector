using System.Collections.Generic;
using UnityEngine;

namespace SpawnerInspector
{
    // The ground inside the spawn disc that the game's own floor check rejects.
    // ZoneSystem.FindFloor casts from one metre above the sampled point, so a point whose terrain
    // stands higher than that finds no floor however open the disc looks there; on rising ground
    // this is a thin crescent along the rim, exactly where a spawn looks possible and is not.
    //
    // The region is the terrain's contour at that height, traced with marching squares over a grid
    // of height samples: the outline follows the slope instead of a square cell, so the fill and
    // the area counts can treat it as one more area without a spawnable point.
    //
    // shortcut: the contour only measures the terrain, so a built floor standing under the limit
    // line makes FindFloor succeed there while the region stays painted red for a spawner without
    // m_onGroundOnly (with it the floor is an obstacle instead, painted orange); switch to
    // per-collider heights when that case matters.
    internal static class SpawnZoneNoGround
    {
        // Cells along one axis of the disc's bounding square, about 6 cm at the usual 2 m radius;
        // the traced contour is the slope itself at that scale.
        private const int Resolution = 64;

        // ZoneSystem.FindFloor starts its ray at point.y + 1.
        private const float Clearance = 1f;

        // One ring of vertices around the sampled square is pinned below the limit, so every
        // contour closes inside the grid instead of running off its edge.
        private const float Outside = float.MinValue;

        private const float MinimumEdge = 0.0001f;

        private static readonly Dictionary<int, Vector2> _crossings =
            new Dictionary<int, Vector2>();
        private static readonly List<KeyValuePair<int, int>> _segments =
            new List<KeyValuePair<int, int>>();
        private static readonly Dictionary<int, List<int>> _links =
            new Dictionary<int, List<int>>();

        private static float[] _heights;
        private static int _side;
        private static float _cell;
        private static float _limit;
        private static float _originX;
        private static float _originZ;
        private static float _radius;

        // One polygon per hole in the disc's spawnable ground, in world XZ like the footprints of
        // SpawnZoneObstacles; the caller clips them to the disc and places them on the flat plane.
        internal static void Collect(Vector3 origin, float radius, List<List<Vector2>> polygons)
        {
            polygons.Clear();

            if (radius <= 0f)
                return;

            _cell = radius * 2f / Resolution;
            _side = Resolution + 3;
            _limit = origin.y + Clearance;
            _originX = origin.x;
            _originZ = origin.z;
            _radius = radius;

            BuildHeights();

            _crossings.Clear();
            _segments.Clear();
            _links.Clear();

            TraceSegments();
            BuildPolygons(polygons);
        }

        private static void BuildHeights()
        {
            int vertices = _side * _side;

            if (_heights == null || _heights.Length < vertices)
                _heights = new float[vertices];

            for (int row = 0; row < _side; row++)
            {
                bool paddedRow = row == 0 || row == _side - 1;
                float z = _originZ - _radius + (row - 1) * _cell;

                for (int column = 0; column < _side; column++)
                {
                    int index = row * _side + column;

                    if (paddedRow || column == 0 || column == _side - 1)
                    {
                        _heights[index] = Outside;

                        continue;
                    }

                    float x = _originX - _radius + (column - 1) * _cell;

                    // Without a height sample the floor check has nothing to hit below the point,
                    // so the vertex counts as above the limit.
                    _heights[index] = Heightmap.GetHeight(new Vector3(x, 0f, z), out float height)
                        ? height
                        : _limit + Clearance;
                }
            }
        }

        // One segment per cell the contour crosses, between the two edges it enters and leaves
        // through. Every edge point is computed once and keyed, so neighbouring cells share it.
        private static void TraceSegments()
        {
            int last = _side - 2;

            for (int row = 0; row < last; row++)
            {
                for (int column = 0; column < last; column++)
                {
                    int a = row * _side + column;
                    int b = a + 1;
                    int d = a + _side;
                    int c = d + 1;

                    int code = 0;

                    if (_heights[a] > _limit)
                        code |= 1;
                    if (_heights[b] > _limit)
                        code |= 2;
                    if (_heights[c] > _limit)
                        code |= 4;
                    if (_heights[d] > _limit)
                        code |= 8;

                    if (code == 0 || code == 15)
                        continue;

                    int bottom = Crossing(a, b, row * _side + column);
                    int top = Crossing(c, d, (row + 1) * _side + column);
                    int left = Crossing(d, a, _side * _side + row * _side + column);
                    int right = Crossing(b, c, _side * _side + row * _side + column + 1);

                    switch (code)
                    {
                        case 1:
                            Add(left, bottom);
                            break;
                        case 2:
                            Add(bottom, right);
                            break;
                        case 3:
                            Add(left, right);
                            break;
                        case 4:
                            Add(right, top);
                            break;
                        case 5:
                            // Saddle: the two high corners either connect through the middle or
                            // stay two blobs, which decides where the contour runs.
                            if (Centre(a, b, c, d))
                            {
                                Add(bottom, right);
                                Add(top, left);
                            }
                            else
                            {
                                Add(left, bottom);
                                Add(right, top);
                            }

                            break;
                        case 6:
                            Add(bottom, top);
                            break;
                        case 7:
                            Add(top, left);
                            break;
                        case 8:
                            Add(top, left);
                            break;
                        case 9:
                            Add(bottom, top);
                            break;
                        case 10:
                            if (Centre(a, b, c, d))
                            {
                                Add(left, bottom);
                                Add(right, top);
                            }
                            else
                            {
                                Add(bottom, right);
                                Add(top, left);
                            }

                            break;
                        case 11:
                            Add(right, top);
                            break;
                        case 12:
                            Add(left, right);
                            break;
                        case 13:
                            Add(bottom, right);
                            break;
                        case 14:
                            Add(left, bottom);
                            break;
                    }
                }
            }
        }

        private static bool Centre(int a, int b, int c, int d)
        {
            return (_heights[a] + _heights[b] + _heights[c] + _heights[d]) * 0.25f > _limit;
        }

        private static void Add(int from, int to)
        {
            _segments.Add(new KeyValuePair<int, int>(from, to));
        }

        // Where the contour crosses the edge between two vertices, keyed by the edge so the two
        // cells sharing it agree on the point.
        private static int Crossing(int from, int to, int edge)
        {
            if (_crossings.ContainsKey(edge))
                return edge;

            float start = _heights[from];
            float end = _heights[to];
            float span = end - start;
            float t = span == 0f ? 0.5f : (_limit - start) / span;

            _crossings[edge] = Vector2.Lerp(Vertex(from), Vertex(to), Mathf.Clamp01(t));

            return edge;
        }

        private static Vector2 Vertex(int index)
        {
            int row = index / _side;
            int column = index - row * _side;

            return new Vector2(
                _originX - _radius + (column - 1) * _cell,
                _originZ - _radius + (row - 1) * _cell
            );
        }

        private static void BuildPolygons(List<List<Vector2>> polygons)
        {
            for (int i = 0; i < _segments.Count; i++)
            {
                Link(_segments[i].Key, i);
                Link(_segments[i].Value, i);
            }

            bool[] used = new bool[_segments.Count];

            for (int i = 0; i < _segments.Count; i++)
            {
                if (used[i])
                    continue;

                List<Vector2> loop = Follow(i, used);

                if (loop != null)
                    polygons.Add(loop);
            }
        }

        private static void Link(int edge, int segment)
        {
            if (!_links.TryGetValue(edge, out List<int> segments))
            {
                segments = new List<int>(2);
                _links[edge] = segments;
            }

            segments.Add(segment);
        }

        // Walks the contour from one segment to the next through their shared edge point until it
        // comes back to the start, which is the polygon of one region.
        private static List<Vector2> Follow(int start, bool[] used)
        {
            var loop = new List<Vector2>();
            int first = _segments[start].Key;
            int key = first;
            int segment = start;

            while (segment >= 0)
            {
                used[segment] = true;
                loop.Add(_crossings[key]);

                KeyValuePair<int, int> pair = _segments[segment];
                int next = pair.Key == key ? pair.Value : pair.Key;

                if (next == first)
                    break;

                key = next;
                segment = NextSegment(key, used);
            }

            Simplify(loop);

            return loop.Count >= 3 ? loop : null;
        }

        private static int NextSegment(int edge, bool[] used)
        {
            if (!_links.TryGetValue(edge, out List<int> segments))
                return -1;

            for (int i = 0; i < segments.Count; i++)
            {
                if (!used[segments[i]])
                    return segments[i];
            }

            return -1;
        }

        private static void Simplify(List<Vector2> loop)
        {
            for (int i = loop.Count - 1; i > 0; i--)
            {
                if ((loop[i] - loop[i - 1]).sqrMagnitude < MinimumEdge * MinimumEdge)
                {
                    loop.RemoveAt(i);
                }
            }

            if (
                loop.Count > 1
                && (loop[loop.Count - 1] - loop[0]).sqrMagnitude < MinimumEdge * MinimumEdge
            )
            {
                loop.RemoveAt(loop.Count - 1);
            }
        }
    }
}

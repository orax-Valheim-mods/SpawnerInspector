using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace SpawnerInspector
{
    // Splits the spawn disc into its separate areas: the ones an object blocks, the ones the
    // terrain covers and the free ones left between them, each with a middle the HUD can mark. A
    // grid is sampled for those counts only; the drawn overlay stays made of exact polygons.
    internal static class SpawnZoneRegions
    {
        // Cells along the disc's own width. At the usual 2 m spawn radius that is a 1 cm cell, fine
        // enough to catch the thin slivers the overlay paints.
        private const int Resolution = 384;

        // How far past the spawn disc a sheltered area is still followed, in metres. The counts,
        // the chances and the beams stay the ground inside the disc, because a spawn only lands
        // there; the drawing does not, because a pocket running out of the disc does not stop at
        // the game's own edge, and the strip is what tells a pocket the disc cuts from one that
        // ends on its own.
        internal const float Beyond = 1f;

        private const float Diagonal = 1.41421356f;

        // How far a cell of a sheltered area has to stand from its own edge, in cells, for the area
        // to be ground rather than the crack the sampling leaves where a piece's footprint and a
        // fire's reach nearly meet. Two cells means a pocket at least four cells thick (about 8 cm);
        // the slivers in the log are one or two cells thick, the thinnest real pocket seven.
        private const float CrackRoom = 2f;

        // Most points one area is judged by: its bounds split into that many blocks per axis, so
        // one patch of ground the floor check rejects cannot condemn the area around it.
        private const int MaxBlocks = 8;

        private static readonly int[] _blockCell = new int[MaxBlocks * MaxBlocks];
        private static readonly float[] _blockDistance = new float[MaxBlocks * MaxBlocks];

        private const byte Outside = 0;
        private const byte Open = 1;
        private const byte Blocked = 2;
        private const byte Buried = 3;

        private static readonly List<Vector2[]> _outlines = new List<Vector2[]>();
        private static readonly List<float[]> _bounds = new List<float[]>();
        private static readonly List<Vector2[]> _buriedOutlines = new List<Vector2[]>();
        private static readonly List<float[]> _buriedBounds = new List<float[]>();

        // The ground a creature's own body would burn on, as the polygons the overlay paints, and
        // the per-cell flag they leave: the spawnable cells no volume reaches a body on are the
        // sheltered ones, counted and beamed on their own.
        private static readonly List<Vector2[]> _coveredOutlines = new List<Vector2[]>();
        private static readonly List<float[]> _coveredBounds = new List<float[]>();
        private static bool[] _covered;

        // The footprints of the pieces standing at the creature's own height, as polygons and the
        // per-cell flag they leave: a pole the body walks into is a wall for it, a roof it passes
        // under is not, so only a collider reaching into its own height is asked for room. The
        // block column alone cannot tell those apart: it reports a ceiling as readily as a fence.
        private static readonly List<Vector2[]> _wallOutlines = new List<Vector2[]>();
        private static readonly List<float[]> _wallBounds = new List<float[]>();
        private static bool[] _walled;

        // Metres from every cell to the nearest of those walls, so a cell closer to a piece than
        // the creature's own half width is ground its body would stand in the piece on. It is
        // built like `_room` and seeded by those walls alone: the walk's room also answers for
        // terrain and for anything standing in the column, and a body on a bank or under a
        // ceiling is still unburned ground.
        private static float[] _wallRoom;

        // Whether a cell belongs to a sheltered pocket too narrow to stand a creature in (see
        // Thin). Those slivers are what the sampling leaves where a piece's footprint and a fire's
        // reach stop a cell short of each other, not ground the build left open.
        private static bool[] _crack;

        // Whether a creature of the sheltered kind is standing on this cell with no fire reaching
        // it, read off the live creatures when the count runs. The game put a body there and the
        // body does not burn, which is the one answer a clearance measurement cannot give: a
        // pocket too thin for the body's own half width still holds what the spawner brought in
        // (see Sheltered).
        private static bool[] _stood;

        // Those creatures' feet, one point each, gathered per count and mapped onto the cells
        // above. A list of its own so the scene is only searched once per capture.
        private static readonly List<Vector3> _standing = new List<Vector3>();

        // Whether a cell lies outside the disc, in the strip a sheltered area is followed through.
        // Those cells carry the state the ground there really has and the same sheltered test, but
        // they are left out of every count.
        private static bool[] _beyond;

        // Whether a cell of that strip is ground the creature could walk to. The disc is where a
        // spawn lands, so the strip is only there to follow a pocket the disc cuts in two, and a
        // pocket carries on over ground a body can cross: ground it cannot cross is not the same
        // pocket, and painting it would promise a creature somewhere to go that it cannot reach.
        // The answer is a walk and not a local test: the strip's ground can be flat, dry and still
        // lie behind a wall of logs, and a body standing in the disc never gets there.
        private static bool[] _reach;

        // Whether a cell is ground a body can stand on and cross: free of every footprint and of
        // what the terrain itself refuses. The water, the steep bank and the object are all the
        // same wall to a walk, and the strip is only followed through cells none of them owns.
        private static bool[] _cross;

        // Metres from a cell to the nearest cell a body cannot cross, so a gap narrower than the
        // body is a wall of its own: a Greydwarf does not squeeze between two logs set a hand's
        // width apart, and the ground past them stays out of reach behind them.
        private static float[] _room;

        // Half the width of the creature those walls are measured for, in metres, taken from the
        // prefab the shelter layer fits the fires against. Zero when the setting names no prefab
        // the game knows: no body, no width to demand, and the walk falls back to the cells.
        private static float _bodyHalf;

        // The walk test reads the world's terrain, and the startup check runs on a fabricated
        // disc away from any ground, so it turns the test off instead of asking for heights the
        // game does not have there.
        private static bool _checkWalk = true;

        // A body walks on its own span, so the ground it meets is measured over half its width:
        // 0.5 m is half a Greydwarf, wide enough to see a step the grid's centimetre cells would
        // step over. The slope limit is the mod's own: the game has no field for it, and 45°
        // (a gradient of 1) is the steepest ground a character climbs in practice.
        private const float WalkStep = 0.5f;
        private const float WalkSlope = 1f;

        // What Heightmap compares its ocean depth against (see UpdateCornerDepths): below this the
        // ground is under water, where no creature walks.
        private const float SeaLevel = 30f;

        // Spacing of the cached ground samples. The grid's own cells are a centimetre or two wide
        // and every one of them would sample the terrain four times over, so the answers are kept
        // on a grid coarse enough to be cheap and fine enough to follow a bank.
        private const float WalkNode = 0.25f;

        private const byte WalkUnknown = 0;
        private const byte WalkYes = 1;
        private const byte WalkNo = 2;

        private static byte[] _walk;
        private static int _walkSide;
        private static float _walkCell;

        private static bool _shelteredOnly;
        private static readonly List<Vector2> _boundary = new List<Vector2>();

        // The same ring pushed out by the strip's width: the edge the grid itself stops at.
        private static readonly List<Vector2> _reachBoundary = new List<Vector2>();

        // Seeds of the open areas of the last Count, in the order their centres were added, so a
        // caller can ask for the outline of the area a rejected centre belongs to.
        private static readonly List<int> _openSeeds = new List<int>();

        // The same for the sheltered areas, kept apart because they are counted in a pass of
        // their own: their outlines are what the overlay paints and outlines.
        private static readonly List<int> _shelterSeeds = new List<int>();

        // Boundary tracing of one area: one edge per cell side that leaves the area, chained into
        // loops through the cell corners. Edges are kept in a linked list per corner, so tracing
        // walks them without allocating per boundary point.
        private static readonly List<int> _edgeFrom = new List<int>();
        private static readonly List<int> _edgeTo = new List<int>();
        private static readonly List<int> _edgeNext = new List<int>();
        private static readonly List<Vector2> _outline = new List<Vector2>();
        private static readonly List<Vector2> _corners = new List<Vector2>();
        private static int[] _firstEdge;

        // Timing of the capture's own passes, filled only under `Log spawn zone capture`: the grid
        // is where the whole disc is swept, so a capture lasting hundreds of milliseconds is read
        // off these numbers instead of guessed at.
        internal static string Parts;

        // The work the cell walk did, counted under the same switch: a walk that takes hundreds of
        // milliseconds is read off how many edges it tested and how many ground samples it asked
        // for, not guessed at.
        internal static long ContainsEdges;
        internal static long DistanceEdges;
        internal static int WalkLookups;
        internal static int WalkSamples;
        internal static int CellsWalked;

        private static readonly Stopwatch _watch = new Stopwatch();
        private static readonly StringBuilder _parts = new StringBuilder();
        private static bool _timing;
        private static long _marked;

        // The outlines whose bounds reach each row, built once per grid. A base's disc holds many
        // footprints, and testing every one of their bounds on every cell of a row is what the cell
        // walk paid for; a row now tests only the few that can cover it.
        private static List<int>[] _blockedRows;
        private static List<int>[] _buriedRows;
        private static List<int>[] _coveredRows;
        private static List<int>[] _wallRows;

        private static byte[] _state;
        private static bool[] _visited;
        private static int[] _stack;
        private static int[] _areaCells;
        private static float[] _distance;

        // The world point the grid is built around, so every cell is turned into a world point
        // with the same offset the grid itself uses. Kept here instead of passed along, because
        // a centre handed in by the caller is a centre that can be the wrong one.
        private static Vector3 _center;

        private static int _width;
        private static int _height;
        private static int _cells;
        private static float _cell;
        private static float _radius;
        private static float _extent;

        // Surfaces of the last Count, in square metres: one cell's area times the cells of each
        // state. They are the union of the areas, like the fill: a cell is one state however many
        // outlines cover it, so the three always add up to the disc.
        internal static float BlockedArea;
        internal static float NoGroundArea;
        internal static float AcceptedArea;

        // The same three as shares of one draw, not of the surface: FindSpawnPoint picks its
        // radius on its own, so ground near the middle is drawn far more often than its surface
        // alone says. The three add up to one.
        internal static float BlockedChance;
        internal static float NoGroundChance;
        internal static float AcceptedChance;

        // The same for the creature: one centre per area of open ground no burning volume reaches
        // a body on, how many there are, their surface and one draw's own share of it, plus the
        // open ground a body would burn on.
        internal static readonly List<Vector3> ShelteredCenters = new List<Vector3>();
        internal static int ShelteredAreas;
        internal static float ShelteredArea;
        internal static float CreatureBurnArea;

        // The open ground left out of both: no fire reaches a body on it, but a piece at the
        // body's own height stands too close for the body to fit (see Sheltered).
        internal static float NoRoomArea;

        internal static float ShelteredChance;

        // The ring is the same polygon the overlay fills, so the count covers the painted disc. The
        // centres are one point per area, on the map's flat plane; the counts are the geometric
        // ones, and the caller drops the open areas whose point the game rejects.
        internal static void Count(
            Vector3 center,
            float radius,
            List<Vector3[]> obstacles,
            List<Vector3[]> noGround,
            List<Vector3[]> covered,
            List<Vector3[]> walls,
            List<Vector3> ring,
            float height,
            float bodyRadius,
            List<Vector3> blockedCenters,
            List<Vector3> noGroundCenters,
            List<Vector3> openCenters,
            out int noGroundAreas,
            out int open
        )
        {
            noGroundAreas = 0;
            open = 0;
            BlockedArea = 0f;
            NoGroundArea = 0f;
            AcceptedArea = 0f;
            BlockedChance = 0f;
            NoGroundChance = 0f;
            AcceptedChance = 0f;
            ShelteredAreas = 0;
            ShelteredArea = 0f;
            CreatureBurnArea = 0f;
            NoRoomArea = 0f;
            ShelteredChance = 0f;
            ShelteredCenters.Clear();
            _shelteredOnly = false;
            _openSeeds.Clear();
            _shelterSeeds.Clear();

            if (radius <= 0f)
                return;

            _bodyHalf = Mathf.Max(bodyRadius, 0f);

            BuildGrid(center, radius, obstacles, noGround, covered, walls, ring);

            Mark("grid");

            CountAreas(Blocked, height, blockedCenters);
            noGroundAreas = CountAreas(Buried, height, noGroundCenters);

            Mark("blocked and buried");

            // The sheltered areas are counted first: the open pass runs last on purpose, because
            // the distances it leaves are the ones TryPoints reads for the open areas. The cells
            // a real creature stands on are marked before that pass, since they are its to read.
            MarkStanding();
            ShelteredAreas = CountSheltered(height);

            Mark("sheltered");

            open = CountAreas(Open, height, openCenters);

            Mark("open");

            int blockedCells = 0;
            int buriedCells = 0;
            int openCells = 0;
            int shelteredCells = 0;
            int burnedCells = 0;
            int noRoomCells = 0;
            float chanceTotal = 0f;
            float cellArea = _cell * _cell;

            for (int i = 0; i < _cells; i++)
            {
                if (_state[i] == Outside || _beyond[i])
                    continue;

                float chance = DrawChance(i, cellArea);

                chanceTotal += chance;

                switch (_state[i])
                {
                    case Blocked:
                        blockedCells++;
                        BlockedChance += chance;
                        break;
                    case Buried:
                        buriedCells++;
                        NoGroundChance += chance;
                        break;
                    case Open:
                        openCells++;
                        AcceptedChance += chance;

                        // The spawnable ground is split by the creature's own body: the cells no
                        // volume reaches a body on are the sheltered ones and the cells a volume
                        // reaches burn it. A pocket too thin to stand in is counted as neither,
                        // unless a creature of the kind really stands in it: that cell is
                        // sheltered with the rest, since the body is there and does not burn.
                        // The ground a piece at the body's own height crowds is counted over
                        // the whole open ground on its own rather than as a third share of it:
                        // it is not sheltered, because the pieces that crowd the body push it
                        // nearer the fire than the cell it stands on, but it stays ground a
                        // spawn can land on.
                        if (Sheltered(i))
                        {
                            shelteredCells++;
                            ShelteredChance += chance;
                        }
                        else if (_covered[i])
                        {
                            burnedCells++;
                        }

                        if (_wallRoom[i] < _bodyHalf)
                        {
                            noRoomCells++;
                        }

                        break;
                }
            }

            Mark("count");

            BlockedArea = blockedCells * cellArea;
            NoGroundArea = buriedCells * cellArea;
            AcceptedArea = openCells * cellArea;
            ShelteredArea = shelteredCells * cellArea;
            CreatureBurnArea = burnedCells * cellArea;
            NoRoomArea = noRoomCells * cellArea;

            // A draw always lands inside the ring, so the chances are shares of what the grid
            // covered rather than of the whole probability: the ring is the polygon the overlay
            // fills, which sits inside the nominal circle.
            if (chanceTotal > 0f)
            {
                BlockedChance /= chanceTotal;
                NoGroundChance /= chanceTotal;
                AcceptedChance /= chanceTotal;
                ShelteredChance /= chanceTotal;
            }
        }

        // Reads the switch once per capture and starts the clock the parts below are measured
        // from, so the same line the capture writes carries them.
        internal static void BeginTiming()
        {
            _timing = SpawnerInspector.LogCapture != null && SpawnerInspector.LogCapture.Value;
            Parts = null;

            if (!_timing)
                return;

            _parts.Clear();
            _marked = 0;
            ContainsEdges = 0;
            DistanceEdges = 0;
            WalkLookups = 0;
            WalkSamples = 0;
            CellsWalked = 0;
            _watch.Restart();
        }

        // What the last capture's walk did, or null when it was not counted.
        internal static string Report()
        {
            return CellsWalked == 0
                ? null
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} cell(s), {1} contains edge(s), {2} distance edge(s), {3} walk "
                        + "lookup(s) ({4} sampled), {5} blocked, {6} buried, {7} covered and "
                        + "{8} wall outline(s)",
                    CellsWalked,
                    ContainsEdges,
                    DistanceEdges,
                    WalkLookups,
                    WalkSamples,
                    _outlines.Count,
                    _buriedOutlines.Count,
                    _coveredOutlines.Count,
                    _wallOutlines.Count
                );
        }

        private static void Mark(string part)
        {
            if (!_timing)
                return;

            long now = _watch.ElapsedMilliseconds;

            if (_parts.Length > 0)
                _parts.Append(", ");

            _parts.Append(part).Append(' ').Append(now - _marked).Append(" ms");
            _marked = now;
            Parts = _parts.ToString();
        }

        // What the last grid says about one world point, in the words the overlay paints with. A
        // spot named from outside the map — the player's own feet, which a capture is held against
        // — is read back from the very cells Count counted instead of a second guess at the
        // geometry, so the answer cannot disagree with the fill.
        internal static string Spot(float x, float z)
        {
            if (_cell <= 0f)
                return "no grid was counted";

            int column = Mathf.FloorToInt((x - _center.x + _extent) / _cell);
            int row = Mathf.FloorToInt((z - _center.z + _extent) / _cell);

            if (column < 0 || column >= _width || row < 0 || row >= _height)
                return "outside the zone";

            int cell = row * _width + column;

            if (_state[cell] == Outside)
                return "outside the disc";

            string where = _beyond[cell] ? "past the disc edge, " : "";

            switch (_state[cell])
            {
                case Blocked:
                    return where + "an object blocks it";
                case Buried:
                    return where + "the terrain covers it";
            }

            if (_covered[cell])
                return where + "a body would burn there";

            if (!Sheltered(cell))
                return where + Why(cell);

            return where + (_stood[cell] ? "sheltered (a creature stands here)" : "sheltered");
        }

        // Which of Sheltered's own questions said no, with the measurement behind it. Every
        // failure used to read "ground a body could not walk to", so a spot the walk reached and
        // no fire touches named a test that never ran, and the log could not be held against the
        // fill. The order is Sheltered's own: the crack first, then the room, then the walk.
        private static string Why(int cell)
        {
            if (_crack[cell])
                return "a crack the sampling leaves";

            if (_wallRoom[cell] < _bodyHalf)
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "no room for the body ({0:F2} m clear, {1:F2} needed)",
                    _wallRoom[cell],
                    _bodyHalf
                );

            return "ground a body could not walk to";
        }

        // How often one draw of FindSpawnPoint lands in this cell. The game picks a draw's angle
        // and radius each on their own (see SpawnArea.FindSpawnPoint), so the draws are uniform
        // over the radius rather than over the surface: one lands as often in a ring near the
        // middle as in a ring of the same width at the rim, so the middle of the disc is drawn
        // far more often than its surface alone says. The radius is held a cell away from the
        // centre, where that density has no value of its own.
        private static float DrawChance(int cell, float cellArea)
        {
            int row = cell / _width;
            float x = ColumnCenter(cell - row * _width);
            float z = RowCenter(row);
            float radius = Mathf.Sqrt(x * x + z * z);

            return cellArea / (2f * Mathf.PI * _radius * Mathf.Max(radius, _cell));
        }

        // Startup check: the points and the outline the capture trusts are grid cells turned back
        // into world points, so they have to land on the very disc the grid was built from. An
        // offset taken from anywhere else would hand out coordinates outside the zone, and only
        // somebody reading the attempt log would notice. The disc sits far from the world origin
        // and away from its own centre on purpose: a centre mixed up with another one moves the
        // points out of it.
        internal static void SelfCheck()
        {
            const float radius = 5f;
            var origin = new Vector3(120f, 64f, -340f);
            var ring = new List<Vector3>(32);

            for (int i = 0; i < 32; i++)
            {
                float angle = i * (2f * Mathf.PI / 32f);

                ring.Add(
                    new Vector3(
                        origin.x + Mathf.Cos(angle) * radius,
                        origin.y,
                        origin.z + Mathf.Sin(angle) * radius
                    )
                );
            }

            // An island over the left of the disc, so the open area is an off-centre lune: the
            // block split and the boundary trace get a shape with an edge and a curve in it.
            var island = new List<Vector3[]>
            {
                new[]
                {
                    new Vector3(origin.x - 10f, origin.y, origin.z - 10f),
                    new Vector3(origin.x + 1f, origin.y, origin.z - 10f),
                    new Vector3(origin.x + 1f, origin.y, origin.z + 10f),
                    new Vector3(origin.x - 10f, origin.y, origin.z + 10f),
                },
            };

            // The walk test needs the world's terrain, and this disc stands on ground the check
            // itself never had: off it, the strip is followed exactly as the grid builds it.
            _checkWalk = false;

            Count(
                origin,
                radius,
                island,
                new List<Vector3[]>(),
                new List<Vector3[]>(),
                new List<Vector3[]>(),
                ring,
                origin.y,
                0.4f,
                new List<Vector3>(),
                new List<Vector3>(),
                new List<Vector3>(),
                out int noGroundAreas,
                out int open
            );

            _checkWalk = true;

            bool ok = open == 1 && noGroundAreas == 0;

            // The chances are one draw's own shares: the island is the only blocked ground here
            // and nothing covers the rest with terrain, so all three say what their own state
            // holds and they add up to every draw the grid counted.
            ok =
                ok
                && Mathf.Abs(BlockedChance + NoGroundChance + AcceptedChance - 1f) < 1e-3f
                && BlockedChance > 0f
                && NoGroundChance == 0f
                && AcceptedChance > 0f;

            // One cell of slack: a cell's middle is inside the disc, but the corners its outline
            // is traced through can stick out by as much as half a cell.
            float reach = radius + _cell;

            var points = new List<Vector3>();
            // Nothing here burns the ground, and the island blocks the ground rather than standing
            // at the body's own height, so no open cell is turned away for want of room: the
            // sheltered split hands the open ground back whole but for the crumbs of the rim the
            // walk never got to (see Sheltered), a per cent of it at most. Any pocket lost to a
            // bug would be far more than that.
            ok =
                ok
                && ShelteredAreas == open
                && Mathf.Abs(ShelteredArea - AcceptedArea) < 0.01f * AcceptedArea
                && Mathf.Abs(ShelteredChance - AcceptedChance) < 0.01f
                && CreatureBurnArea == 0f;

            ok = ok && TryPoints(0, origin.y, 9, points) > 0;

            for (int i = 0; ok && i < points.Count; i++)
            {
                ok = Inside(points[i].x, points[i].z, origin, reach);
            }

            var loops = new List<List<Vector2>>();
            ok = ok && TryOutline(0, loops) && loops.Count > 0;

            for (int i = 0; ok && i < loops.Count; i++)
            {
                List<Vector2> loop = loops[i];

                for (int j = 0; ok && j < loop.Count; j++)
                {
                    ok = Inside(loop[j].x, loop[j].y, origin, reach);
                }
            }

            // The sheltered areas are followed past the disc by the strip, so they are checked
            // against that edge: one ending short of it would mean the grid was built from the
            // wrong radius, one running past it would paint ground the strip never asked for. The
            // lune's own rim is the disc's, so its shelter has to carry on outside the disc.
            var strip = new List<List<Vector2>>();
            ok = ok && ShelteredAreas > 0 && TryShelterOutline(0, strip) && strip.Count > 0;

            float stripReach = radius + Beyond + _cell;
            bool past = false;

            for (int i = 0; ok && i < strip.Count; i++)
            {
                List<Vector2> loop = strip[i];

                for (int j = 0; ok && j < loop.Count; j++)
                {
                    float dx = loop[j].x - origin.x;
                    float dz = loop[j].y - origin.z;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz);

                    ok = distance <= stripReach;
                    past = past || distance > radius;
                }
            }

            ok = ok && past;

            // The room test, on the same disc with the island counted as a wall at the body's own
            // height: the band along its edge where a body no longer fits. That band is the
            // creature's own half width (0.4 m) along the chord the island cuts through the disc
            // (about 9.8 m), so it has to be that band and neither nothing nor everything:
            // asking for the full width, or asking for no room at all, both miss it. The band is
            // read as NoRoomArea and kept out of the sheltered split: the pieces that crowd the
            // body push it nearer the fire than the cell it stands on (see Sheltered).

            // Snapshot the first count's answers: the second Count overwrites them, and the
            // failure message has to tell which of the two phases went wrong.
            bool first = ok;
            int firstAreas = ShelteredAreas;
            float firstSheltered = ShelteredArea;
            float firstAccepted = AcceptedArea;
            float firstChance = AcceptedChance;

            _checkWalk = false;

            Count(
                origin,
                radius,
                island,
                new List<Vector3[]>(),
                new List<Vector3[]>(),
                island,
                ring,
                origin.y,
                0.4f,
                new List<Vector3>(),
                new List<Vector3>(),
                new List<Vector3>(),
                out int walledNoGround,
                out int walledOpen
            );

            _checkWalk = true;

            // The band the island's own body crowds: it is counted as NoRoomArea and left out of
            // the sheltered share, which is the open ground minus that band.
            float tight = NoRoomArea;

            ok =
                ok
                && walledNoGround == 0
                && walledOpen == 1
                && ShelteredAreas == 1
                && ShelteredArea > 0f
                && tight > 3f
                && tight < 5f
                && Mathf.Abs(ShelteredArea - (AcceptedArea - tight)) < 0.01f * AcceptedArea;

            if (!ok)
            {
                SpawnerInspector.Log.LogError(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "SpawnZoneRegions self-check failed: first phase {0} (open {1}, no "
                            + "ground {2}, accepted chance {3:F2}, sheltered {4} of {5:F2}/{6:F2} "
                            + "m², points {7}, loops {8}, strip {9}, past {10}); second phase: "
                            + "walled {11}/{12}, sheltered {13} of {14:F2} m², accepted {15:F2} "
                            + "m², tight {16:F2} m² (want 3-5).",
                        first,
                        open,
                        noGroundAreas,
                        firstChance,
                        firstAreas,
                        firstSheltered,
                        firstAccepted,
                        points.Count,
                        loops.Count,
                        strip.Count,
                        past,
                        walledNoGround,
                        walledOpen,
                        ShelteredAreas,
                        ShelteredArea,
                        AcceptedArea,
                        tight
                    )
                );
            }

            // A cell the reach touches has to be covered even when only its own body reaches into
            // it: the count, the outline and the hover label are all read off these cells, and one
            // left outside because its middle stood clear of the reach would promise ground a body
            // standing there burns on. The disc stands off the world's terrain again, so the walk
            // is left out of this pass the way it is out of the first.
            _checkWalk = false;

            List<Vector2> circle = SpawnZoneBurn.Circle(
                new Vector3(origin.x + 2f, origin.y, origin.z),
                1f
            );
            var firePolygon = new Vector3[circle.Count];

            for (int i = 0; i < circle.Count; i++)
                firePolygon[i] = new Vector3(circle[i].x, origin.y, circle[i].y);

            Count(
                origin,
                radius,
                new List<Vector3[]>(),
                new List<Vector3[]>(),
                new List<Vector3[]> { firePolygon },
                new List<Vector3[]>(),
                ring,
                origin.y,
                0.4f,
                new List<Vector3>(),
                new List<Vector3>(),
                new List<Vector3>(),
                out int fireNoGround,
                out int fireOpen
            );

            _checkWalk = true;

            // The reach's own centre in the grid's coordinates, which is what every cell distance
            // below is measured from, and the farthest a cell's middle may stand from that centre
            // while its own body still reaches into the one metre circle.
            float fireX = origin.x + 2f - _center.x;
            float fireZ = origin.z - _center.z;
            float touching = 1f + _cell * Diagonal * 0.5f;
            bool promised = false;

            for (int cell = 0; cell < _cells && !promised; cell++)
            {
                if (_state[cell] != Open || !Sheltered(cell))
                    continue;

                int row = cell / _width;
                float dx = ColumnCenter(cell - row * _width) - fireX;
                float dz = RowCenter(row) - fireZ;

                promised = dx * dx + dz * dz < touching * touching;
            }

            // The two surfaces have to be there as well, or the loop above found nothing to
            // refuse and the pass would say nothing about the reach at all.
            if (promised || fireOpen == 0 || ShelteredArea <= 0f || CreatureBurnArea <= 0f)
            {
                SpawnerInspector.Log.LogError(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "SpawnZoneRegions self-check failed: fire phase (open {0}, no ground {1}, "
                            + "sheltered {2:F2} m², creature burn {3:F2} m², a sheltered cell "
                            + "reaching into the fire: {4}).",
                        fireOpen,
                        fireNoGround,
                        ShelteredArea,
                        CreatureBurnArea,
                        promised
                    )
                );
            }
        }

        private static bool Inside(float x, float z, Vector3 origin, float reach)
        {
            float dx = x - origin.x;
            float dz = z - origin.z;

            return dx * dx + dz * dz <= reach * reach;
        }

        // The cells a creature of the sheltered kind is standing on, marked from the live
        // creatures themselves before the sheltered pass counts: the game's own answer for ground
        // no measurement stands a body in. A creature out of every fire covers with its body the
        // cells its half width reaches over, so a pocket the clearance test turns away is painted
        // for the body the game put there, while ground its body does not touch keeps every test
        // Sheltered asks. The scene is searched once per capture, and a creature in flame marks
        // nothing — burning is the one thing the overlay never paints over.
        private static void MarkStanding()
        {
            Array.Clear(_stood, 0, _cells);

            SpawnZoneShelter.Standing(_standing);

            float reach = SpawnZoneShelter.BodyHalfWidth;

            if (reach <= 0f)
                return;

            for (int i = 0; i < _standing.Count; i++)
            {
                // ColumnCenter hands out offsets from the zone's own centre, so the creature's
                // world point is brought to that same frame before the two are compared.
                Vector3 point = _standing[i];
                float localX = point.x - _center.x;
                float localZ = point.z - _center.z;
                int column = Mathf.FloorToInt((localX + _extent) / _cell);
                int row = Mathf.FloorToInt((localZ + _extent) / _cell);
                int span = Mathf.CeilToInt(reach / _cell);

                for (int r = Mathf.Max(0, row - span); r <= Mathf.Min(_height - 1, row + span); r++)
                {
                    for (
                        int c = Mathf.Max(0, column - span);
                        c <= Mathf.Min(_width - 1, column + span);
                        c++
                    )
                    {
                        float dx = ColumnCenter(c) - localX;
                        float dz = RowCenter(r) - localZ;

                        if (dx * dx + dz * dz > reach * reach)
                            continue;

                        _stood[r * _width + c] = true;
                    }
                }
            }
        }

        // The sheltered areas of the last Count: the same open cells, split again by the creature's
        // own burn, so a body is checked rather than the point the fires are projected onto. The
        // flood fill is the open one with one more refusal.
        private static int CountSheltered(float height)
        {
            _shelteredOnly = true;

            int areas = CountAreas(Open, height, ShelteredCenters);

            _shelteredOnly = false;

            return areas;
        }

        private static void BuildGrid(
            Vector3 center,
            float radius,
            List<Vector3[]> obstacles,
            List<Vector3[]> noGround,
            List<Vector3[]> covered,
            List<Vector3[]> walls,
            List<Vector3> ring
        )
        {
            _center = center;
            _radius = radius;
            _cell = radius * 2f / Resolution;
            _extent = radius + Beyond;
            _width = Mathf.CeilToInt(_extent * 2f / _cell);
            _height = _width;
            _cells = _width * _height;

            if (_state == null || _state.Length < _cells)
            {
                _state = new byte[_cells];
                _visited = new bool[_cells];
                _stack = new int[_cells];
                _areaCells = new int[_cells];
                _distance = new float[_cells];
                _covered = new bool[_cells];
                _crack = new bool[_cells];
                _stood = new bool[_cells];
                _beyond = new bool[_cells];
                _cross = new bool[_cells];
                _reach = new bool[_cells];
                _room = new float[_cells];
                _walled = new bool[_cells];
                _wallRoom = new float[_cells];
            }

            Array.Clear(_state, 0, _cells);
            Array.Clear(_visited, 0, _cells);
            Array.Clear(_covered, 0, _cells);
            Array.Clear(_crack, 0, _cells);
            Array.Clear(_beyond, 0, _cells);
            Array.Clear(_cross, 0, _cells);
            Array.Clear(_reach, 0, _cells);
            Array.Clear(_walled, 0, _cells);

            BuildOutlines(center, obstacles, _outlines, _bounds);
            BuildOutlines(center, noGround, _buriedOutlines, _buriedBounds);
            BuildOutlines(center, covered, _coveredOutlines, _coveredBounds);
            BuildOutlines(center, walls, _wallOutlines, _wallBounds);

            float coveredMargin = _cell * Diagonal * 0.5f;

            _blockedRows = BuildRowBuckets(_bounds, 0f);
            _buriedRows = BuildRowBuckets(_buriedBounds, 0f);
            _coveredRows = BuildRowBuckets(_coveredBounds, coveredMargin);
            _wallRows = BuildRowBuckets(_wallBounds, 0f);

            BuildBoundary(center, ring);

            Mark("outlines");

            BuildWalk();

            Mark("walk cache");

            for (int row = 0; row < _height; row++)
            {
                float z = RowCenter(row);
                Span(_boundary, z, out float left, out float right);
                Span(_reachBoundary, z, out float reachLeft, out float reachRight);

                if (reachLeft > reachRight)
                    continue;

                // The disc's own span, so a row knows which of the cells it walks are outside it.
                // A row under the disc's edge has none.
                int discFirst = left > right ? 1 : FirstColumn(left);
                int discLast = left > right ? 0 : LastColumn(right);
                int first = FirstColumn(reachLeft);
                int last = LastColumn(reachRight);
                int rowOffset = row * _width;

                // Only the outlines whose bounds reach this row, so a cell costs the few that can
                // cover it instead of every footprint the base holds.
                List<int> blockedRow = _blockedRows[row];
                List<int> buriedRow = _buriedRows[row];
                List<int> coveredRow = _coveredRows[row];
                List<int> wallRow = _wallRows[row];

                for (int column = first; column <= last; column++)
                {
                    float x = ColumnCenter(column);
                    int cell = rowOffset + column;

                    if (_timing)
                        CellsWalked++;

                    _state[cell] = State(blockedRow, buriedRow, x, z);
                    // The whole cell and not just its middle: the count, the outline and the label
                    // are all read off these cells, and one left outside because only its middle
                    // stood clear of the reach would promise ground a body standing in it burns.
                    _covered[cell] =
                        _state[cell] == Open
                        && Inside(
                            coveredRow,
                            _coveredOutlines,
                            _coveredBounds,
                            x,
                            z,
                            coveredMargin
                        );
                    _walled[cell] = Inside(wallRow, _wallOutlines, _wallBounds, x, z, 0f);
                    _beyond[cell] = column < discFirst || column > discLast;
                    _cross[cell] = _state[cell] == Open && (!_checkWalk || WalkableAt(x, z));
                }
            }

            Mark("cells");

            BuildWallRoom();

            Mark("wall room");

            BuildReach();

            Mark("reach");
        }

        // The footprints already live in world space; the grid works around the disc's centre.
        private static void BuildOutlines(
            Vector3 center,
            List<Vector3[]> polygons,
            List<Vector2[]> outlines,
            List<float[]> bounds
        )
        {
            outlines.Clear();
            bounds.Clear();

            for (int i = 0; i < polygons.Count; i++)
            {
                Vector3[] polygon = polygons[i];
                var local = new Vector2[polygon.Length];

                float minX = float.MaxValue;
                float maxX = float.MinValue;
                float minZ = float.MaxValue;
                float maxZ = float.MinValue;

                for (int vertex = 0; vertex < polygon.Length; vertex++)
                {
                    Vector2 point = new Vector2(
                        polygon[vertex].x - center.x,
                        polygon[vertex].z - center.z
                    );
                    local[vertex] = point;

                    if (point.x < minX)
                        minX = point.x;
                    if (point.x > maxX)
                        maxX = point.x;
                    if (point.y < minZ)
                        minZ = point.y;
                    if (point.y > maxZ)
                        maxZ = point.y;
                }

                outlines.Add(local);
                bounds.Add(new[] { minX, maxX, minZ, maxZ });
            }
        }

        private static void BuildBoundary(Vector3 center, List<Vector3> ring)
        {
            _boundary.Clear();
            _reachBoundary.Clear();

            // The strip's own edge is the ring pushed out, so it follows the shape the overlay
            // fills instead of a circle that could disagree with it by a cell.
            float scale = _extent / _radius;

            for (int i = 0; i < ring.Count; i++)
            {
                var point = new Vector2(ring[i].x - center.x, ring[i].z - center.z);
                _boundary.Add(point);
                _reachBoundary.Add(point * scale);
            }
        }

        // The ground samples the walk test reads, emptied so a capture only answers the cells it
        // asks about: the strip is a rim of the grid, and most of the coarse grid is never walked.
        private static void BuildWalk()
        {
            _walkCell = WalkNode;
            _walkSide = Mathf.CeilToInt(_extent * 2f / _walkCell) + 1;
            int nodes = _walkSide * _walkSide;

            if (_walk == null || _walk.Length < nodes)
                _walk = new byte[nodes];

            Array.Clear(_walk, 0, nodes);
        }

        // Whether the creature could walk on the ground under this point, answered from the
        // cached samples: the cell that asks is a centimetre wide, the ground it stands on is
        // measured a quarter of a metre at a time.
        private static bool WalkableAt(float x, float z)
        {
            int column = Mathf.Clamp(Mathf.FloorToInt((x + _extent) / _walkCell), 0, _walkSide - 1);
            int row = Mathf.Clamp(Mathf.FloorToInt((z + _extent) / _walkCell), 0, _walkSide - 1);
            int node = row * _walkSide + column;
            byte known = _walk[node];

            if (_timing)
                WalkLookups++;

            if (known == WalkUnknown)
            {
                if (_timing)
                    WalkSamples++;

                float nodeX = _center.x - _extent + (column + 0.5f) * _walkCell;
                float nodeZ = _center.z - _extent + (row + 0.5f) * _walkCell;

                known = Walkable(nodeX, nodeZ) ? WalkYes : WalkNo;
                _walk[node] = known;
            }

            return known == WalkYes;
        }

        // Which cells of the strip a body can actually walk to from the disc. The walk starts on
        // every cell of the disc, because a spawn lands anywhere in it, and it crosses only ground
        // a body fits through: the strip keeps following a pocket over open ground and stops dead
        // at a wall, whether that wall is the sea, a bank or a row of logs standing on flat grass.
        private static void BuildReach()
        {
            BuildRoom();

            Array.Clear(_reach, 0, _cells);

            // The corridors first, the ground wide enough for the body, since a walk can only pass
            // where the body does. Every disc cell seeds the walk; the strip is never a seed, so
            // ground cut off from the disc has nothing to start from.
            int top = 0;

            for (int i = 0; i < _cells; i++)
            {
                if (!_beyond[i])
                    Step(i, ref top);
            }

            while (top > 0)
            {
                int cell = _stack[--top];
                int row = cell / _width;
                int column = cell - row * _width;

                if (column > 0)
                    Step(cell - 1, ref top);

                if (column + 1 < _width)
                    Step(cell + 1, ref top);

                if (row > 0)
                    Step(cell - _width, ref top);

                if (row + 1 < _height)
                    Step(cell + _width, ref top);
            }
        }

        // Metres from every cell to the nearest cell a body cannot cross. The strip's edge is left
        // out of it: the grid stops at the end of the strip, the world does not, so a cell past it
        // is open ground the walk could go on over rather than a wall.
        private static void BuildRoom()
        {
            float clear = _extent * 2f;

            for (int i = 0; i < _cells; i++)
            {
                _room[i] = _cross[i] || _state[i] == Outside ? clear : 0f;
            }

            Sweep(_room);
        }

        // The same distance from every cell to the nearest piece standing at the creature's own
        // height, seeded by those footprints alone: the walk's room above also answers for terrain
        // and for anything else in the column, and neither is a wall the body has to keep clear of.
        private static void BuildWallRoom()
        {
            float clear = _extent * 2f;

            for (int i = 0; i < _cells; i++)
            {
                _wallRoom[i] = _walled[i] ? 0f : clear;
            }

            Sweep(_wallRoom);
        }

        // Two chamfer sweeps (straight 1, diagonal sqrt 2) over one distance field, forward and
        // then backward with the mirrored steps: enough to carry every cell the nearest zero it
        // can be reached from. A cell seeded zero is a wall of its own and is left alone.
        private static void Sweep(float[] room)
        {
            float path = _cell * Diagonal;

            for (int row = 0; row < _height; row++)
            {
                for (int column = 0; column < _width; column++)
                {
                    int cell = row * _width + column;

                    if (room[cell] <= 0f)
                        continue;

                    float best = room[cell];
                    best = Mathf.Min(best, Road(room, column, row, -1, 0, _cell));
                    best = Mathf.Min(best, Road(room, column, row, 0, -1, _cell));
                    best = Mathf.Min(best, Road(room, column, row, -1, -1, path));
                    best = Mathf.Min(best, Road(room, column, row, 1, -1, path));
                    room[cell] = best;
                }
            }

            for (int row = _height - 1; row >= 0; row--)
            {
                for (int column = _width - 1; column >= 0; column--)
                {
                    int cell = row * _width + column;

                    if (room[cell] <= 0f)
                        continue;

                    float best = room[cell];
                    best = Mathf.Min(best, Road(room, column, row, 1, 0, _cell));
                    best = Mathf.Min(best, Road(room, column, row, 0, 1, _cell));
                    best = Mathf.Min(best, Road(room, column, row, 1, 1, path));
                    best = Mathf.Min(best, Road(room, column, row, -1, 1, path));
                    room[cell] = best;
                }
            }
        }

        private static float Road(float[] room, int column, int row, int dx, int dy, float step)
        {
            int x = column + dx;
            int y = row + dy;

            if (x < 0 || x >= _width || y < 0 || y >= _height)
                return float.MaxValue;

            return room[y * _width + x] + step;
        }

        // Whether a body can pass through this cell: crossable ground with its own width of room.
        private static bool Fits(int cell)
        {
            return _cross[cell] && _room[cell] >= _bodyHalf;
        }

        private static void Step(int cell, ref int top)
        {
            if (!_reach[cell] && Fits(cell))
            {
                _reach[cell] = true;
                _stack[top++] = cell;
            }
        }

        // The ground a body could walk on at one point: the terrain has to be there and stand
        // above the water, and the slope it meets over its own span has to be one it can climb. A
        // sample the game has none for is the void past the world's edge, and a body cannot walk
        // off the world any more than it can walk on water.
        private static bool Walkable(float x, float z)
        {
            var point = new Vector3(x, 0f, z);

            if (!Heightmap.GetHeight(point, out float height) || height < SeaLevel)
                return false;

            if (
                !Heightmap.GetHeight(point + new Vector3(-WalkStep, 0f, 0f), out float left)
                || !Heightmap.GetHeight(point + new Vector3(WalkStep, 0f, 0f), out float right)
                || !Heightmap.GetHeight(point + new Vector3(0f, 0f, -WalkStep), out float below)
                || !Heightmap.GetHeight(point + new Vector3(0f, 0f, WalkStep), out float above)
            )
            {
                return false;
            }

            float dx = (right - left) / (2f * WalkStep);
            float dz = (above - below) / (2f * WalkStep);

            return dx * dx + dz * dz <= WalkSlope * WalkSlope;
        }

        // The ring is convex, so a row only needs the two outermost intersections to know which
        // cells are inside it: one edge loop per row instead of one test per cell.
        private static void Span(List<Vector2> boundary, float z, out float left, out float right)
        {
            left = float.MaxValue;
            right = float.MinValue;

            for (int i = 0, previous = boundary.Count - 1; i < boundary.Count; previous = i++)
            {
                Vector2 a = boundary[i];
                Vector2 b = boundary[previous];

                if (a.y > z == b.y > z)
                    continue;

                float x = (b.x - a.x) * (z - a.y) / (b.y - a.y) + a.x;

                if (x < left)
                    left = x;
                if (x > right)
                    right = x;
            }
        }

        private static float ColumnCenter(int column)
        {
            return (column + 0.5f) * _cell - _extent;
        }

        private static float RowCenter(int row)
        {
            return (row + 0.5f) * _cell - _extent;
        }

        private static int FirstColumn(float x)
        {
            int column = Mathf.CeilToInt((x + _extent) / _cell - 0.5f);

            return Mathf.Clamp(column, 0, _width - 1);
        }

        private static int LastColumn(float x)
        {
            int column = Mathf.FloorToInt((x + _extent) / _cell - 0.5f);

            return Mathf.Clamp(column, 0, _width - 1);
        }

        // Objects and terrain are kept apart: an area an object blocks and one the terrain covers
        // are counted, tinted and beamed on their own.
        private static byte State(List<int> blockedRow, List<int> buriedRow, float x, float z)
        {
            if (Inside(blockedRow, _outlines, _bounds, x, z, 0f))
                return Blocked;

            return Inside(buriedRow, _buriedOutlines, _buriedBounds, x, z, 0f) ? Buried : Open;
        }

        // The same test as below, over the outlines a row can meet: the indices are those whose
        // bounds reach that row's height, so the bounds are still asked, just far less often.
        private static bool Inside(
            List<int> row,
            List<Vector2[]> outlines,
            List<float[]> bounds,
            float x,
            float z,
            float margin
        )
        {
            if (row == null)
                return false;

            for (int index = 0; index < row.Count; index++)
            {
                if (Inside(row[index], outlines, bounds, x, z, margin))
                    return true;
            }

            return false;
        }

        private static bool Inside(
            int index,
            List<Vector2[]> outlines,
            List<float[]> bounds,
            float x,
            float z,
            float margin
        )
        {
            float[] box = bounds[index];

            if (
                x < box[0] - margin
                || x > box[1] + margin
                || z < box[2] - margin
                || z > box[3] + margin
            )
                return false;

            if (Contains(outlines[index], x, z))
                return true;

            return margin > 0f && Distance(outlines[index], x, z) <= margin;
        }

        // Which rows each outline's bounds reach, one list per row. An outline reaching no row of
        // the grid is kept by none of them, which is the same answer the bounds gave before.
        private static List<int>[] BuildRowBuckets(List<float[]> bounds, float margin)
        {
            var rows = new List<int>[_height];

            for (int i = 0; i < bounds.Count; i++)
            {
                float[] box = bounds[i];
                int first = Mathf.Max(RowOf(box[2] - margin) - 1, 0);
                int last = Mathf.Min(RowOf(box[3] + margin) + 1, _height - 1);

                for (int row = first; row <= last; row++)
                {
                    if (rows[row] == null)
                        rows[row] = new List<int>();

                    rows[row].Add(i);
                }
            }

            return rows;
        }

        private static int RowOf(float z)
        {
            return Mathf.Clamp(Mathf.FloorToInt((z + _extent) / _cell), 0, _height - 1);
        }

        private static bool Inside(List<Vector2[]> outlines, List<float[]> bounds, float x, float z)
        {
            return Inside(outlines, bounds, x, z, 0f);
        }

        // The same test with a margin, so a point standing just outside a polygon still counts as
        // inside it. The margin only widens the bounds a polygon is ruled out by, and the distance
        // is only measured for the few points that fail the bounds, so a cell far from every
        // polygon costs what it always did.
        private static bool Inside(
            List<Vector2[]> outlines,
            List<float[]> bounds,
            float x,
            float z,
            float margin
        )
        {
            for (int i = 0; i < outlines.Count; i++)
            {
                float[] box = bounds[i];

                if (
                    x < box[0] - margin
                    || x > box[1] + margin
                    || z < box[2] - margin
                    || z > box[3] + margin
                )
                    continue;

                if (Contains(outlines[i], x, z))
                    return true;

                if (margin > 0f && Distance(outlines[i], x, z) <= margin)
                    return true;
            }

            return false;
        }

        // How far the point stands from the polygon's own edge. The point is known to be outside
        // it, so the nearest edge is the answer, and the nearest edge of a polygon the point is
        // inside would be no distance at all.
        private static float Distance(Vector2[] polygon, float x, float z)
        {
            if (_timing)
                DistanceEdges += polygon.Length;

            var point = new Vector2(x, z);
            float best = float.MaxValue;

            for (int i = 0, previous = polygon.Length - 1; i < polygon.Length; previous = i++)
            {
                Vector2 from = polygon[previous];
                Vector2 edge = polygon[i] - from;
                float length = edge.sqrMagnitude;
                float along =
                    length > 0f ? Mathf.Clamp01(Vector2.Dot(point - from, edge) / length) : 0f;
                float dx = from.x + edge.x * along - point.x;
                float dz = from.y + edge.y * along - point.y;
                float squared = dx * dx + dz * dz;

                if (squared < best)
                    best = squared;
            }

            return Mathf.Sqrt(best);
        }

        // Even-odd crossing test, so it does not care about the polygon's winding.
        private static bool Contains(Vector2[] polygon, float x, float z)
        {
            if (_timing)
                ContainsEdges += polygon.Length;

            bool inside = false;

            for (int i = 0, previous = polygon.Length - 1; i < polygon.Length; previous = i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[previous];

                if (a.y > z == b.y > z)
                    continue;

                float cross = (b.x - a.x) * (z - a.y) / (b.y - a.y) + a.x;

                if (x < cross)
                    inside = !inside;
            }

            return inside;
        }

        // Adds one centre per area of the target state and returns how many there are. An area
        // counts whatever its size: the sampling is continuous, so a sliver of a few square
        // centimetres still holds spawnable points, it is only unlikely to be hit.
        private static int CountAreas(byte target, float height, List<Vector3> centers)
        {
            // Every pass walks its own cells, so a pass run before this one cannot hide any.
            Array.Clear(_visited, 0, _cells);
            BuildDistance(target);

            int areas = 0;

            for (int start = 0; start < _cells; start++)
            {
                if (!Matches(start, target) || _visited[start])
                    continue;

                int size = Flood(start, target);

                // A sliver a cell or two thick is not ground: it is the gap the sampling leaves
                // where a piece's footprint and a fire's reach nearly meet, so the label promised
                // a creature somewhere its body would hang into one or the other. Only the
                // sheltered pass is asked, and the whole sliver is written off at once, so no
                // count, outline or beam can keep a piece of it.
                if (_shelteredOnly && Thin(size))
                {
                    for (int i = 0; i < size; i++)
                    {
                        _crack[_areaCells[i]] = true;
                    }

                    continue;
                }

                // A pocket lying wholly past the disc is not part of the zone: only ground a spawn
                // can land on is counted, and the strip is followed to show where a pocket the
                // disc cuts carries on, not to add pockets of its own.
                if (_shelteredOnly && !TouchesDisc(size))
                    continue;

                // Only the live open areas are seeded: they are the ones the capture asks for the
                // points and the outline of, index for index with the centres it was handed. The
                // sheltered pass seeds its own list, so both outlines stay reachable.
                if (target == Open)
                {
                    if (_shelteredOnly)
                    {
                        _shelterSeeds.Add(start);
                    }
                    else
                    {
                        _openSeeds.Add(start);
                    }
                }

                centers.Add(AreaCenter(size, height));
                areas++;
            }

            return areas;
        }

        // Whether an area is a crack in the sampling rather than ground: no cell of it is farther
        // than CrackRoom cells from its own edge. The distance is the same chamfer field the
        // centres are picked from, so a sliver reads as what it is instead of being measured a
        // second way, and a real pocket, however thin a band it is, has cells well inside it.
        private static bool Thin(int size)
        {
            for (int i = 0; i < size; i++)
            {
                if (_distance[_areaCells[i]] >= CrackRoom)
                    return false;
            }

            return true;
        }

        // The cell farthest from the area's edges: the middle of its widest part. The average of
        // the cells falls in a gap when the area curves around an object, and a cell hugging the
        // object's outline would put the beam, and the listed coordinate, against the edge.
        private static Vector3 AreaCenter(int size, float height)
        {
            int best = _areaCells[0];
            float bestDistance = float.MinValue;

            for (int i = 0; i < size; i++)
            {
                int cell = _areaCells[i];

                if (_distance[cell] <= bestDistance)
                    continue;

                bestDistance = _distance[cell];
                best = cell;
            }

            return CellPoint(best, height);
        }

        // A grid cell as a world point on the overlay's flat plane.
        private static Vector3 CellPoint(int cell, float height)
        {
            int row = cell / _width;

            return new Vector3(
                _center.x + ColumnCenter(cell - row * _width),
                height,
                _center.z + RowCenter(row)
            );
        }

        // Points to test the game's own checks on inside one open area of the last Count, the
        // roomiest cell first: the area's own bounds are split into blocks and the cell farthest
        // from an edge of each block is kept, so the points spread over the whole shape instead of
        // crowding its middle. The distances are the ones CountAreas(Open) built last, which is
        // also where the seeds come from; an area is only written off when the game rejects them
        // all.
        internal static int TryPoints(int areaIndex, float height, int max, List<Vector3> points)
        {
            points.Clear();

            if (areaIndex < 0 || areaIndex >= _openSeeds.Count || max <= 0)
                return 0;

            Array.Clear(_visited, 0, _cells);

            int size = Flood(_openSeeds[areaIndex], Open);
            if (size <= 0)
                return 0;

            int minColumn = _width - 1;
            int maxColumn = 0;
            int minRow = _height - 1;
            int maxRow = 0;

            for (int i = 0; i < size; i++)
            {
                int cell = _areaCells[i];
                int row = cell / _width;
                int column = cell - row * _width;

                if (column < minColumn)
                    minColumn = column;
                if (column > maxColumn)
                    maxColumn = column;
                if (row < minRow)
                    minRow = row;
                if (row > maxRow)
                    maxRow = row;
            }

            int blocks = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(max)), 1, MaxBlocks);
            int blockCount = blocks * blocks;
            int columns = maxColumn - minColumn + 1;
            int rows = maxRow - minRow + 1;

            for (int i = 0; i < blockCount; i++)
            {
                _blockCell[i] = -1;
                _blockDistance[i] = 0f;
            }

            for (int i = 0; i < size; i++)
            {
                int cell = _areaCells[i];
                int row = cell / _width;
                int column = cell - row * _width;
                int blockRow = Mathf.Clamp((row - minRow) * blocks / rows, 0, blocks - 1);
                int blockColumn = Mathf.Clamp(
                    (column - minColumn) * blocks / columns,
                    0,
                    blocks - 1
                );
                int block = blockRow * blocks + blockColumn;

                if (_distance[cell] <= _blockDistance[block])
                    continue;

                _blockDistance[block] = _distance[cell];
                _blockCell[block] = cell;
            }

            // Roomiest block first, so the point the beam always took is the one tested first and
            // the log keeps its coordinate whenever the game accepts it.
            while (points.Count < max)
            {
                int pick = -1;
                float pickDistance = 0f;

                for (int i = 0; i < blockCount; i++)
                {
                    if (_blockCell[i] < 0 || _blockDistance[i] <= pickDistance)
                        continue;

                    pick = i;
                    pickDistance = _blockDistance[i];
                }

                if (pick < 0)
                    break;

                points.Add(CellPoint(_blockCell[pick], height));
                _blockCell[pick] = -1;
            }

            return points.Count;
        }

        // The outline of one of the sheltered areas the last Count returned, as loops of world
        // points: the same trace the open areas get, flooded over the sheltered cells. areaIndex
        // indexes `ShelteredCenters` in the order the centres were added.
        internal static bool TryShelterOutline(int areaIndex, List<List<Vector2>> loops)
        {
            loops.Clear();

            if (areaIndex < 0 || areaIndex >= _shelterSeeds.Count)
                return false;

            Array.Clear(_visited, 0, _cells);

            _shelteredOnly = true;

            int size = Flood(_shelterSeeds[areaIndex], Open);

            BuildEdges(size);

            bool traced = TraceEdges(loops);

            _shelteredOnly = false;

            return traced;
        }

        // The outline of one of the open areas the last Count returned, as loops of world points:
        // its own cells are traced on the grid, holes included, so a caller can paint ground the
        // game rejects with the area's very shape instead of leaving it green. areaIndex indexes
        // the open centres in the order they were added.
        internal static bool TryOutline(int areaIndex, List<List<Vector2>> loops)
        {
            loops.Clear();

            if (areaIndex < 0 || areaIndex >= _openSeeds.Count)
                return false;

            Array.Clear(_visited, 0, _cells);

            int size = Flood(_openSeeds[areaIndex], Open);
            BuildEdges(size);

            return TraceEdges(loops);
        }

        // One edge per side of a cell whose neighbour is not part of the same area, directed so a
        // loop can be walked from edge to edge without ever guessing.
        private static void BuildEdges(int size)
        {
            int side = _width + 1;
            int points = side * (_height + 1);

            if (_firstEdge == null || _firstEdge.Length < points)
            {
                _firstEdge = new int[points];
            }

            for (int i = 0; i < points; i++)
            {
                _firstEdge[i] = -1;
            }

            _edgeFrom.Clear();
            _edgeTo.Clear();
            _edgeNext.Clear();

            for (int i = 0; i < size; i++)
            {
                int cell = _areaCells[i];
                int row = cell / _width;
                int column = cell - row * _width;

                if (!IsArea(column - 1, row))
                {
                    AddEdge(Point(column, row), Point(column, row + 1));
                }

                if (!IsArea(column + 1, row))
                {
                    AddEdge(Point(column + 1, row + 1), Point(column + 1, row));
                }

                if (!IsArea(column, row - 1))
                {
                    AddEdge(Point(column + 1, row), Point(column, row));
                }

                if (!IsArea(column, row + 1))
                {
                    AddEdge(Point(column, row + 1), Point(column + 1, row + 1));
                }
            }
        }

        private static bool IsArea(int column, int row)
        {
            if (column < 0 || column >= _width || row < 0 || row >= _height)
                return false;

            return _visited[row * _width + column];
        }

        // Cell corners as one index, so an edge is two ints and tracing needs no dictionary.
        private static int Point(int column, int row)
        {
            return row * (_width + 1) + column;
        }

        private static void AddEdge(int from, int to)
        {
            int edge = _edgeFrom.Count;

            _edgeFrom.Add(from);
            _edgeTo.Add(to);
            _edgeNext.Add(_firstEdge[from]);
            _firstEdge[from] = edge;
        }

        // Follows the boundary from one edge to the next through their shared corner until it
        // comes back to the start, which is one loop of the area's outline.
        private static bool TraceEdges(List<List<Vector2>> loops)
        {
            int edges = _edgeFrom.Count;
            if (edges == 0)
                return false;

            bool[] used = new bool[edges];

            for (int i = 0; i < edges; i++)
            {
                if (used[i])
                    continue;

                _outline.Clear();

                int edge = i;
                int first = _edgeFrom[i];
                int point = first;

                while (edge >= 0)
                {
                    used[edge] = true;
                    _outline.Add(World(point));

                    point = _edgeTo[edge];

                    if (point == first)
                        break;

                    edge = NextEdge(point, used);
                }

                if (_outline.Count < 3)
                    continue;

                Simplify(_outline);

                if (_outline.Count >= 3)
                {
                    loops.Add(new List<Vector2>(_outline));
                }
            }

            return loops.Count > 0;
        }

        private static int NextEdge(int point, bool[] used)
        {
            for (int edge = _firstEdge[point]; edge >= 0; edge = _edgeNext[edge])
            {
                if (!used[edge])
                    return edge;
            }

            return -1;
        }

        private static Vector2 World(int point)
        {
            int side = _width + 1;
            int column = point % side;
            int row = point / side;

            return new Vector2(
                _center.x - _extent + column * _cell,
                _center.z - _extent + row * _cell
            );
        }

        // The grid outline is a staircase: the corners are enough, since every other point sits
        // in the middle of a straight side.
        private static void Simplify(List<Vector2> loop)
        {
            int count = loop.Count;
            if (count < 3)
                return;

            _corners.Clear();

            for (int i = 0; i < count; i++)
            {
                Vector2 previous = loop[(i + count - 1) % count];
                Vector2 current = loop[i];
                Vector2 next = loop[(i + 1) % count];
                Vector2 before = current - previous;
                Vector2 after = next - current;

                if (
                    Mathf.Abs(before.x * after.y - before.y * after.x) < 1e-4f
                    && Vector2.Dot(before, after) > 0f
                )
                {
                    continue;
                }

                _corners.Add(current);
            }

            loop.Clear();
            loop.AddRange(_corners);
        }

        // Whether a cell belongs to the area being counted: its state, and, for the sheltered pass,
        // that no fire covers the ground a body stands on and no piece at the body's own height
        // crowds it (see Sheltered). The walk's own room (see Fits) still decides only where a body
        // can walk: the terrain it answers for is not a wall a body has to stand clear of. The
        // disc's rim is the one place the walk itself is asked for, because the rim is where the
        // zone hands over to the strip (see Sheltered).
        private static bool Matches(int cell, byte target)
        {
            // The sheltered pass reads the burn flag, which covers the disc and the strip; every
            // other pass stays the disc's own ground. The strip only carries on over ground the
            // creature could walk, so a pocket the disc cuts is followed no further than a body
            // could go.
            if (_shelteredOnly)
                return target == Open && Sheltered(cell);

            return !_beyond[cell] && _state[cell] == target;
        }

        // Whether a cell is ground no fire burns a body on: open ground out of every volume's
        // reach, that the walk reached, with room for the body to stand where the cell is. One
        // cell answers before the room, the crack and the walk: a creature of the kind standing
        // on it out of every fire, which is the game having put a body there and that body not
        // burning — the proof a clearance measurement cannot give in a pocket too thin for one.
        // The room is asked for because the pieces standing at the body's own height push it off the
        // cell's middle: a creature pressed against a wood_pole_log_4 stands nearer the fire than
        // the point the overlay judges, so ground crowded at that height is not sheltered and is
        // only counted on its own as NoRoomArea. The terrain is not asked for room either (a body
        // standing on a bank is still unburned ground), and the strip still only carries ground
        // the walk reached, so a cell on the disc's edge the walk never got to is a crumb of the
        // rim rather than a place a creature stands: at a spawner ringed with wood_pole_log_4
        // that is the couple of centimetres left between the fence and the disc's edge, which no
        // fire reaches and no body stands in. Every count, every painted outline and every beam
        // reads this one answer, so none of them can disagree.
        private static bool Sheltered(int cell)
        {
            if (_state[cell] != Open || _covered[cell])
                return false;

            // A creature of the kind standing on this cell with no fire reaching it is the game's
            // own answer: it put a body here and the body does not burn, so no measurement gets
            // to refuse the spot — a pocket too thin for the clearance below, a crack the
            // sampling leaves and ground the walk never reached all hold the creature the
            // spawner brought in (see MarkStanding).
            if (_stood[cell])
                return true;

            if (_crack[cell] || _wallRoom[cell] < _bodyHalf)
                return false;

            return _beyond[cell] ? _reach[cell] : _reach[cell] || !FacesStrip(cell);
        }

        // Whether the strip starts one step from this cell, which is what makes it part of the
        // disc's rim: the cells of the disc the counts keep that touch the strip.
        private static bool FacesStrip(int cell)
        {
            int row = cell / _width;
            int column = cell - row * _width;

            return (column > 0 && _beyond[cell - 1])
                || (column + 1 < _width && _beyond[cell + 1])
                || (row > 0 && _beyond[cell - _width])
                || (row + 1 < _height && _beyond[cell + _width]);
        }

        private static bool TouchesDisc(int size)
        {
            for (int i = 0; i < size; i++)
            {
                if (!_beyond[_areaCells[i]])
                    return true;
            }

            return false;
        }

        // Distance, in cells, from every cell of the target state to the nearest cell that is not
        // part of such an area: another area, a blocked footprint, or the outside of the disc. Two
        // sweeps with the usual chamfer weights (straight 1, diagonal sqrt 2) are enough to pick a
        // point with room around it.
        private static void BuildDistance(byte target)
        {
            for (int i = 0; i < _cells; i++)
            {
                _distance[i] = Matches(i, target) ? float.MaxValue / 4f : 0f;
            }

            for (int row = 0; row < _height; row++)
            {
                for (int column = 0; column < _width; column++)
                {
                    int cell = row * _width + column;

                    if (_distance[cell] <= 0f)
                        continue;

                    float best = _distance[cell];
                    best = Mathf.Min(best, Neighbour(column, row, -1, 0, 1f));
                    best = Mathf.Min(best, Neighbour(column, row, 0, -1, 1f));
                    best = Mathf.Min(best, Neighbour(column, row, -1, -1, Diagonal));
                    best = Mathf.Min(best, Neighbour(column, row, 1, -1, Diagonal));
                    _distance[cell] = best;
                }
            }

            for (int row = _height - 1; row >= 0; row--)
            {
                for (int column = _width - 1; column >= 0; column--)
                {
                    int cell = row * _width + column;

                    if (_distance[cell] <= 0f)
                        continue;

                    float best = _distance[cell];
                    best = Mathf.Min(best, Neighbour(column, row, 1, 0, 1f));
                    best = Mathf.Min(best, Neighbour(column, row, 0, 1, 1f));
                    best = Mathf.Min(best, Neighbour(column, row, 1, 1, Diagonal));
                    best = Mathf.Min(best, Neighbour(column, row, -1, 1, Diagonal));
                    _distance[cell] = best;
                }
            }
        }

        private static float Neighbour(int column, int row, int dx, int dy, float step)
        {
            int x = column + dx;
            int y = row + dy;

            if (x < 0 || x >= _width || y < 0 || y >= _height)
                return float.MaxValue;

            return _distance[y * _width + x] + step;
        }

        // Four-way flood fill: areas touching only at a corner stay separate, which matches what
        // one can walk through.
        private static int Flood(int start, byte target)
        {
            int top = 0;
            int size = 0;

            _visited[start] = true;
            _stack[top++] = start;

            while (top > 0)
            {
                int cell = _stack[--top];

                _areaCells[size] = cell;
                size++;

                int row = cell / _width;
                int column = cell - row * _width;

                if (column > 0)
                    Visit(cell - 1, target, ref top);

                if (column + 1 < _width)
                    Visit(cell + 1, target, ref top);

                if (row > 0)
                    Visit(cell - _width, target, ref top);

                if (row + 1 < _height)
                    Visit(cell + _width, target, ref top);
            }

            return size;
        }

        private static void Visit(int cell, byte target, ref int top)
        {
            if (!Matches(cell, target) || _visited[cell])
                return;

            _visited[cell] = true;
            _stack[top++] = cell;
        }
    }
}

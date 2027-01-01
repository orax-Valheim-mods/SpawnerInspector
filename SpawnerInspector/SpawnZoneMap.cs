using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace SpawnerInspector
{
    // The spawn zone as the game sees it: the disc FindSpawnPoint draws from, and the footprint of
    // every collider IsBlocked would hit above it. Both are kept as outlines (a ring and the
    // obstacles' contours), so the overlay has the zone's real shape instead of sampled cells.
    internal static class SpawnZoneMap
    {
        internal const int RingSegments = 64;

        // Lifted slightly above the terrain so the filled area and the contours do not sink into
        // the ground they describe.
        private const float GroundOffset = 0.15f;

        // How many times the areas are counted against the game's own checks, painting the
        // colliders those checks name in between: one sweep to paint, one to confirm. A zone
        // walled in by many separate pieces stops early rather than pay a grid pass per piece.
        private const int MaxSweeps = 3;

        // Points each free area is judged by: cells are split into thirds of the area's own bounds
        // and the roomiest cell of each third is tested, so one patch of ground the floor check
        // rejects cannot condemn the whole area.
        private const int MaxSamples = 9;

        internal static readonly List<Vector3> Ring = new List<Vector3>(RingSegments);

        // Blocked footprints, already clipped to the disc, with their vertices on the ground.
        internal static readonly List<Vector3[]> Obstacles = new List<Vector3[]>();

        // The collider each blocked footprint belongs to, index for index, so the hover can name
        // the object the area it points at stands for.
        internal static readonly List<Collider> ObstacleOwners = new List<Collider>();

        // The disc's ground that FindFloor rejects: the terrain stands more than a metre above the
        // sampled point there, so no spawn can land on it. Kept apart from the collider footprints
        // so the overlay can paint it differently, and merged with them for the area counts.
        internal static readonly List<Vector3[]> NoGround = new List<Vector3[]>();
        internal static int NoGroundCount;

        // The ground a lit fire would set a creature on fire on: the footprint of each burning
        // fire's damage sphere. Unlike a blocking footprint it is not clipped to the disc, so a fire
        // standing outside the zone still shows its whole reach. It is spawnable ground, so the
        // overlay paints it over the green instead of cutting it out of it.
        internal static readonly List<Vector3[]> Burn = new List<Vector3[]>();

        // The same footprint for the fires that are out: they burn nothing, so they stay spawnable
        // ground, but the overlay paints them in their own colour instead of hiding them.
        internal static readonly List<Vector3[]> BurnOut = new List<Vector3[]>();

        // The ground a creature standing on the plane must keep its whole body off: the same
        // fires fitted against the body of the creature a spawner brings in, so it is wider than
        // their own projected reach (see SpawnZoneShelter). The green it does not cover is the
        // sheltered ground a creature can spawn on with its full width clear of every fire.
        internal static readonly List<Vector3[]> CreatureBurn = new List<Vector3[]>();

        internal static Vector3 Origin;
        internal static float Radius;

        // The spawner this zone belongs to, so the hover can name its settings even when its own
        // prefab has no collider to point at.
        internal static SpawnArea Spawner;

        // The overlay is a flat plane: every point of the ring and of the obstacles sits at this
        // single height, so the drawn area never follows the terrain.
        internal static float Height;
        internal static int ObstacleCount;

        // How many separate areas the disc is split into: the blocked ones (obstacle outlines) and
        // the free ones between them.
        internal static int BlockedRegions;
        internal static int FreeRegions = 1;

        // Surfaces of the last capture in square metres, from the same grid as the counts: the
        // ground an object blocks, the ground the terrain covers and the ground left for a spawn.
        // They are the fill's own parts and add up to the disc, so two overlapping footprints
        // count once.
        internal static float BlockedArea;
        internal static float NoGroundArea;
        internal static float AcceptedArea;

        // The same three as one draw's own chances, read from the same last grid: a share of the
        // surface is not a share of the draws, which crowd the middle of the disc (see
        // SpawnZoneRegions.DrawChance).
        internal static float BlockedChance;
        internal static float NoGroundChance;
        internal static float AcceptedChance;

        // One point per area, near its middle, where the HUD drops a vertical beam: the free areas
        // an attempt can land in, the areas an object blocks and the ones the terrain covers.
        internal static readonly List<Vector3> BlockedCenters = new List<Vector3>();
        internal static readonly List<Vector3> FreeCenters = new List<Vector3>();
        internal static readonly List<Vector3> NoGroundCenters = new List<Vector3>();

        // The open ground split by the creature's own body: one beam per area no burning volume
        // reaches a body on, how many there are, their surface and one draw's own share of it,
        // plus the open ground a body would burn on. ShelterKnown is false when the creature could
        // not be read, so the summary says so instead of calling every open area sheltered.
        internal static readonly List<Vector3> ShelterCenters = new List<Vector3>();

        // The outline of each sheltered area, one entry per loop of the grid. The grid is where the
        // sheltered ground is decided — the open cells no fire reaches a body on — so both the
        // contour and the fill are cut to these traces: the fill is the open spans narrowed to
        // them, and the ground a body would burn on is in neither.
        internal static readonly List<Vector3[]> ShelterOutlines = new List<Vector3[]>();
        internal static int ShelterRegions;
        internal static float ShelteredArea;
        internal static float CreatureBurnArea;
        internal static float ShelteredChance;
        internal static bool ShelterKnown;

        // Why the capture has fewer spawnable areas than its green geometry shows, ready to be
        // appended to the attempt log; null when every free area has a point the game accepts.
        internal static string UnspawnableNote;

        internal static float CapturedAt = -1f;

        private static readonly List<Vector2> _disc = new List<Vector2>(RingSegments);
        private static readonly List<List<Vector2>> _footprints = new List<List<Vector2>>();
        private static readonly List<Collider> _footprintOwners = new List<Collider>();
        private static readonly List<Vector3> _samples = new List<Vector3>(MaxSamples);
        private static readonly List<Vector2> _clipped = new List<Vector2>();
        private static readonly List<Vector2> _buffer = new List<Vector2>();
        private static readonly List<string> _rejectedAreas = new List<string>();
        private static readonly List<List<Vector2>> _terrain = new List<List<Vector2>>();
        private static readonly List<List<Vector2>> _fires = new List<List<Vector2>>();
        private static readonly List<List<Vector2>> _outFires = new List<List<Vector2>>();
        private static readonly List<List<Vector2>> _creatureFires = new List<List<Vector2>>();
        private static readonly List<List<Vector2>> _shelterLoops = new List<List<Vector2>>();

        // The blocked footprints standing at the creature's own height, rebuilt before every
        // count: the body has to fit between those, while a piece hanging over the column — a
        // roof, a ceiling brazier — is a wall for no one standing under it.
        private static readonly List<Vector3[]> _walls = new List<Vector3[]>();

        // Areas the floor check rejected and that had to be painted no-ground, so the attempt line
        // keeps saying why they are not open; and the frames for that outline and for the note.
        private static readonly List<string> _floorAreas = new List<string>();
        private static readonly List<List<Vector2>> _areaOutline = new List<List<Vector2>>();
        private static readonly List<string> _note = new List<string>();

        // Obstacles already painted by Paint(), so a second sweep cannot add the same outline
        // twice and stall the sweeps on a zone it keeps rejecting.
        private static readonly HashSet<int> _painted = new HashSet<int>();

        // Only the spawner holding the focus is drawn: another spawner can be nearer to the
        // player than the one this zone was captured from, and its picture must not stay up under
        // that one.
        internal static bool TryGetRecent(float lifetime, out float age)
        {
            age = Time.time - CapturedAt;

            return CapturedAt >= 0f
                && Ring.Count > 0
                && age <= lifetime
                && SpawnerFocus.Shows(Spawner);
        }

        internal static void Capture(
            Vector3 origin,
            float radius,
            bool onGroundOnly,
            SpawnArea spawner
        )
        {
            Ring.Clear();
            Obstacles.Clear();
            ObstacleOwners.Clear();
            NoGround.Clear();
            Burn.Clear();
            BurnOut.Clear();
            CreatureBurn.Clear();
            _disc.Clear();
            _footprints.Clear();
            _footprintOwners.Clear();
            _terrain.Clear();
            _fires.Clear();
            _outFires.Clear();
            _creatureFires.Clear();
            ObstacleCount = 0;
            NoGroundCount = 0;
            BlockedRegions = 0;
            FreeRegions = 0;
            BlockedArea = 0f;
            NoGroundArea = 0f;
            AcceptedArea = 0f;
            BlockedChance = 0f;
            NoGroundChance = 0f;
            AcceptedChance = 0f;
            BlockedCenters.Clear();
            FreeCenters.Clear();
            NoGroundCenters.Clear();
            ShelterCenters.Clear();
            ShelterOutlines.Clear();
            ShelterRegions = 0;
            ShelteredArea = 0f;
            CreatureBurnArea = 0f;
            ShelteredChance = 0f;
            ShelterKnown = false;
            UnspawnableNote = null;
            _rejectedAreas.Clear();
            _floorAreas.Clear();
            _painted.Clear();
            Origin = origin;
            Radius = radius;
            Spawner = spawner;
            Height = origin.y;

            ZoneSystem zone = ZoneSystem.instance;
            if (zone == null || radius <= 0f)
                return;

            // The whole disc is swept in one frame, on the attempt's own thread, so a hitch felt
            // every time a spawner tries is measured rather than guessed at: each part below is
            // timed and the line is written under its own switch, one per capture.
            Stopwatch watch =
                SpawnerInspector.LogCapture != null && SpawnerInspector.LogCapture.Value
                    ? Stopwatch.StartNew()
                    : null;
            StringBuilder timings = watch == null ? null : new StringBuilder();
            long marked = 0;

            void Mark(string part)
            {
                if (watch == null)
                    return;

                long now = watch.ElapsedMilliseconds;

                if (timings.Length > 0)
                    timings.Append(", ");

                timings.Append(part).Append(' ').Append(now - marked).Append(" ms");
                marked = now;
            }

            // The flat plane is placed once, at the player or at the floor under the spawner
            // instead of following the terrain under every point.
            Height = FloorHeight(zone, origin);

            BuildRing();

            Mark("ring");

            // The floor check runs on every attempt, whatever m_onGroundOnly is, so this part of
            // the disc is never spawnable and must not stay green.
            SpawnZoneNoGround.Collect(origin, radius, _terrain);

            for (int i = 0; i < _terrain.Count; i++)
            {
                if (!ClipToDisc(_terrain[i]))
                    continue;

                NoGround.Add(ToWorld(_clipped));
            }

            Mark("no ground");

            // The reach of a fire does not depend on any spawn check, so it is collected either
            // way, and every reach is kept whole: a fire is drawn wherever it stands, inside the
            // disc or not, with its sphere projected onto the same flat plane the overlay draws on.
            SpawnZoneBurn.Collect(Height, _fires, _outFires);

            for (int i = 0; i < _fires.Count; i++)
            {
                Burn.Add(ToWorld(_fires[i]));
            }

            for (int i = 0; i < _outFires.Count; i++)
            {
                BurnOut.Add(ToWorld(_outFires[i]));
            }

            // The same fires, but fitted against the whole body of the creature a spawner brings
            // in: a flame burns the ground over its own reach, and a creature over the reach plus
            // its own width, so this layer is what says whether a spawned creature would be safe.
            SpawnZoneShelter.Collect(Height, _creatureFires);
            ShelterKnown = SpawnZoneShelter.Known;

            for (int i = 0; i < _creatureFires.Count; i++)
            {
                CreatureBurn.Add(ToWorld(_creatureFires[i]));
            }

            Mark("fires");

            // Every object standing in the disc is painted where it covers the ground, whether or
            // not the game's own block check runs there: FindSpawnPoint only calls IsBlocked when
            // m_onGroundOnly is set, and a spawner without it takes a point under a built floor
            // anyway, but the object still stands in that column and the overlay must say so
            // instead of painting the ground under it as free. The setting decides what the game
            // refuses, not what the drawing shows.
            SpawnZoneObstacles.Collect(zone, origin, radius, _footprints, _footprintOwners);

            for (int i = 0; i < _footprints.Count; i++)
            {
                if (!ClipToDisc(_footprints[i]))
                {
                    // The overlap query asks the collider's own shape while the clip walks the
                    // disc's 64 corners in float32, so a footprint reaching in by a hair clips
                    // away whole. Ground lost that thin paints nothing either way; only a
                    // footprint really covered by the disc is worth naming.
                    if (Penetration(_footprints[i]) > 0.05f)
                    {
                        SpawnerInspector.Log.LogWarning(
                            $"Obstacle footprint clipped away: {SpawnZoneObstacles.Name(_footprintOwners[i])} "
                                + $"from {_footprints[i].Count} point(s) "
                                + $"[{string.Join(", ", Points(_footprints[i]))}] "
                                + $"kept {_clipped.Count}, "
                                + $"disc of {Radius} m around {origin}"
                        );
                    }

                    continue;
                }

                Obstacles.Add(ToWorld(_clipped));
                ObstacleOwners.Add(_footprintOwners[i]);
                ObstacleCount++;
            }

            Mark("obstacles");
            SpawnZoneRegions.BeginTiming();

            // Both kinds of ground without a spawnable point split the disc into areas: the ones
            // an object blocks and the ones the terrain covers, whose middles the overlay marks
            // with a beam of their own.
            //
            // A centre is only offered when the game's own checks accept it: the footprints stay
            // an approximation of IsBlocked and FindFloor is not part of the geometry at all, so
            // a centre can look open and still be rejected in this very attempt. The attempt log
            // hands these coordinates out, so they must be ones the forcing prefix will take.
            //
            // When a check rejects a centre, the object responsible is painted and the areas are
            // counted again: ground no spawn can land on must not stay green, so an area is only
            // green when a spawn can land in it. The block check names the object its own ray
            // meets; the floor check names the collider its ray starts inside, which is the only
            // way that ray can find nothing below the point.
            int rejected = 0;
            int openAreas = 0;
            int noGroundAreas = 0;
            int sweeps = 0;

            for (int sweep = 0; ; sweep++)
            {
                sweeps = sweep + 1;

                // Count() appends to the lists, so every sweep starts from empty ones.
                BlockedCenters.Clear();
                NoGroundCenters.Clear();
                FreeCenters.Clear();

                BuildWalls();

                SpawnZoneRegions.Count(
                    origin,
                    radius,
                    Obstacles,
                    NoGround,
                    CreatureBurn,
                    _walls,
                    Ring,
                    Height,
                    SpawnZoneShelter.BodyHalfWidth,
                    BlockedCenters,
                    NoGroundCenters,
                    FreeCenters,
                    out noGroundAreas,
                    out openAreas
                );

                rejected = 0;
                _rejectedAreas.Clear();

                bool painted = false;

                // Painting only pays off when a recount follows it: the counts, the beams and the
                // note are read after the last sweep, so a sweep whose paint no other sweep would
                // see would leave them disagreeing with the fill. The last sweep therefore only
                // validates, and every rejection it reports is one nothing repaired.
                bool canPaint = sweep + 1 < MaxSweeps;

                for (int i = FreeCenters.Count - 1; i >= 0; i--)
                {
                    // The area is judged by several points spread over it, not by its middle alone:
                    // the middle is the cell farthest from the edges, which on a slope is the
                    // highest ground of the disc, so the terrain can stand above that one point
                    // while the rest of the area takes spawns. The first point the game accepts
                    // becomes the area's beam and the coordinate the log hands out, therefore it is
                    // validated as it is and logged with all its digits: rounding it to the one
                    // decimal the log used to print could move a sliver's point onto the blocked
                    // side and cost that area its beam. Staying inside the disc keeps it past
                    // ForcedSpawnPoints.For()'s distance filter as well.
                    Vector3 center = FreeCenters[i];
                    string reason = null;
                    Collider blocker = null;
                    bool floorFailed = false;
                    bool accepted = false;

                    if (SpawnZoneRegions.TryPoints(i, Height, MaxSamples, _samples) == 0)
                        _samples.Add(center);

                    for (int sample = 0; sample < _samples.Count; sample++)
                    {
                        Vector3 point = _samples[sample];
                        string failure = Failure(
                            zone,
                            new Vector3(point.x, origin.y, point.z),
                            origin,
                            radius,
                            onGroundOnly,
                            out Collider named,
                            out bool noFloor
                        );

                        if (failure == null)
                        {
                            FreeCenters[i] = point;
                            accepted = true;

                            break;
                        }

                        // The note names the middle, as the attempt line always did.
                        if (sample > 0)
                            continue;

                        reason = failure;
                        blocker = named;
                        floorFailed = noFloor;
                    }

                    if (accepted)
                        continue;

                    FreeCenters.RemoveAt(i);
                    rejected++;

                    // Prepended because the loop walks the list backwards, so the areas stay in the
                    // same order as the free ones; each is named by its middle, in the same
                    // "(x, z)" form as the listed coordinates.
                    _rejectedAreas.Insert(0, $"{ForcedSpawnPoints.Describe(center)} {reason}");

                    // The game's own rays are the authority on what takes the ground; when the
                    // overlap collection above missed that object, its outline is added here and
                    // the next sweep paints the area it covers with that object's kind.
                    bool repaired = canPaint && blocker != null && Paint(blocker, onGroundOnly);

                    // Nothing object-like can be blamed (or painted), so the ground the area itself
                    // covers is what the floor check rejects: painting that area keeps ground no
                    // spawn can land on out of the green. It takes every tested point failing, so a
                    // patch the terrain covers no longer hides the spawnable ground around it.
                    if (!repaired && canPaint && floorFailed && PaintArea(i))
                    {
                        _floorAreas.Add(
                            $"{ForcedSpawnPoints.Describe(center)} no floor under any point tested"
                        );

                        repaired = true;
                    }

                    if (repaired)
                        painted = true;
                }

                // Painting a footprint is the only thing that can change the areas, so this was
                // the last sweep when nothing was painted. The cap keeps a zone walled in by many
                // separate pieces from paying one grid pass per piece.
                if (!painted || sweep + 1 >= MaxSweeps)
                    break;
            }

            Mark("regions");

            // The counts are the grid's areas, one per beam: an area with a hole in it is several
            // outline loops, so counting the loops would overstate them. They are the areas that
            // really hold a point (or an object), so the HUD always agrees with the coordinates
            // the attempt log lists; the note names the free areas the overlay paints green that
            // are not one of them, with the check that rejected each. An area with no spawnable
            // point is never called an open area: open means the game accepts a spawn there.
            NoGroundCount = noGroundAreas;
            BlockedRegions = BlockedCenters.Count;
            FreeRegions = FreeCenters.Count;

            // The last sweep's grid, so the surfaces describe the counts and beams next to them.
            BlockedArea = SpawnZoneRegions.BlockedArea;
            NoGroundArea = SpawnZoneRegions.NoGroundArea;
            AcceptedArea = SpawnZoneRegions.AcceptedArea;
            BlockedChance = SpawnZoneRegions.BlockedChance;
            NoGroundChance = SpawnZoneRegions.NoGroundChance;
            AcceptedChance = SpawnZoneRegions.AcceptedChance;

            // The same grid, split by the creature's own burn: the areas a spawn can land on where
            // the fire would never touch the body, which is what the zone is judged by.
            ShelterRegions = SpawnZoneRegions.ShelteredAreas;
            ShelteredArea = SpawnZoneRegions.ShelteredArea;
            CreatureBurnArea = SpawnZoneRegions.CreatureBurnArea;
            ShelteredChance = SpawnZoneRegions.ShelteredChance;
            ShelterCenters.Clear();
            ShelterCenters.AddRange(SpawnZoneRegions.ShelteredCenters);
            ShelterOutlines.Clear();

            for (int i = 0; i < ShelterRegions; i++)
            {
                if (!SpawnZoneRegions.TryShelterOutline(i, _shelterLoops))
                    continue;

                LogShelterPocket(i, ShelterRegions, _shelterLoops);

                for (int k = 0; k < _shelterLoops.Count; k++)
                {
                    ShelterOutlines.Add(ToWorld(_shelterLoops[k]));
                }
            }

            Mark("shelter");

            _note.Clear();

            if (rejected > 0)
            {
                _note.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} of {1} free area(s) painted green without a spawnable point: {2}",
                        rejected,
                        openAreas,
                        string.Join("; ", _rejectedAreas.ToArray())
                    )
                );
            }

            if (_floorAreas.Count > 0)
            {
                _note.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} free area(s) painted no-ground, the floor check rejecting every "
                            + "point tested in them: {1}",
                        _floorAreas.Count,
                        string.Join("; ", _floorAreas.ToArray())
                    )
                );
            }

            UnspawnableNote = _note.Count == 0 ? null : string.Join("; ", _note.ToArray());

            SpawnZoneShelter.Report(
                ShelterRegions,
                FreeRegions,
                ShelteredArea,
                AcceptedArea,
                CreatureBurnArea,
                SpawnZoneRegions.NoRoomArea
            );

            LogStanding();

            if (watch != null)
            {
                string work = SpawnZoneRegions.Report();

                SpawnerInspector.Write(
                    SpawnerInspector.LogCapture,
                    $"Spawn zone capture: {watch.ElapsedMilliseconds} ms in {sweeps} sweep(s) "
                        + $"over a {Radius} m radius ({timings})"
                        + (
                            SpawnZoneRegions.Parts == null
                                ? ""
                                : $" [regions: {SpawnZoneRegions.Parts}]"
                        )
                        + (work == null ? "" : $" [work: {work}]")
                );
            }

            CapturedAt = Time.time;
        }

        // The blocked footprints the body has to keep its own half width clear of: those of the
        // colliders reaching into the creature's own height, read from the collider's world bounds
        // against the same plane the fires are fitted against. The block ray only reports that
        // something stands in the column, so it cannot tell a pole the body walks into from a roof
        // it passes under — and ground beside a roof is standing room, while ground beside a pole
        // is not.
        private static void BuildWalls()
        {
            _walls.Clear();

            float feet = Height;
            float head = Height + SpawnZoneShelter.BodyTop;

            for (int i = 0; i < Obstacles.Count && i < ObstacleOwners.Count; i++)
            {
                Collider owner = ObstacleOwners[i];

                if (owner == null)
                    continue;

                Bounds bounds = owner.bounds;

                if (bounds.max.y < feet || bounds.min.y > head)
                    continue;

                _walls.Add(Obstacles[i]);
            }
        }

        // The one spot a capture can be held against: where the player really stands. The region
        // grid says which kind of ground it is and the fires say whether a body there is inside one
        // of them, so a creature standing unburned on ground the summary counts as burned — or on
        // ground it never fitted as sheltered — is read back from the log instead of guessed at.
        // The feet are measured, not the plane: a structure raises the body above the ground the
        // overlay is drawn on, which is the whole point of asking.
        private static void LogStanding()
        {
            if (SpawnerInspector.Log == null)
                return;

            Player player = Player.m_localPlayer;

            if (player == null)
                return;

            Vector3 root = player.transform.position;
            float feet = TryPlayerBottom(out float bottom) ? bottom : root.y;
            float dx = root.x - Origin.x;
            float dz = root.z - Origin.z;

            SpawnerInspector.Write(
                SpawnerInspector.LogCapture,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Shelter here: you stand at ({0:F2}, {1:F2}), {2:F2} m from the spawner and "
                        + "{3:F2} m above its plane; the grid calls it {4}; {5}",
                    root.x,
                    root.z,
                    Mathf.Sqrt(dx * dx + dz * dz),
                    feet - Height,
                    SpawnZoneRegions.Spot(root.x, root.z),
                    SpawnZoneShelter.Spot(new Vector3(root.x, feet, root.z))
                )
            );
        }

        // How close to the nominal edge an outline point must sit to be called a point of it: the
        // grid is traced on cells, so a pocket stopped by that edge lands within a cell of it, and
        // nothing a piece makes sits that close by accident.
        private const float RimTolerance = 0.1f;

        // One line per sheltered pocket, so a drawing that is not the full circle the build leaves
        // says why: its surface and the box its outline spans, how far that box reaches, and how
        // many of its outline points stand on the edge the strip ends at. A pocket cut by a piece
        // has a straight edge and no point on that edge; the strip's own edge is curved and lies
        // on it.
        private static void LogShelterPocket(int index, int count, List<List<Vector2>> loops)
        {
            if (SpawnerInspector.Log == null || loops.Count == 0)
                return;

            float twiceArea = 0f;
            float minX = float.MaxValue;
            float maxX = float.MinValue;
            float minZ = float.MaxValue;
            float maxZ = float.MinValue;
            float farthest = 0f;
            int points = 0;
            int onRim = 0;

            // The drawing follows a pocket past the disc, so the edge it can be cut at is the
            // strip's, not the disc's own.
            float edge = Radius + SpawnZoneRegions.Beyond;

            for (int i = 0; i < loops.Count; i++)
            {
                List<Vector2> loop = loops[i];

                for (int k = 0; k < loop.Count; k++)
                {
                    Vector2 point = loop[k];
                    Vector2 next = loop[(k + 1) % loop.Count];

                    twiceArea += point.x * next.y - next.x * point.y;

                    minX = Mathf.Min(minX, point.x);
                    maxX = Mathf.Max(maxX, point.x);
                    minZ = Mathf.Min(minZ, point.y);
                    maxZ = Mathf.Max(maxZ, point.y);

                    float dx = point.x - Origin.x;
                    float dz = point.y - Origin.z;
                    float reach = Mathf.Sqrt(dx * dx + dz * dz);

                    farthest = Mathf.Max(farthest, reach);
                    points++;

                    if (Mathf.Abs(reach - edge) <= RimTolerance)
                        onRim++;
                }
            }

            // The drawing follows a pocket past the disc, so the edge it can be cut at is the
            // strip's, not the disc's own.
            SpawnerInspector.Write(
                SpawnerInspector.LogShelterPockets,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Shelter pocket {0} of {1}: {2:F2} m², box X {3:F2}..{4:F2}, Z {5:F2}..{6:F2} "
                        + "({7:F2} x {8:F2} m), farthest point {9:F2} m of the {10:F2} m disc + "
                        + "{11:F2} m strip, {12} of {13} outline point(s) on that edge",
                    index + 1,
                    count,
                    Mathf.Abs(twiceArea) * 0.5f,
                    minX,
                    maxX,
                    minZ,
                    maxZ,
                    maxX - minX,
                    maxZ - minZ,
                    farthest,
                    Radius,
                    SpawnZoneRegions.Beyond,
                    onRim,
                    points
                )
            );
        }

        // The reason the game would reject a spawn at this point, or null when it would take one:
        // the three checks the attempt line reports, in the order the game makes them.
        private static string Failure(
            ZoneSystem zone,
            Vector3 at,
            Vector3 origin,
            float radius,
            bool onGroundOnly,
            out Collider blocker,
            out bool floorFailed
        )
        {
            blocker = null;
            floorFailed = false;

            float dx = at.x - origin.x;
            float dz = at.z - origin.z;

            if (dx * dx + dz * dz > radius * radius)
                return "outside the disc";

            if (!zone.FindFloor(at, out _))
            {
                // FindFloor casts from one metre above the point and meets nothing when that cast
                // starts inside a collider, so something solid stands above the point. An object
                // spanning the cast (a rock or a piece the point is buried in) is painted like any
                // other footprint; when only the terrain is above it, the area itself is painted
                // no-ground below.
                Collider enclosing = SpawnZoneObstacles.Enclosing(at);

                floorFailed = true;
                blocker = enclosing;

                return enclosing == null
                    ? "no floor under the point"
                    : $"no floor under the point ({SpawnZoneObstacles.Name(enclosing)} "
                        + "stands in the column)";
            }

            if (onGroundOnly && zone.IsBlocked(at))
            {
                blocker = SpawnZoneObstacles.Blocker(at);

                return $"blocked by {SpawnZoneObstacles.Name(blocker)}";
            }

            return null;
        }

        // Paints a whole free area as no ground, from the cells the region grid gave it: every point
        // tested in the area failed the floor check, so the ground it covers can never hold a spawn
        // and must not stay green. The loops are the area's own cells, holes included, not a
        // rectangle around them.
        private static bool PaintArea(int areaIndex)
        {
            if (!SpawnZoneRegions.TryOutline(areaIndex, _areaOutline))
                return false;

            for (int i = 0; i < _areaOutline.Count; i++)
            {
                NoGround.Add(ToWorld(_areaOutline[i]));
            }

            return true;
        }

        // Paints the footprint of an object the game's own checks named, on the same flat plane as
        // every other outline, so the ground it covers is counted, tinted and beamed with its own
        // kind. A collider is only painted once per capture: the count is read again after each
        // sweep, and the same object can reject several centres.
        //
        // It joins the blocked footprints when the block check rejected the centre, which is the
        // case whenever m_onGroundOnly is set; otherwise objects do not block a spawn, and the
        // object is only in the way because the floor check's ray starts inside it, so its ground
        // is no ground.
        private static bool Paint(Collider collider, bool blocked)
        {
            if (collider == null || !_painted.Add(collider.GetInstanceID()))
                return false;

            var footprint = new List<Vector2>();

            if (!SpawnZoneObstacles.TryBuildFootprint(collider, footprint))
                return false;

            if (!ClipToDisc(footprint))
                return false;

            if (blocked)
            {
                Obstacles.Add(ToWorld(_clipped));
                ObstacleOwners.Add(collider);
                ObstacleCount++;
            }
            else
            {
                NoGround.Add(ToWorld(_clipped));
            }

            return true;
        }

        // The collider whose painted footprint covers this point, or null when no blocked area
        // does. The first match wins, in the same order the fill and the hover test the polygons.
        internal static Collider ObstacleOwnerAt(float x, float z)
        {
            for (int i = 0; i < Obstacles.Count && i < ObstacleOwners.Count; i++)
            {
                if (Contains(Obstacles[i], x, z))
                    return ObstacleOwners[i];
            }

            return null;
        }

        // Even-odd crossing test on the flat plane, like the one the region grid uses.
        private static bool Contains(Vector3[] polygon, float x, float z)
        {
            bool inside = false;

            for (int i = 0, previous = polygon.Length - 1; i < polygon.Length; previous = i++)
            {
                if (polygon[i].z > z == polygon[previous].z > z)
                    continue;

                float cross =
                    (polygon[previous].x - polygon[i].x)
                        * (z - polygon[i].z)
                        / (polygon[previous].z - polygon[i].z)
                    + polygon[i].x;

                inside = x < cross ? !inside : inside;
            }

            return inside;
        }

        // The disc itself, as a polygon on the flat plane; the same points clip the obstacles.
        private static void BuildRing()
        {
            float step = Mathf.PI * 2f / RingSegments;

            for (int i = 0; i < RingSegments; i++)
            {
                float angle = i * step;
                float x = Origin.x + Mathf.Cos(angle) * Radius;
                float z = Origin.z + Mathf.Sin(angle) * Radius;

                _disc.Add(new Vector2(x, z));
                Ring.Add(new Vector3(x, Height, z));
            }
        }

        // Sutherland-Hodgman against the disc polygon, which is convex and counter-clockwise in the
        // XZ plane. Without this an object straddling the edge would paint outside the zone.
        private static bool ClipToDisc(List<Vector2> subject)
        {
            _clipped.Clear();
            _clipped.AddRange(subject);

            for (int edge = 0; edge < _disc.Count && _clipped.Count > 0; edge++)
            {
                Vector2 a = _disc[edge];
                Vector2 b = _disc[(edge + 1) % _disc.Count];

                _buffer.Clear();

                for (int i = 0; i < _clipped.Count; i++)
                {
                    Vector2 current = _clipped[i];
                    Vector2 next = _clipped[(i + 1) % _clipped.Count];
                    float distance = Side(a, b, current);
                    float nextDistance = Side(a, b, next);

                    if (distance >= 0f)
                        _buffer.Add(current);

                    if ((distance >= 0f) != (nextDistance >= 0f))
                    {
                        float t = distance / (distance - nextDistance);
                        _buffer.Add(Vector2.Lerp(current, next, t));
                    }
                }

                _clipped.Clear();
                _clipped.AddRange(_buffer);
            }

            return _clipped.Count >= 3;
        }

        // How far the footprint's outline reaches inside the disc's edge, in metres: negative
        // when the outline stays outside the disc.
        private static float Penetration(List<Vector2> polygon)
        {
            float nearest = float.MaxValue;

            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[(i + 1) % polygon.Count];
                float dx = b.x - a.x;
                float dz = b.y - a.y;
                float length = dx * dx + dz * dz;

                float t =
                    length > 0f
                        ? Mathf.Clamp01(((Origin.x - a.x) * dx + (Origin.z - a.y) * dz) / length)
                        : 0f;

                float px = a.x + dx * t - Origin.x;
                float pz = a.y + dz * t - Origin.z;

                nearest = Mathf.Min(nearest, Mathf.Sqrt(px * px + pz * pz));
            }

            return Radius - nearest;
        }

        // A footprint's points as "(x, z)" text, for the log line of a footprint the clip lost.
        private static List<string> Points(List<Vector2> polygon)
        {
            var points = new List<string>(polygon.Count);

            for (int i = 0; i < polygon.Count; i++)
            {
                points.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "({0:0.###}, {1:0.###})",
                        polygon[i].x,
                        polygon[i].y
                    )
                );
            }

            return points;
        }

        private static Vector3[] ToWorld(List<Vector2> polygon)
        {
            var points = new Vector3[polygon.Count];

            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 point = polygon[i];
                points[i] = new Vector3(point.x, Height, point.y);
            }

            return points;
        }

        // Height of the flat plane, lifted just enough to stay out of the surface it describes.
        // The setting names where that height comes from, and every one of them is read at the
        // capture, so an edited value moves the drawing on the next attempt instead of needing a
        // restart:
        //
        // - Player, the default: the player's own lowest point, so the zone stays readable from
        //   where he stands even when the spawner is under a built floor or a roof. A dedicated
        //   server has no local player, and the solid under the spawner is used instead.
        // - Terrain: the ground under the spawner, read with GetGroundHeight, whose ray leaves
        //   from 6000 m up and runs on the terrain mask.
        // - Spawner: the spawner's own height, i.e. the point the disc is drawn around.
        // - Lowest / Highest structure: the lowest or the highest built piece standing in the
        //   spawner's own column, so the plane can sit on the floor of a construction or under
        //   its roof. No built piece falls back to the highest solid, the ground a bare spawner
        //   stands on.
        private static float FloorHeight(ZoneSystem zone, Vector3 origin)
        {
            // The setting is read on every capture, so an edited value moves the drawing on the
            // next attempt instead of needing a restart.
            float offset = GroundOffset + SpawnerInspector.OverlayOffsetY.Value;

            switch (SpawnerInspector.OverlayHeight.Value)
            {
                case HeightMode.Terrain:
                    return zone.GetGroundHeight(origin) + offset;

                case HeightMode.Spawner:
                    return origin.y + offset;

                case HeightMode.LowestStructure:
                    return (
                            TryStructureHeight(origin, false, out float lowest)
                                ? lowest
                                : zone.GetSolidHeight(origin)
                        ) + offset;

                case HeightMode.HighestStructure:
                    return (
                            TryStructureHeight(origin, true, out float highest)
                                ? highest
                                : zone.GetSolidHeight(origin)
                        ) + offset;

                default:
                    return (
                            TryPlayerBottom(out float bottom) ? bottom : zone.GetSolidHeight(origin)
                        ) + offset;
            }
        }

        // The lowest or the highest built piece standing in the spawner's own column, so the plane
        // can be put on the floor of a construction or under its roof. Every solid hit of one ray
        // down that column is read and only the ones a Piece is attached to count: the terrain and
        // the rocks are not structures, and neither is the spawner's own piece. The column is a
        // line through the spawner, so a floor that covers only part of the disc is not seen; a
        // query as wide as the disc would mix several storeys of different heights into one number.
        private static bool TryStructureHeight(Vector3 origin, bool highest, out float height)
        {
            height = 0f;

            int mask = SpawnZoneObstacles.BlockMask(ZoneSystem.instance);
            if (mask == 0)
                return false;

            RaycastHit[] hits = Physics.RaycastAll(
                new Vector3(origin.x, origin.y + StructureReach, origin.z),
                Vector3.down,
                StructureReach * 2f,
                mask,
                QueryTriggerInteraction.UseGlobal
            );

            bool found = false;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider collider = hits[i].collider;

                if (collider == null || collider.GetComponentInParent<Piece>() == null)
                    continue;

                // The spawner itself is a piece in the column, and it is what the drawing is
                // about rather than a storey to put it on.
                if (collider.GetComponentInParent<SpawnArea>() != null)
                    continue;

                float y = hits[i].point.y;

                height = found ? (highest ? Mathf.Max(height, y) : Mathf.Min(height, y)) : y;
                found = true;
            }

            return found;
        }

        // How far above and below the spawner the structure search looks: the same reach the
        // game's own GetSolidHeight reads, so both see the same column.
        private const float StructureReach = 1000f;

        // The lowest point of the player standing in the world, read from its collider's bounds so
        // a crouched or swimming player is followed; the root is the feet when no collider is
        // there. A dedicated server has no local player, and the spawner's floor is used instead.
        private static bool TryPlayerBottom(out float bottom)
        {
            bottom = 0f;

            Player player = Player.m_localPlayer;
            if (player == null)
                return false;

            Collider collider = player.m_collider;
            bottom = collider != null ? collider.bounds.min.y : player.transform.position.y;

            return true;
        }

        private static float Side(Vector2 a, Vector2 b, Vector2 point)
        {
            return (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);
        }
    }
}

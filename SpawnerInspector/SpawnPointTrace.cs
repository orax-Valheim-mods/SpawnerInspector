using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SpawnerInspector
{
    // The points tried by the last FindSpawnPoint call. FindFloor is only reached from inside
    // FindSpawnPoint's retry loop, so patching it records every attempt without re-running the
    // random sampling.
    internal static class SpawnPointTrace
    {
        internal enum PointState
        {
            NoGround,
            OnGround,
            Blocked,
            Accepted,
        }

        internal struct Point
        {
            internal Vector3 Position;
            internal PointState State;
            internal bool HasGround;
            internal float GroundHeight;

            // Markers snap to the ground column, otherwise they all float at the spawner's
            // height instead of following the terrain.
            internal Vector3 DrawPosition =>
                HasGround ? new Vector3(Position.x, GroundHeight + 0.2f, Position.z) : Position;
        }

        internal static readonly List<Point> Points = new List<Point>();

        private static readonly List<Point> _pending = new List<Point>();

        internal static Vector3 Origin;
        internal static float CapturedAt = -1f;

        // The spawner whose points are described here, as SpawnCounter keys its tallies: keeping
        // the spawner with the trace lets the line print the tally of the spawner it describes,
        // rather than one shared by every spawner. It outlives the trace so the line keeps naming
        // the right tally while it stays drawn.
        internal static SpawnArea Spawner;

        // Why the last attempt could not spawn. SpawnOne refuses a spawn before FindSpawnPoint is
        // ever called when the creature limits are reached, so without this the line would never
        // say why nothing spawned. Null while the last attempt spawned or while none has run.
        internal static string Failure;

        // Whether the last attempt reached FindSpawnPoint, i.e. whether Points are its own. A
        // SpawnOne that fails an early check samples nothing, and the points still held then
        // belong to an earlier attempt of another spawner.
        internal static bool Sampled;

        private static bool _tracing;

        // The last recorded call, while it is still worth drawing.
        // A refused attempt is worth drawing even when it tried no point, so the line says why
        // the spawner is not spawning instead of going blank. Only the spawner holding the focus
        // is drawn: another spawner can be nearer to the player than the one that traced these
        // points, and its picture must not stay up under that one.
        internal static bool TryGetRecent(float lifetime, out List<Point> points, out float age)
        {
            points = Points;
            age = Time.time - CapturedAt;

            return CapturedAt >= 0f
                && (points.Count > 0 || Failure != null)
                && age <= lifetime
                && SpawnerFocus.Shows(Spawner);
        }

        // Called by the SpawnOne prefix, before the attempt's own checks run: the previous
        // attempt's reason is stale, and whether this one samples is not known yet.
        internal static void BeginAttempt()
        {
            Failure = null;
            Sampled = false;
        }

        // The reason SpawnOne refused the spawn, kept for the header line. Without the sampling
        // this attempt never did, the points still held are another spawner's: the line describes
        // this attempt, which tried none, so they are dropped with the old capture time.
        internal static void RecordFailure(SpawnArea spawner, string reason)
        {
            Failure = reason;

            if (Sampled)
                return;

            Points.Clear();
            Spawner = spawner;
            CapturedAt = Time.time;
        }

        internal static void BeginFind(Vector3 origin, SpawnArea spawner)
        {
            _tracing = true;
            Sampled = true;
            Origin = origin;
            Spawner = spawner;
            _pending.Clear();
        }

        internal static void AddAttempt(Vector3 position)
        {
            if (!_tracing)
            {
                return;
            }

            _pending.Add(new Point { Position = position, State = PointState.NoGround });
        }

        internal static void SetGroundResult(bool found)
        {
            if (!_tracing || !found || _pending.Count == 0)
            {
                return;
            }

            int last = _pending.Count - 1;
            Point point = _pending[last];
            point.State = PointState.OnGround;

            if (Heightmap.GetHeight(point.Position, out float height))
            {
                point.HasGround = true;
                point.GroundHeight = height;
            }

            _pending[last] = point;
        }

        internal static void SetBlocked(bool blocked)
        {
            if (!_tracing || !blocked || _pending.Count == 0)
            {
                return;
            }

            int last = _pending.Count - 1;
            Point point = _pending[last];
            point.State = PointState.Blocked;
            _pending[last] = point;
        }

        // The tallies the failure log and the header line both print, computed in one place so
        // the two can never disagree.
        internal struct Counts
        {
            internal int Tried;
            internal int NoGround;
            internal int Blocked;
            internal int Grounded;
            internal int AcceptedIndex;
        }

        internal static Counts Count(List<Point> points)
        {
            var counts = new Counts { Tried = points.Count };

            for (int i = 0; i < points.Count; i++)
            {
                switch (points[i].State)
                {
                    case PointState.NoGround:
                        counts.NoGround++;
                        break;
                    case PointState.Blocked:
                        counts.Blocked++;
                        break;
                    case PointState.Accepted:
                        counts.AcceptedIndex = i + 1;
                        counts.Grounded++;
                        break;
                    default:
                        counts.Grounded++;
                        break;
                }
            }

            return counts;
        }

        // One-line summary of the last finished call, for the failure log: it tells apart the
        // points that found no floor from the ones an object blocked, which are two different
        // reasons for the spawner to have nothing to spawn on.
        internal static string Describe()
        {
            Counts counts = Count(Points);

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} tried, {1} no ground, {2} blocked",
                counts.Tried,
                counts.NoGround,
                counts.Blocked
            );
        }

        // Every tried point with its coordinate and the check it reached, on one line for the
        // attempt log; the coordinates use the same "(x, z)" form as the open areas. The two
        // Log switches drop their kind of point from this line only: the counts in the failure
        // message stay complete, so the reason a spawn failed is never hidden.
        internal static string DescribePoints()
        {
            var parts = new List<string>();

            for (int i = 0; i < Points.Count; i++)
            {
                PointState state = Points[i].State;

                if (state == PointState.Blocked && !SpawnerInspector.LogBlockedPoints.Value)
                    continue;

                if (state == PointState.Accepted && !SpawnerInspector.LogAcceptedPoint.Value)
                    continue;

                parts.Add($"{ForcedSpawnPoints.Describe(Points[i].Position)} {StateText(state)}");
            }

            if (parts.Count == 0)
            {
                // "none" would claim no point was tried when the switches only hid them.
                return Points.Count == 0 ? "none" : "none logged";
            }

            return string.Join(", ", parts);
        }

        // The point FindSpawnPoint handed back, for the success line: SpawnOne does not expose
        // it, and the trace marks that very candidate as accepted. Null only when the trace
        // holds no accepted point, which a successful spawn always has.
        internal static string DescribeAccepted()
        {
            for (int i = Points.Count - 1; i >= 0; i--)
            {
                if (Points[i].State == PointState.Accepted)
                {
                    return ForcedSpawnPoints.Describe(Points[i].Position);
                }
            }

            return "unknown";
        }

        internal static string StateText(PointState state)
        {
            switch (state)
            {
                case PointState.Accepted:
                    return "accepted";
                case PointState.OnGround:
                    return "ground ok";
                case PointState.Blocked:
                    return "blocked";
                default:
                    return "no ground";
            }
        }

        internal static void EndFind(bool success)
        {
            if (!_tracing)
            {
                return;
            }

            _tracing = false;

            // Only the calls the mod traced are tallied, the same ones the line describes, and
            // before the accepted point is marked so a success counts once. The tally is the
            // spawner's own object, the one BeginFind kept with this trace.
            SpawnCounter.Record(Spawner, success);

            // FindSpawnPoint accepts the last sampled point, so on success that one is the
            // point the creature was spawned at.
            if (success && _pending.Count > 0)
            {
                int last = _pending.Count - 1;
                Point point = _pending[last];
                point.State = PointState.Accepted;
                _pending[last] = point;
            }

            Points.Clear();
            Points.AddRange(_pending);
            _pending.Clear();
            CapturedAt = Time.time;
        }
    }
}

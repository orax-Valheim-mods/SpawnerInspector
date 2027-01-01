using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SpawnerInspector
{
    // Names what the cursor points at: the spawner's own settings when it is over one, the burn
    // circles of the object its ray stops at when that object carries a fire, otherwise what the
    // zone map paints under it. The overlay is made of exact polygons on the map's flat plane, so
    // the cursor's ray meets that plane at a point the same point-in-polygon tests can classify:
    // nothing is sampled again, and the answer matches the fill exactly.
    internal static class SpawnZoneHover
    {
        internal enum Kind
        {
            None,
            Open,
            Blocked,
            NoGround,
            Burn,
            CreatureBurn,
            Sheltered,
        }

        // The beams are drawn a few pixels wide, so the cursor has to come this close to one.
        private const float BeamPickRadius = 8f;

        // The last free area the block ray contradicted that was written to the log, so resting
        // the cursor on the spot logs its answer once instead of on every repaint.
        private static string _loggedFreeArea;

        // What the last logged hover answer named, without the pointed-at coordinates: the cursor
        // crosses an area pixel by pixel, so only a change of answer (another area, beam or
        // spawner) writes a line. Null once the cursor points at nothing, so pointing at the same
        // spot again writes it again.
        private static string _loggedHover;

        // The burn volumes the object under the cursor carries, refilled by every answer.
        private static readonly List<SpawnZoneBurn.Volume> _volumes =
            new List<SpawnZoneBurn.Volume>();

        // How far the cursor's ray looks for a spawner, and how far from a spawner without a
        // collider it may pass and still count as pointing at it.
        private const float SpawnerPickDistance = 200f;
        private const float SpawnerPickRadius = 1f;

        // The text naming what the cursor points at, or null when it is over nothing: a spawner's
        // own settings first, then the burn circles of the object the ray stops at, then the area
        // the overlay paints, always ending with the world coordinates it points at. A spawner is
        // named with or without a captured zone, since its settings are read from the component;
        // the areas and the burn circles only exist while one is captured, so `zoneVisible`
        // decides whether they are tested at all. The label itself is drawn at a fixed screen
        // spot by SpawnZoneHud.
        internal static string Describe(Camera cam, bool zoneVisible)
        {
            string label = Find(cam, zoneVisible, out string key);

            LogHover(label, key);

            return label;
        }

        // The label disappears with the cursor and a screen is not something the log has, so the
        // answer the cursor lands on is written once, as it was drawn, for the times it has to be
        // read back afterwards.
        private static void LogHover(string label, string key)
        {
            if (key == _loggedHover)
                return;

            _loggedHover = key;

            if (label == null)
                return;

            // A spawner's label is several lines; one log line stays readable and still says
            // everything the label said.
            SpawnerInspector.Write(
                SpawnerInspector.LogHover,
                $"Hover: {label.Replace("\n", " | ")}"
            );
        }

        private static string Find(Camera cam, bool zoneVisible, out string key)
        {
            key = null;
            Vector3 mouse = Input.mousePosition;

            SpawnArea spawner = SpawnerAt(cam, mouse, out Vector3 aimed, out Collider pointed);
            if (spawner != null)
            {
                // The spawner's name is the answer: its timer advances every second and would
                // otherwise write the same settings out again and again.
                key = "spawner " + spawner.gameObject.name;

                return SpawnerInfo.Describe(spawner, Format(aimed));
            }

            if (!zoneVisible)
                return null;

            // The object the ray stopped at is under the cursor the way a spawner is, so it is
            // named before the beam and the fill behind it: the circles its fire paints are read
            // off the very volume they were painted from. A piece carrying no collected volume
            // answers nothing and the ground under it is named as before.
            string burn = BurnAt(pointed);

            if (burn != null)
            {
                key = "burn " + burn;

                return burn + " " + Format(aimed);
            }

            Kind beam = BeamAt(
                cam,
                new Vector2(mouse.x, Screen.height - mouse.y),
                out Vector3 foot
            );

            // A beam is aimed at deliberately, so it wins over the fill it stands in. The beam
            // marks the cell of the area farthest from its edges, not its centroid, so the text
            // only claims what is true of every beam: it belongs to the named area.
            if (beam != Kind.None)
            {
                string answer = DescribeBeam(beam, foot);
                key = "beam " + answer;

                return answer + " (beam of this area) " + Format(foot);
            }

            Kind kind = KindAt(cam, mouse, out Vector3 point);

            if (kind == Kind.None)
                return null;

            string text = Describe(kind, point);
            key = "area " + text;

            return text + " " + Format(point);
        }

        // A spawner is a world object, so the cursor's ray finds it directly. The zone spawners are
        // invisible placeholders with no collider to hit, so the spawner whose zone is painted is
        // also accepted when the ray passes within a metre of it: pointing at the middle of the
        // zone is pointing at the spawner. `aimed` is what the label's coordinates are taken from:
        // where the ray stops for the first case, the spawner itself for the metre-wide fallback,
        // which is that close to it anyway. `pointed` is the collider the ray stopped at, or null
        // when it hit nothing, which is what the object's own answer below is read from.
        private static SpawnArea SpawnerAt(
            Camera cam,
            Vector3 mouse,
            out Vector3 aimed,
            out Collider pointed
        )
        {
            aimed = Vector3.zero;
            pointed = null;
            Ray ray = cam.ScreenPointToRay(mouse);

            if (Physics.Raycast(ray, out RaycastHit hit, SpawnerPickDistance))
            {
                pointed = hit.collider;
                aimed = hit.point;

                SpawnArea hitArea = hit.collider.GetComponentInParent<SpawnArea>();

                // A type switched off is not named either: the cursor falls through to whatever
                // the overlay paints under it, if the zone of another spawner covers that spot.
                if (hitArea != null && SpawnerTypes.Applies(hitArea))
                {
                    return hitArea;
                }
            }

            SpawnArea captured = SpawnZoneMap.Spawner;
            if (captured == null || !SpawnerTypes.Applies(captured))
                return null;

            Vector3 offset = captured.transform.position - ray.origin;
            float along = Vector3.Dot(offset, ray.direction);

            // The same reach as the raycast above, so a spawner across the map does not answer.
            if (along <= 0f || along > SpawnerPickDistance)
                return null;

            if (Vector3.Cross(ray.direction, offset).magnitude > SpawnerPickRadius)
                return null;

            aimed = captured.transform.position;

            return captured;
        }

        // The burn circles the overlay paints from the object the cursor's ray stopped at, named
        // with the numbers they are painted from: the fire's own reach on the zone's plane, then
        // the wider one a whole creature body is burned over. Both are read whatever the switches
        // say, so the label also says which setting paints each of them. A piece carrying no
        // collected volume answers nothing, and the cursor falls through to the ground under it.
        private static string BurnAt(Collider pointed)
        {
            if (pointed == null)
                return null;

            SpawnZoneBurn.VolumesOn(pointed.transform, _volumes);

            if (_volumes.Count == 0)
                return null;

            string creature = SpawnZoneShelter.Name;
            var lines = new List<string>(_volumes.Count * 2 + 1);

            lines.Add("Burn area of " + SpawnZoneObstacles.Name(pointed));

            for (int i = 0; i < _volumes.Count; i++)
            {
                SpawnZoneBurn.Volume volume = _volumes[i];
                float ground = SpawnZoneBurn.Ground(
                    volume.Center,
                    volume.Radius,
                    SpawnZoneMap.Height
                );

                lines.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        ground > 0f
                            ? "'Show burn areas': {0} r {1:F2} m reaches {2:F2} m on the ground"
                            : "'Show burn areas': {0} r {1:F2} m does not reach the ground",
                        volume.Kind,
                        volume.Radius,
                        ground
                    )
                );

                lines.Add(
                    creature == null
                        ? "'Show creature burn areas': no creature body was read"
                        : string.Format(
                            CultureInfo.InvariantCulture,
                            "'Show creature burn areas': r {0:F2} m for a {1}",
                            SpawnZoneShelter.CreatureReach(volume),
                            creature
                        )
                );
            }

            return string.Join("\n", lines.ToArray());
        }

        // One "(x, y, z)" triple in invariant culture, the shape the forced-points setting also
        // accepts, printed with all its digits so a copied coordinate is the pointed-at one.
        private static string Format(Vector3 point)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "({0:G9}, {1:G9}, {2:G9})",
                point.x,
                point.y,
                point.z
            );
        }

        private static Kind KindAt(Camera cam, Vector3 mouse, out Vector3 point)
        {
            point = Vector3.zero;
            Ray ray = cam.ScreenPointToRay(mouse);

            if (Mathf.Abs(ray.direction.y) < 1e-4f)
                return Kind.None;

            float distance = (SpawnZoneMap.Height - ray.origin.y) / ray.direction.y;
            if (distance <= 0f)
                return Kind.None;

            point = ray.origin + ray.direction * distance;

            float x = point.x;
            float z = point.z;

            // The sheltered layer is the one fill drawn past the disc (the strip a pocket is
            // followed through), so ground outside the ring is named too when it is sheltered.
            // It is decided here because the ring test below would turn that ground away first.
            bool sheltered =
                SpawnerInspector.ShowShelterAreas.Value
                && SpawnZoneMap.ShelterOutlines.Count > 0
                && Contains(SpawnZoneMap.ShelterOutlines, x, z);

            if (!sheltered && !Contains(SpawnZoneMap.Ring, x, z))
                return Kind.None;

            // Same priority as the fill: a footprint wins over the terrain, which wins over the
            // open ground. A kind that is switched off leaves its ground unpainted, so it names
            // nothing either, just as it paints nothing.
            if (Contains(SpawnZoneMap.Obstacles, x, z))
                return SpawnerInspector.ShowBlockedAreas.Value ? Kind.Blocked : Kind.None;

            if (Contains(SpawnZoneMap.NoGround, x, z))
                return SpawnerInspector.ShowNoGroundAreas.Value ? Kind.NoGround : Kind.None;

            // A fire does not block the spawn, so its ground is named only while its tint is
            // painted over the green.
            if (Contains(SpawnZoneMap.Burn, x, z))
                return SpawnerInspector.ShowBurnAreas.Value ? Kind.Burn : Kind.None;

            // The ground the fires reach with the creature's own body in them: the wider circle
            // added on top of the flame's own, so it is named only where the flame's reach is not
            // already the answer.
            if (Contains(SpawnZoneMap.CreatureBurn, x, z))
            {
                if (SpawnerInspector.ShowCreatureBurnAreas.Value)
                    return Kind.CreatureBurn;

                // The ground is only cut out of the fill by the creature layer itself; while the
                // sheltered layer is the one painted, this ground is left unpainted and named
                // nothing, and otherwise it is still open ground under the green.
                if (SpawnerInspector.ShowShelterAreas.Value)
                    return Kind.None;
            }

            // The sheltered layer paints only the open areas no fire reaches a body on, and the
            // green under them: a spot that layer leaves out is one a body there would burn on,
            // so it names nothing instead of promising a spot the spawn would be burned at.
            if (sheltered)
                return Kind.Sheltered;

            return SpawnerInspector.ShowOpenAreas.Value ? Kind.Open : Kind.None;
        }

        private static Kind BeamAt(Camera cam, Vector2 mouse, out Vector3 foot)
        {
            Kind picked = Kind.None;
            foot = Vector3.zero;
            float best = BeamPickRadius;

            TryBeam(
                cam,
                SpawnZoneMap.FreeCenters,
                Kind.Open,
                SpawnerInspector.ShowOpenBeams.Value,
                mouse,
                ref picked,
                ref foot,
                ref best
            );
            TryBeam(
                cam,
                SpawnZoneMap.BlockedCenters,
                Kind.Blocked,
                SpawnerInspector.ShowBlockedBeams.Value,
                mouse,
                ref picked,
                ref foot,
                ref best
            );
            TryBeam(
                cam,
                SpawnZoneMap.NoGroundCenters,
                Kind.NoGround,
                SpawnerInspector.ShowNoGroundBeams.Value,
                mouse,
                ref picked,
                ref foot,
                ref best
            );
            TryBeam(
                cam,
                SpawnZoneMap.ShelterCenters,
                Kind.Sheltered,
                SpawnerInspector.ShowShelterBeams.Value,
                mouse,
                ref picked,
                ref foot,
                ref best
            );

            return picked;
        }

        // A beam switched off is not drawn, so it cannot be hovered; the nearest one inside the
        // pick radius wins, which keeps two beams standing close together apart.
        private static void TryBeam(
            Camera cam,
            List<Vector3> centers,
            Kind kind,
            bool visible,
            Vector2 mouse,
            ref Kind picked,
            ref Vector3 foot,
            ref float best
        )
        {
            if (!visible)
                return;

            for (int i = 0; i < centers.Count; i++)
            {
                Vector3 bottom = centers[i];

                if (
                    !HudPainter.TryProject(cam, bottom, out Vector2 from)
                    || !HudPainter.TryProject(
                        cam,
                        bottom + Vector3.up * SpawnZoneHud.BeamHeight,
                        out Vector2 to
                    )
                )
                {
                    continue;
                }

                float distance = SegmentDistance(mouse, from, to);
                if (distance > best)
                    continue;

                best = distance;
                picked = kind;
                foot = bottom;
            }
        }

        private static float SegmentDistance(Vector2 point, Vector2 from, Vector2 to)
        {
            Vector2 segment = to - from;
            float lengthSquared = segment.sqrMagnitude;
            float t =
                lengthSquared > 0f
                    ? Mathf.Clamp01(Vector2.Dot(point - from, segment) / lengthSquared)
                    : 0f;

            return Vector2.Distance(point, from + segment * t);
        }

        // Only an area whose point the game accepted gets a beam, so hovering one names an open
        // area; the green fill alone is the map's free ground, which an attempt can still reject.
        private static string DescribeBeam(Kind kind, Vector3 foot)
        {
            return kind == Kind.Open
                ? "Open area: a spawn can land here" + Shelter()
                : Describe(kind, foot);
        }

        // The ground the fill leaves green is the ground no fire reaches the creature a spawner
        // brings in on, so that answer is part of the open area's own name while its layer is
        // shown and a body could be read.
        private static string Shelter()
        {
            string name = SpawnZoneShelter.Name;

            return name == null || !SpawnerInspector.ShowCreatureBurnAreas.Value
                ? ""
                : $", and no fire reaches a {name} standing here";
        }

        private static string Describe(Kind kind, Vector3 point)
        {
            switch (kind)
            {
                case Kind.Open:
                    return FreeArea(point);
                case Kind.Blocked:
                    return BlockedArea(point);
                case Kind.NoGround:
                    return "No-ground area: the terrain is above the floor check";
                case Kind.Burn:
                    return "Burn area: a lit fire would burn a creature here";
                case Kind.CreatureBurn:
                    string name = SpawnZoneShelter.Name;

                    return name == null
                        ? "Creature burn area: a lit fire would burn the creature body here"
                        : $"Creature burn area: a lit fire would burn a {name} standing here";
                case Kind.Sheltered:
                    return ShelteredArea(point);
                default:
                    return null;
            }
        }

        // The object that blocks the spawn at this point: the one the game's own block ray meets,
        // which is the authority on what takes the ground; when the painted footprint is wider
        // than the object (a concave mesh is drawn as its hull), the ray can pass beside it, so the
        // collider the footprint was painted from names the area instead.
        private static string BlockedArea(Vector3 point)
        {
            Collider blocker =
                SpawnZoneObstacles.Blocker(point) ?? SpawnZoneMap.ObstacleOwnerAt(point.x, point.z);

            return blocker == null
                ? "Blocked area: an object blocks the spawn"
                : "Blocked area: blocked by " + SpawnZoneObstacles.Name(blocker);
        }

        // A free area the overlay paints green, checked against the game's own block ray at the
        // pointed-at point. That ray is the authority on what stands in the column, so when it
        // meets an object, the footprint of that object was never collected and the ground is
        // green by mistake; naming the object is what a missing footprint has to be found from.
        private static string FreeArea(Vector3 point)
        {
            // The grid's own words for why this cell is not sheltered ride along, so a green
            // spot names the test it failed; a cell the sheltered layer would paint (shown as
            // green only when that layer is off) has nothing to append.
            string verdict = SpawnZoneRegions.Spot(point.x, point.z);
            string why = verdict.StartsWith("sheltered") ? "" : ", not sheltered: " + verdict;

            return Ground("Free area: the map found nothing blocking here" + why, Shelter(), point);
        }

        // The same ground with the shelter said out loud, which is what the layer painted over it
        // is there to promise: a spawn lands on this spot, the fires leave a whole creature
        // standing on it alone and its body fits between the pieces standing at its own height.
        // The block ray is run all the same, because sheltered ground is spawnable ground and
        // that ray is the authority on what stands in its column.
        // The answer is two lines: the label does not wrap, and the second one names the setting
        // the creature came from, so another body there is looked up instead of guessed.
        private static string ShelteredArea(Vector3 point)
        {
            string name = SpawnZoneShelter.Name;

            string head =
                name == null
                    ? "Sheltered area: a spawn can land here, out of every fire's reach and with "
                        + "room for a body"
                    : $"Sheltered area: a spawn can land here, no fire reaches a {name} standing "
                        + "here and its body fits between the pieces\n"
                        + "The creature does not burn in this zone; it comes from the "
                        + "'Shelter creature prefab' setting";

            return Ground(head, "", point);
        }

        // What stands in the column of this ground: `head` is the kind's own answer, `tail` is
        // added to it when the ray meets nothing, and the ray's own finding replaces the end of
        // it when it does. The label keeps a short parenthesised branch; the measurement behind
        // it goes to the log, where it is read without the label's width getting in the way.
        private static string Ground(string head, string tail, Vector3 point)
        {
            Collider blocker = SpawnZoneObstacles.Blocker(point);

            if (blocker == null)
                return head + tail;

            string name = SpawnZoneObstacles.Name(blocker);
            string branch = SpawnZoneObstacles.Missing(blocker, point, out string detail);
            string seen = $"{name} ({detail})";

            if (seen != _loggedFreeArea)
            {
                _loggedFreeArea = seen;

                SpawnerInspector.Write(
                    SpawnerInspector.LogHover,
                    $"Free area named by the block ray: {seen} at {Format(point)}"
                );
            }

            return head + ", but the game's block ray meets " + name + " (" + branch + ")";
        }

        private static bool Contains(List<Vector3[]> polygons, float x, float z)
        {
            for (int i = 0; i < polygons.Count; i++)
            {
                if (Contains(polygons[i], x, z))
                    return true;
            }

            return false;
        }

        private static bool Contains(List<Vector3> polygon, float x, float z)
        {
            bool inside = false;

            for (int i = 0, previous = polygon.Count - 1; i < polygon.Count; previous = i++)
            {
                inside = Flip(polygon[i], polygon[previous], x, z, inside);
            }

            return inside;
        }

        // Even-odd crossing test on the flat plane, like the one the region grid uses.
        private static bool Contains(Vector3[] polygon, float x, float z)
        {
            bool inside = false;

            for (int i = 0, previous = polygon.Length - 1; i < polygon.Length; previous = i++)
            {
                inside = Flip(polygon[i], polygon[previous], x, z, inside);
            }

            return inside;
        }

        private static bool Flip(Vector3 a, Vector3 b, float x, float z, bool inside)
        {
            if (a.z > z == b.z > z)
                return inside;

            float cross = (b.x - a.x) * (z - a.z) / (b.z - a.z) + a.x;

            return x < cross ? !inside : inside;
        }
    }
}

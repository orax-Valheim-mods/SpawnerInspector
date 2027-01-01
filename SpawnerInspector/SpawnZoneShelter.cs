using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SpawnerInspector
{
    // The ground where a creature a spawner brings in would be inside a fire: the configured
    // creature's collider is put on the zone's plane and checked against every burning volume the
    // game has. A fire burns the ground over a circle the size of its own reach; it burns a
    // creature over a wider one, because the body has a radius of its own and its height carries it
    // into a flame hanging above the plane. That width is counted once, inside the flame's own:
    // the sphere touches the body the moment the creature's own axis steps into flame + body, so
    // that one circle is already the ground a whole creature standing on it burns on. Widening it
    // by the body a second time would measure the creature twice and burn every spot a body fits
    // in between two fires.
    //
    // Which volumes burn is SpawnZoneBurn's answer: the EffectArea volumes flagged Burning and the
    // Fire.Dot spheres, collected in 3D. (valheim-esp draws those same EffectAreas as spheres of
    // EffectArea.GetRadius() * lossyScale.x; the size here comes from the collider's own geometry,
    // so a switched-off flame is measured too.)
    //
    // The creature's volume is its prefab's root colliders, which is what Character.m_collider
    // points at and what the game's overlap queries find, so the body is not a box drawn around
    // the model but the collider the game itself hits. The prefab is read once per name, so an
    // edited setting applies on the next capture without a restart.
    internal static class SpawnZoneShelter
    {
        // The creature fitted against the fires, with the volume read from its prefab: a body a
        // little wider than a point and a little taller than the plane it stands on.
        private sealed class Body
        {
            internal string Name;
            internal float Radius;
            internal float Bottom;
            internal float Top;

            // The part of the body a flame's centre is measured against: the axis a capsule or a
            // sphere is swept along, which stops short of both ends of the body, and a box's own
            // height, whose face is the part a flame meets.
            internal float AxisLow;
            internal float AxisHigh;

            internal string Parts;
        }

        private static readonly List<string> _named = new List<string>();

        private static Body _body;
        private static string _bodyName;
        private static string _failedName;
        private static int _outOfReach;

        // Whether the last capture had a creature to fit the fires against: when it did not, the
        // summary says so instead of calling every open area sheltered.
        internal static bool Known { get; private set; }

        // The creature the last capture fitted the fires against, so the hover can say which body a
        // spot would burn; null when the setting names no prefab the game knows.
        internal static string Name => _body != null ? _body.Name : null;

        // Half the width of that body, in metres, for the walk the strip is followed over: a
        // creature crosses a gap only when the gap fits it. Zero when the body is unknown.
        internal static float BodyHalfWidth => _body != null ? _body.Radius : 0f;

        // How high that body reaches above the plane it stands on: a piece whose collider stays
        // below it is ground to stand beside rather than a wall to keep clear of. Zero when the
        // body is unknown.
        internal static float BodyTop => _body != null ? _body.Top : 0f;

        // One polygon per fire that can reach a body standing on the plane, in world XZ like the
        // fires' own footprints. Logs what it fitted, so a drawing without a circle says whether
        // no fire reaches the zone or the creature itself could not be read.
        internal static void Collect(float height, List<List<Vector2>> polygons)
        {
            polygons.Clear();
            _named.Clear();

            Body body = BodyFor(SpawnerInspector.ShelterCreaturePrefab.Value);

            Known = body != null;
            _outOfReach = 0;

            if (body == null)
                return;

            int burning = SpawnZoneBurn.BurningVolumes.Count;
            int reached = 0;

            for (int i = 0; i < burning; i++)
            {
                SpawnZoneBurn.Volume volume = SpawnZoneBurn.BurningVolumes[i];
                float reach = Reach(body, volume, height);

                if (reach <= 0f)
                    continue;

                reached++;
                polygons.Add(SpawnZoneBurn.Circle(volume.Center, reach));
                _named.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} r {1:F2} m at {2}, {3:F2} m up -> r {4:F2} m on the ground",
                        volume.Kind,
                        volume.Radius,
                        ForcedSpawnPoints.Describe(volume.Center),
                        volume.Center.y - height,
                        reach
                    )
                );
            }

            _outOfReach = burning - reached;
        }

        // Whether this fire burns a body standing on the plane, and over how much ground: the
        // creature's collider is the volume the game calls the trigger back from, and a capsule is
        // its axis with the body's own radius swept around it, so the flame's sphere touches the
        // body as soon as its centre comes within flame + body of that axis. The axis a creature
        // stands on is therefore caught out to sqrt((flame + body)² - gap²), `gap` being how far
        // the flame's own centre sits above or below the part of the axis it can still meet: a
        // flame too high to burn the ground still burns a creature standing under it, and one
        // hanging clear above the creature's head burns nothing at all. Measuring the gap from the
        // flame's centre and not from its surface is what keeps those two answers apart, and the
        // body's radius is added once, inside the root — the flame has to clear the body's whole
        // width to miss it.
        private static float Reach(Body body, SpawnZoneBurn.Volume volume, float height)
        {
            float low = height + body.AxisLow;
            float high = height + body.AxisHigh;
            float center = volume.Center.y;
            float gap;

            if (center < low)
                gap = low - center;
            else if (center > high)
                gap = center - high;
            else
                gap = 0f;

            float reach = volume.Radius + body.Radius;

            if (gap >= reach)
                return 0f;

            return Mathf.Sqrt(reach * reach - gap * gap);
        }

        // How far this volume burns the creature's body over, measured on the zone's plane: the
        // radius the creature burn circles are painted from, or zero when no body was read.
        internal static float CreatureReach(SpawnZoneBurn.Volume volume)
        {
            return _body == null ? 0f : Reach(_body, volume, SpawnZoneMap.Height);
        }

        // What the last capture's fires do to a body standing on one spot, measured at the spot's
        // own height: the zone's plane is the ground the overlay draws on, so a creature standing
        // on a floor above it has to be checked where it really stands. The fire with the least
        // room to spare is named, so a spot out of every reach says how much room is left instead
        // of saying nothing.
        internal static string Spot(Vector3 point)
        {
            Body body = _body;

            if (body == null)
                return "no creature body could be read to fit the fires against";

            if (SpawnZoneBurn.BurningVolumes.Count == 0)
                return "no burning volume was collected";

            float nearestMargin = Margin(
                point,
                out int nearest,
                out float nearestFlat,
                out float nearestReach
            );

            SpawnZoneBurn.Volume nearestVolume = SpawnZoneBurn.BurningVolumes[nearest];
            string verdict = string.Format(
                CultureInfo.InvariantCulture,
                nearestMargin <= 0f
                    ? "inside that reach by {0:F2} m"
                    : "out of that reach by {0:F2} m",
                Mathf.Abs(nearestMargin)
            );

            return string.Format(
                CultureInfo.InvariantCulture,
                "the nearest {0} r {1:F2} m at {2} is {3:F2} m away and reaches {4:F2} m for a {5} "
                    + "body: {6}",
                nearestVolume.Kind,
                nearestVolume.Radius,
                ForcedSpawnPoints.Describe(nearestVolume.Center),
                nearestFlat,
                nearestReach,
                body.Name,
                verdict
            );
        }

        // The nearest fire's room to spare around a body standing at this spot, measured at the
        // spot's own height: the flat distance to that volume minus the reach it has on the body
        // there, so a negative number is a body in flame and a positive one a body clear of it.
        // The volume's own index and the two distances come back for the line Spot writes about
        // that same fire. The body has to be read before this runs, which both callers check, and
        // at least one volume has to be there, which both callers check too.
        private static float Margin(
            Vector3 point,
            out int nearest,
            out float nearestFlat,
            out float nearestReach
        )
        {
            nearest = 0;
            nearestFlat = 0f;
            nearestReach = 0f;

            float nearestMargin = float.MaxValue;

            for (int i = 0; i < SpawnZoneBurn.BurningVolumes.Count; i++)
            {
                SpawnZoneBurn.Volume volume = SpawnZoneBurn.BurningVolumes[i];
                float dx = point.x - volume.Center.x;
                float dz = point.z - volume.Center.z;
                float flat = Mathf.Sqrt(dx * dx + dz * dz);
                float reach = Reach(_body, volume, point.y);
                float margin = flat - reach;

                if (margin >= nearestMargin)
                    continue;

                nearestMargin = margin;
                nearest = i;
                nearestFlat = flat;
                nearestReach = reach;
            }

            return nearestMargin;
        }

        // Where a creature of the fitted kind is standing right now with no fire reaching it: the
        // game's own answer for ground no measurement stands a body in. A Greydwarf wedged into a
        // pocket between pieces keeps standing there and does not burn, so the grid paints the
        // ground its body covers for the body the game itself put there rather than for a
        // clearance that body would fail. Nothing is returned when no body could be read, and a
        // creature in flame is left out: burning is the one thing the overlay never paints over.
        internal static void Standing(List<Vector3> feet)
        {
            feet.Clear();

            if (_body == null)
                return;

            int prefab = _bodyName.GetStableHashCode();
            Character[] characters = UnityEngine.Object.FindObjectsByType<Character>(
                FindObjectsSortMode.None
            );

            for (int i = 0; i < characters.Length; i++)
            {
                Character character = characters[i];

                if (character == null || character.IsDead())
                    continue;

                ZNetView view = character.GetComponent<ZNetView>();
                ZDO zdo = view != null ? view.GetZDO() : null;

                if (zdo == null || zdo.GetPrefab() != prefab)
                    continue;

                Vector3 point = character.transform.position;

                if (
                    SpawnZoneBurn.BurningVolumes.Count == 0
                    || Margin(point, out _, out _, out _) > 0f
                )
                    feet.Add(point);
            }
        }

        // The prefab the setting names, read once and kept until the name changes. A capture runs
        // after every spawn attempt, so a warning is written when the name changes, not per attempt.
        private static Body BodyFor(string text)
        {
            string name = (text ?? "").Trim();

            if (_bodyName == name)
                return _body;

            _bodyName = name;
            _body = null;

            if (name.Length == 0)
                return null;

            ZNetScene scene = ZNetScene.instance;
            GameObject prefab = scene != null ? scene.GetPrefab(name) : null;

            if (prefab == null)
            {
                if (_failedName != name)
                {
                    _failedName = name;

                    SpawnerInspector.Log.LogWarning(
                        $"Shelter: the game has no prefab named '{name}', so the overlay fits no "
                            + "body against the fires."
                    );
                }

                return null;
            }

            _failedName = null;
            _body = Read(prefab, name);

            return _body;
        }

        private static Body Read(GameObject prefab, string name)
        {
            // The colliders on the prefab's root: that is the volume Character.m_collider points
            // at and the one the game's physics queries find, so it is the volume a spawned
            // creature is really hit with.
            Collider[] colliders = prefab.GetComponents<Collider>();
            var parts = new List<string>(colliders.Length);
            float radius = 0f;
            float bottom = float.MaxValue;
            float top = float.MinValue;
            float axisLow = float.MaxValue;
            float axisHigh = float.MinValue;

            for (int i = 0; i < colliders.Length; i++)
            {
                Collider collider = colliders[i];

                if (!Bounds(collider, out Fit fit))
                    continue;

                radius = Mathf.Max(radius, fit.Wide);
                bottom = Mathf.Min(bottom, fit.Low);
                top = Mathf.Max(top, fit.High);
                axisLow = Mathf.Min(axisLow, fit.AxisLow);
                axisHigh = Mathf.Max(axisHigh, fit.AxisHigh);
                parts.Add(PlayerBody.Describe(collider));
            }

            if (parts.Count == 0)
            {
                SpawnerInspector.Log.LogWarning(
                    $"Shelter: '{name}' carries no readable collider on its root, so the overlay "
                        + "fits no body against the fires."
                );

                return null;
            }

            return new Body
            {
                Name = name,
                Radius = radius,
                Bottom = bottom,
                Top = top,
                AxisLow = axisLow,
                AxisHigh = axisHigh,
                Parts = string.Join(", ", parts.ToArray()),
            };
        }

        // A collider's own volume in the prefab's space: a half width, the height of its lowest and
        // highest point, and the part of that height a flame's centre is measured against — the
        // axis a capsule or a sphere is swept along, which stops short of both ends of the body,
        // and a box's own height, whose face is what a flame meets. A creature prefab is not
        // scaled, so its local numbers are the world ones.
        private struct Fit
        {
            internal float Wide;
            internal float Low;
            internal float High;
            internal float AxisLow;
            internal float AxisHigh;
        }

        private static bool Bounds(Collider collider, out Fit fit)
        {
            fit = default;

            switch (collider)
            {
                case BoxCollider box:
                    fit.Wide = 0.5f * Mathf.Max(box.size.x, box.size.z);
                    fit.Low = box.center.y - 0.5f * box.size.y;
                    fit.High = box.center.y + 0.5f * box.size.y;
                    fit.AxisLow = fit.Low;
                    fit.AxisHigh = fit.High;

                    return true;

                case SphereCollider sphere:
                    fit.Wide = sphere.radius;
                    fit.Low = sphere.center.y - sphere.radius;
                    fit.High = sphere.center.y + sphere.radius;
                    fit.AxisLow = sphere.center.y;
                    fit.AxisHigh = sphere.center.y;

                    return true;

                case CapsuleCollider capsule when capsule.direction == 1:
                    fit.Wide = capsule.radius;
                    fit.Low = capsule.center.y - 0.5f * capsule.height;
                    fit.High = capsule.center.y + 0.5f * capsule.height;
                    Axis(
                        fit.Low,
                        fit.High,
                        capsule.radius,
                        capsule.center.y,
                        out fit.AxisLow,
                        out fit.AxisHigh
                    );

                    return true;

                // A capsule laid along a horizontal axis reaches half its height further out than
                // its radius and is only a sphere high.
                case CapsuleCollider capsule:
                    fit.Wide = capsule.radius + 0.5f * capsule.height;
                    fit.Low = capsule.center.y - capsule.radius;
                    fit.High = capsule.center.y + capsule.radius;
                    fit.AxisLow = capsule.center.y;
                    fit.AxisHigh = capsule.center.y;

                    return true;

                default:
                    return false;
            }
        }

        // The axis a capsule's own sphere is swept along: from cap to cap, and a capsule shorter
        // than twice its radius has no such segment, so it collapses to its centre instead.
        private static void Axis(
            float low,
            float high,
            float radius,
            float centerY,
            out float axisLow,
            out float axisHigh
        )
        {
            axisLow = Mathf.Min(low + radius, centerY);
            axisHigh = Mathf.Max(high - radius, centerY);
        }

        // One line per capture, drawn from the zone's own grid after it counted the areas: the body
        // the fires were fitted against, what each burning volume burns a creature over, and the
        // answer itself — how much of the open ground a creature could stand on out of every fire
        // with its whole body clear of the pieces standing at its own height.
        internal static void Report(
            int shelteredAreas,
            int openAreas,
            float shelteredArea,
            float openArea,
            float burnedArea,
            float noRoomArea
        )
        {
            if (SpawnerInspector.Log == null)
                return;

            if (_body == null)
            {
                SpawnerInspector.Write(
                    SpawnerInspector.LogCapture,
                    "Shelter: no creature body to fit the fires against, so no fire is checked "
                        + "against a body and no open area is called sheltered."
                );

                return;
            }

            string ground =
                _named.Count == 0
                    ? "no burning volume reaches it"
                    : $"{_named.Count} burning volume(s) reach it: "
                        + string.Join("; ", _named.ToArray());
            string left =
                _outOfReach > 0 ? $"; {_outOfReach} burning volume(s) stay out of its reach" : "";
            string share =
                openArea > 0f
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:F1} of {1:F1} m² of open ground ({2:F0}%) in {3} of {4} open area(s)",
                        shelteredArea,
                        openArea,
                        shelteredArea / openArea * 100f,
                        shelteredAreas,
                        openAreas
                    )
                    : "no open ground to shelter it on";

            // The open ground splits two ways, into what a body is sheltered on and what a body
            // would burn on, and the tight ground — no fire reaches it, but a piece at the body's
            // own height crowds it — is counted over the whole of it on its own, since a spawn
            // lands where the game puts it and tight ground no fire reaches is sheltered too.
            string tight =
                noRoomArea > 0f
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        ", {0:F1} m² of it too tight for its body",
                        noRoomArea
                    )
                    : "";
            string split =
                openArea > 0f
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        " ({0:F1} m² of it a body would burn on{1})",
                        burnedArea,
                        tight
                    )
                    : "";

            SpawnerInspector.Write(
                SpawnerInspector.LogCapture,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Shelter: {0} ({1}; {2:F2} m wide, {3:F2} m tall); {4}{5}; sheltered: {6}{7}",
                    _body.Name,
                    _body.Parts,
                    _body.Radius * 2f,
                    _body.Top - _body.Bottom,
                    ground,
                    left,
                    share,
                    split
                )
            );
        }

        // Startup check: the reach a circle is painted from is the reach the game applies to the
        // creature's own axis, so a flame level with the body has to catch it at flame + body and
        // not at flame + body twice — that second widening is what set every open spot between two
        // fires alight — while a flame hanging a whole reach above the creature's head catches it
        // at nothing at all.
        internal static void SelfCheck()
        {
            var body = new Body
            {
                Name = "probe",
                Radius = 0.4f,
                Bottom = 0f,
                Top = 1.8f,
                AxisLow = 0.4f,
                AxisHigh = 1.4f,
            };

            bool ok =
                At(body, 0.4f, 1f)
                && At(body, 0.9f, 1f)
                && At(body, 2f, 0.8f)
                && At(body, 2.4f, 0f);

            // The same body read the way a capture reads it: Bounds() has to hand Reach() the
            // cap-to-cap axis and not the centre point, or a flame level with the body loses a
            // tenth of its reach.
            Axis(0f, 1.8f, 0.4f, 0.9f, out float axisLow, out float axisHigh);
            ok = ok && Mathf.Abs(axisLow - 0.4f) < 1e-3f && Mathf.Abs(axisHigh - 1.4f) < 1e-3f;

            if (!ok)
            {
                SpawnerInspector.Log.LogError("SpawnZoneShelter self-check failed.");
            }
        }

        // The reach of a flame whose own centre stands `center` metres above a body on the plane,
        // for a fire of the radius the braziers carry.
        private static bool At(Body body, float center, float expected)
        {
            var volume = new SpawnZoneBurn.Volume
            {
                Center = new Vector3(0f, center, 0f),
                Radius = 0.6f,
            };

            return Mathf.Abs(Reach(body, volume, 0f) - expected) < 1e-3f;
        }
    }
}

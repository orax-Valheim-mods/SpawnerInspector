using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace SpawnerInspector
{
    // The ground a fire would set a creature on fire on, wherever the fire stands: the collector
    // and the overlay are not limited to the spawn disc, so a fire near the zone can be checked and
    // one the collector misses can be spotted. A burning fire and a fire that is out are collected
    // apart, so the overlay paints the dead ones in their own colour instead of hiding them: an out
    // fire burns nothing, but its place in the zone is what says whether a fireplace was forgotten
    // or simply never lit.
    //
    // Two things burn a creature, and both are the flame itself:
    //
    // - EffectArea, the trigger volume at the fire: the game flags its flame with
    //   EffectArea.Type.Burning (0.6 m around a brazier's flame, 0.7 m around a campfire's, 1.8 m
    //   around a bonfire's), but the volume only hands out m_statusEffect and the heat flag. A
    //   flame that names no status effect — every brazier does — therefore burns no body at all,
    //   whoever stands in it, and is not a burn zone.
    // - Fire, the spreading fire (and the flame of a fire pit): every m_dotInterval it damages the
    //   characters inside a sphere of m_dotRadius.
    //
    // An Aoe can also carry fire damage on these pieces — a brazier's FireBurn is a 4 m sphere that
    // hits every second — and a repeating sphere like that does set the bodies it can reach alight,
    // so it is counted with the flames. Its reach is not always m_radius: a trigger-only sphere is
    // never swept by a query, so only its own collider reaches anything. A sphere that cannot hit
    // characters, that only fires once (a placement puff, a thrown fireball), or that has no live
    // collider left to be called back from burns nothing a creature would feel and stays out.
    //
    // A fire whose fireplace is out (no fuel, under water, smothered, switched off) burns nothing:
    // its reach is collected as an out fire and drawn in the out colour. A flame that was never lit
    // never ran Awake, so it is in neither registry; those are found by walking the Fireplace
    // components of the loaded scene instead, and their size is read from their collider's own
    // geometry rather than its bounds, which an unregistered collider does not have.
    internal static class SpawnZoneBurn
    {
        // A reach is drawn as a circle: 32 points are round enough at a fire's metre or so, and
        // the same polyline feeds the fill and the outline.
        private const int CircleSegments = 32;

        // What the last capture found, printed once by Log so the overlay's own answer can be
        // checked in the game: one line per fire with its ground position and reach, split by
        // whether it burns or is out.
        private static readonly List<string> _burning = new List<string>();
        private static readonly List<string> _out = new List<string>();

        // The spreading fires the collector walked over and found nothing to collect, and how many
        // the registry holds at all: a flame that burns nothing by its dot sphere is not a burning
        // volume, and the line has to say whether none exists or every one was empty.
        private static int _firesRegistered;
        private static int _dotless;

        // The repeating damage spheres the last capture found on fires, one entry per kind with
        // how many stand there, so a burn radius that looks too wide or too small in the game can
        // be read back from what the game itself carries.
        private static readonly Dictionary<string, int> _damage = new Dictionary<string, int>();
        private static int _once;
        private static int _cold;

        // Spheres that cannot burn a body at all, so a wide circle missing from the drawing is told
        // apart from one the game never applies.
        private static int _blind;

        // Burning areas that apply no status effect: the game's own answer to a flame whose volume
        // only exists for the cooking and working checks, and which therefore burns no body.
        private static int _inert;

        // The caster a sphere was set up with. Aoe applies its ignore flags only when it has one,
        // and the field is private, so the log has to read it back.
        private static readonly FieldInfo _ownerField = typeof(Aoe).GetField(
            "m_owner",
            BindingFlags.Instance | BindingFlags.NonPublic
        );

        // Flame components already collected from the registries, so the Fireplace walk below only
        // adds the ones a lapsed Awake kept out of them.
        private static readonly HashSet<int> _seenSources = new HashSet<int>();

        // The burning volumes themselves, in 3D, as the last capture found them. The polygons the
        // overlay paints are these volumes already projected onto the zone's plane, which loses
        // their height; a reader that has to know where the flame really hangs (SpawnZoneShelter,
        // which fits a whole creature body against it) reads the volumes instead. Only volumes
        // that burn are listed: a fire that is out is not one.
        internal static readonly List<Volume> BurningVolumes = new List<Volume>();

        // One burning volume in world space: its horizontal reach, the height of its lowest and
        // highest point, and the object it hangs on, which is what the hover has to find the
        // circles of again when the cursor points at that object.
        internal struct Volume
        {
            internal Vector3 Center;
            internal float Radius;
            internal float Bottom;
            internal float Top;
            internal string Kind;
            internal Transform Source;
        }

        // The volumes hanging on the object the cursor points at, so its burn circles can be
        // named with the numbers they were painted from. The sphere is usually a child of the
        // piece and the cursor usually hits the piece, so a transform that is either end of that
        // line matches.
        internal static void VolumesOn(Transform hit, List<Volume> found)
        {
            found.Clear();

            if (hit == null)
                return;

            for (int i = 0; i < BurningVolumes.Count; i++)
            {
                Volume volume = BurningVolumes[i];

                if (
                    volume.Source != null
                    && (volume.Source.IsChildOf(hit) || hit.IsChildOf(volume.Source))
                )
                {
                    found.Add(volume);
                }
            }
        }

        // One polygon per fire, in world XZ like the footprints of SpawnZoneObstacles: burning
        // fires into `burning`, fires that are out into `out`. `height` is the zone's flat plane,
        // the ground the creatures stand on. Logs what it found, so a zone painted without a
        // single circle says whether no fire stands there or which ones were left out.
        internal static void Collect(
            float height,
            List<List<Vector2>> burning,
            List<List<Vector2>> outFires
        )
        {
            burning.Clear();
            outFires.Clear();
            _burning.Clear();
            _out.Clear();
            _seenSources.Clear();
            BurningVolumes.Clear();
            _dotless = 0;
            _inert = 0;
            _firesRegistered = Fire.s_fires != null ? Fire.s_fires.Count : 0;

            CollectBurningAreas(height, burning, outFires);
            CollectFires(height, burning, outFires);
            CollectOutFireplaces(height, outFires);
            CollectDamageAreas(height, burning);

            Log();
        }

        // Every repeating sphere that can set a creature alight. A creature catches fire from fire
        // damage and from nothing else: Character.AddFireDamage adds the Burning status, while the
        // flame's own EffectArea only registers a volume for the cooking and working checks and
        // applies whatever m_statusEffect names — which a brazier leaves empty, so its glowing
        // volume burns no monster at all. The burn zones therefore follow the damage too: an Aoe
        // that hits on a timer is a fire standing in the ground, while one that hits once (a
        // placement puff, a thrown fireball) is not a place where a creature burns.
        private static void CollectDamageAreas(float height, List<List<Vector2>> burning)
        {
            _damage.Clear();
            _once = 0;
            _cold = 0;
            _blind = 0;

            Aoe[] areas = UnityEngine.Object.FindObjectsByType<Aoe>(FindObjectsSortMode.None);

            for (int i = 0; i < areas.Length; i++)
            {
                Aoe area = areas[i];

                if (area == null)
                    continue;

                bool burns =
                    area.m_damage.m_fire > 0f
                    || (
                        !string.IsNullOrEmpty(area.m_statusEffect)
                        && area.m_statusEffect.GetStableHashCode() == SEMan.s_statusEffectBurning
                    );

                if (!burns)
                {
                    _cold++;

                    continue;
                }

                // One hit is an effect that ends; only a sphere that keeps hitting is a fire the
                // ground stands next to.
                if (area.m_hitInterval <= 0f || !area.isActiveAndEnabled)
                {
                    _once++;

                    continue;
                }

                // A fire's own sphere only: a weapon, a trap or a thrown fireball carries fire
                // damage as well, and none of them is a place where a spawn is burned.
                if (
                    area.GetComponent<EffectArea>() == null
                    && area.GetComponentInParent<Fireplace>() == null
                    && area.GetComponentInParent<Fire>() == null
                    && area.GetComponentInParent<EffectArea>() == null
                )
                {
                    continue;
                }

                // A sphere that never hits characters cannot set a body alight: it is there for
                // the structures around the fire, and drawing it would claim a burn the game never
                // applies to a creature.
                if (!area.m_hitCharacters)
                {
                    _blind++;

                    continue;
                }

                Vector3 center;
                float reach;
                float bottom;
                float top;

                // A trigger-only sphere never sweeps its radius: the game calls it back only from
                // its own collider, never from a query, so that collider is its reach and one that
                // is missing or switched off burns nothing at all. Only a sweeping sphere reaches
                // as far as m_radius says.
                if (area.m_useTriggers)
                {
                    Collider volume = area.GetComponent<Collider>();

                    if (
                        volume == null
                        || !volume.enabled
                        || !volume.gameObject.activeInHierarchy
                        || !MeetsCharacters(volume.gameObject.layer)
                    )
                    {
                        _blind++;

                        continue;
                    }

                    Measure(volume, out center, out reach, out bottom, out top);
                }
                else
                {
                    center = area.transform.position;
                    reach = area.m_radius;
                    bottom = center.y - reach;
                    top = center.y + reach;

                    if (area.m_useCollider != null)
                    {
                        Bounds box = area.m_useCollider.bounds;
                        center = box.center;
                        reach = Mathf.Max(box.extents.x, box.extents.z);
                        bottom = box.min.y;
                        top = box.max.y;
                    }
                }

                if (reach <= 0f)
                    continue;

                string kind = string.Format(
                    CultureInfo.InvariantCulture,
                    "Aoe \"{0}\" on {1} r {2:F2} m, {3:F1} fire every {4:F2} s{5}; {6}",
                    Name(area),
                    Where(area),
                    reach,
                    area.m_damage.m_fire,
                    area.m_hitInterval,
                    string.IsNullOrEmpty(area.m_statusEffect) ? "" : " -> " + area.m_statusEffect,
                    Targeting(area)
                );

                Add(center, reach, height, kind, burning, null, true);

                BurningVolumes.Add(
                    new Volume
                    {
                        Center = center,
                        Radius = reach,
                        Bottom = bottom,
                        Top = top,
                        Kind = "Aoe",
                        Source = area.transform,
                    }
                );

                _damage[kind] = _damage.TryGetValue(kind, out int count) ? count + 1 : 1;
            }
        }

        // What the sphere hangs on. An Aoe usually names nothing at all — the brazier's fire spheres
        // read as Aoe "" — so the piece it belongs to is printed beside it instead.
        private static string Name(Aoe area)
        {
            return string.IsNullOrEmpty(area.m_name) ? area.gameObject.name : area.m_name;
        }

        private static string Where(Aoe area)
        {
            Transform parent = area.transform.parent;

            return parent != null
                ? parent.name + Layer(area.gameObject)
                : "no parent" + Layer(area.gameObject);
        }

        // The Unity layer a volume sits on, which is what decides whether the game ever calls it
        // back from a body: a flame's own area and the sphere hanging under it can sit on different
        // ones, and only the pair the collision matrix allows sends a message.
        private static string Layer(GameObject owner)
        {
            return Layer(owner.layer);
        }

        private static string Layer(int layer)
        {
            string name = LayerMask.LayerToName(layer);

            return $" (layer {(string.IsNullOrEmpty(name) ? "none" : name)})";
        }

        // Whether a collider on this layer can meet a character at all: two layers the project's
        // collision matrix keeps apart never send a trigger message, whatever the sphere is. The
        // three character layers are the ones Character puts its own collider on; the sphere's own
        // layer is not one of them — a trigger volume sits on a layer of its own, which the game
        // looks for by mask, and that pair says nothing about a body walking in.
        private static bool MeetsCharacters(int layer)
        {
            if (layer < 0)
                return true;

            string[] names = { "character", "character_net", "character_ghost" };

            for (int i = 0; i < names.Length; i++)
            {
                int other = LayerMask.NameToLayer(names[i]);

                if (other >= 0 && !Physics.GetIgnoreLayerCollision(layer, other))
                    return true;
            }

            return false;
        }

        // Who the sphere is allowed to hit, read from its own ignore flags and its caster: a sphere
        // that leaves out its owner burns a creature and not the player standing there, which is
        // what a burn area with an unburned player in it has to say.
        private static string Targeting(Aoe area)
        {
            var hits = new List<string>(5) { "characters" };

            Character owner = Owner(area);

            if (owner != null)
            {
                hits.Add(
                    area.m_hitOwner ? "its owner " + owner.m_name : "not its owner " + owner.m_name
                );
            }

            if (!area.m_hitFriendly)
                hits.Add("no friendly");

            if (!area.m_hitEnemy)
                hits.Add("no enemy");

            if (area.m_useTriggers)
                hits.Add("triggers only");

            if (area.m_activationDelay > 0f)
            {
                hits.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:F2} s delay",
                        area.m_activationDelay
                    )
                );
            }

            return string.Join(", ", hits.ToArray());
        }

        private static Character Owner(Aoe area)
        {
            return _ownerField != null ? _ownerField.GetValue(area) as Character : null;
        }

        // The flame's own trigger volume, which keeps a registry of its live instances.
        private static void CollectBurningAreas(
            float height,
            List<List<Vector2>> burning,
            List<List<Vector2>> outFires
        )
        {
            List<EffectArea> areas = EffectArea.s_allAreas;

            if (areas == null)
                return;

            for (int i = 0; i < areas.Count; i++)
            {
                EffectArea area = areas[i];

                if (area == null)
                    continue;

                // A fireplace also wears heat and comfort volumes; only the flame burns.
                if ((area.m_type & EffectArea.Type.Burning) == 0)
                    continue;

                Collider volume =
                    area.m_collider != null ? area.m_collider : area.GetComponent<Collider>();
                if (volume == null)
                    continue;

                // The flame can be a sphere or a box; either way its footprint is round enough at
                // half a metre to be drawn as a circle of its widest ground extent. The size comes
                // from the collider itself: an out fire's flame is a switched-off object, whose
                // bounds are empty even though its volume is right there in the component.
                Measure(
                    volume,
                    out Vector3 center,
                    out float reach,
                    out float bottom,
                    out float top
                );

                if (reach <= 0f)
                    continue;

                _seenSources.Add(area.GetInstanceID());

                if (!Lit(area.isActiveAndEnabled, area.GetComponentInParent<Fireplace>()))
                {
                    Add(
                        center,
                        reach,
                        height,
                        "burning area, out" + Effect(area),
                        outFires,
                        _out,
                        false
                    );

                    continue;
                }

                // A burning area with no status effect applies nothing: the game only ever hands
                // m_statusEffect to the characters standing in it, so such a volume keeps a cooking
                // station or a workbench lit and burns no body. The brazier flames are exactly that,
                // so the ground under one is not ground a creature catches fire on.
                if (string.IsNullOrEmpty(area.m_statusEffect))
                {
                    _inert++;

                    continue;
                }

                Add(
                    center,
                    reach,
                    height,
                    "Burning" + Effect(area) + Layer(volume.gameObject),
                    burning,
                    _burning,
                    true
                );
                BurningVolumes.Add(
                    new Volume
                    {
                        Center = center,
                        Radius = reach,
                        Bottom = bottom,
                        Top = top,
                        Kind = "Burning",
                        Source = area.transform,
                    }
                );
            }
        }

        // What the volume really does, read from the component the overlay only knows the geometry
        // of: a burning area with no status effect sets nothing alight, and one marked player-only
        // never touches a monster, so a fire that burns a player and not a spawned creature says so
        // in the line instead of looking like every other fire.
        private static string Effect(EffectArea area)
        {
            string kind = string.IsNullOrEmpty(area.m_statusEffect)
                ? " (no status effect)"
                : $" -> {area.m_statusEffect}";

            return area.m_playerOnly ? kind + ", player only" : kind;
        }

        // The spreading fire (Fire.Dot), which keeps a registry of its live instances.
        private static void CollectFires(
            float height,
            List<List<Vector2>> burning,
            List<List<Vector2>> outFires
        )
        {
            List<Fire> fires = Fire.s_fires;

            if (fires == null)
                return;

            for (int i = 0; i < fires.Count; i++)
            {
                Fire fire = fires[i];

                if (fire == null)
                    continue;

                // A flame whose dot sphere is empty burns nothing by it; the count of those is what
                // tells a zone with no Fire volume from a zone whose fires are all hollow.
                if (fire.m_dotRadius <= 0f)
                {
                    _dotless++;

                    continue;
                }

                _seenSources.Add(fire.GetInstanceID());

                Vector3 center = fire.transform.position;

                if (Lit(fire.isActiveAndEnabled, fire.GetComponentInParent<Fireplace>()))
                {
                    Add(center, fire.m_dotRadius, height, "Fire", burning, _burning, true);
                    BurningVolumes.Add(
                        new Volume
                        {
                            Center = center,
                            Radius = fire.m_dotRadius,
                            Bottom = center.y - fire.m_dotRadius,
                            Top = center.y + fire.m_dotRadius,
                            Kind = "Fire",
                            Source = fire.transform,
                        }
                    );
                }
                else
                {
                    Add(center, fire.m_dotRadius, height, "fire, out", outFires, _out, false);
                }
            }
        }

        // An out fireplace whose flame never ran Awake: a fire that was never lit has its flame
        // object switched off from the start, so neither registry knows it, while the Fireplace
        // component itself sits on the active piece and is found by walking the scene.
        private static void CollectOutFireplaces(float height, List<List<Vector2>> outFires)
        {
            Fireplace[] fireplaces = UnityEngine.Object.FindObjectsByType<Fireplace>(
                FindObjectsSortMode.None
            );

            for (int i = 0; i < fireplaces.Length; i++)
            {
                Fireplace fireplace = fireplaces[i];

                if (fireplace == null || Burning(fireplace))
                    continue;

                EffectArea[] areas = fireplace.GetComponentsInChildren<EffectArea>(true);

                for (int k = 0; k < areas.Length; k++)
                {
                    EffectArea area = areas[k];

                    if (
                        area == null
                        || (area.m_type & EffectArea.Type.Burning) == 0
                        || !_seenSources.Add(area.GetInstanceID())
                    )
                    {
                        continue;
                    }

                    Collider volume =
                        area.m_collider != null ? area.m_collider : area.GetComponent<Collider>();
                    if (volume == null)
                        continue;

                    Measure(volume, out Vector3 center, out float reach, out _, out _);

                    if (reach <= 0f)
                        continue;

                    Add(
                        center,
                        reach,
                        height,
                        "burning area, out, never lit" + Effect(area),
                        outFires,
                        _out,
                        false
                    );
                }

                Fire[] fires = fireplace.GetComponentsInChildren<Fire>(true);

                for (int k = 0; k < fires.Length; k++)
                {
                    Fire fire = fires[k];

                    if (
                        fire == null
                        || fire.m_dotRadius <= 0f
                        || !_seenSources.Add(fire.GetInstanceID())
                    )
                    {
                        continue;
                    }

                    Add(
                        fire.transform.position,
                        fire.m_dotRadius,
                        height,
                        "fire, out, never lit",
                        outFires,
                        _out,
                        false
                    );
                }
            }
        }

        // Whether this fire source burns: its own object is enabled, and the fireplace it stands in
        // (when it stands in one) is burning. Both registries add their instance in Awake and only
        // remove it in OnDestroy, and a fireplace switches its flame object off rather than
        // destroying it, so an out fire that was lit once is still listed with
        // isActiveAndEnabled false.
        private static bool Lit(bool enabled, Fireplace fireplace)
        {
            if (!enabled)
                return false;

            return fireplace == null || Burning(fireplace);
        }

        // Fireplace.IsBurning dereferences its ZDO, which a view whose Awake ran while ZDOMan
        // was absent never gets - Fireplace.Awake returns early in that case and leaves the
        // piece in the scene - so the view is asked first: without a ZDO the game cannot light
        // the fireplace either.
        private static bool Burning(Fireplace fireplace)
        {
            ZNetView nview = fireplace.GetComponent<ZNetView>();

            return nview != null && nview.GetZDO() != null && fireplace.IsBurning();
        }

        // An effect volume in world space, read from the collider's own geometry: a flame that was
        // never lit was never registered with PhysX either, so its bounds can be empty while its
        // size is right there in the component. `center` is the collider's own centre, and `bottom`
        // and `top` are the height of its lowest and highest point, which is what a body standing
        // beside it is measured against.
        private static void Measure(
            Collider volume,
            out Vector3 center,
            out float reach,
            out float bottom,
            out float top
        )
        {
            Vector3 scale = volume.transform.lossyScale;
            float flat = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float tall = Mathf.Abs(scale.y);

            switch (volume)
            {
                case SphereCollider sphere:
                    center = volume.transform.TransformPoint(sphere.center);
                    reach = sphere.radius * flat;
                    bottom = center.y - sphere.radius * tall;
                    top = center.y + sphere.radius * tall;

                    return;

                // A capsule laid along a horizontal axis reaches half its height further out than
                // its radius and is only a sphere high.
                case CapsuleCollider capsule when capsule.direction == 1:
                    center = volume.transform.TransformPoint(capsule.center);
                    reach = capsule.radius * flat;
                    bottom = center.y - 0.5f * capsule.height * tall;
                    top = center.y + 0.5f * capsule.height * tall;

                    return;

                case CapsuleCollider capsule:
                    center = volume.transform.TransformPoint(capsule.center);
                    reach = (capsule.radius + 0.5f * capsule.height) * flat;
                    bottom = center.y - capsule.radius * tall;
                    top = center.y + capsule.radius * tall;

                    return;

                case BoxCollider box:
                    center = volume.transform.TransformPoint(box.center);
                    reach =
                        0.5f
                        * Mathf.Max(
                            box.size.x * Mathf.Abs(scale.x),
                            box.size.z * Mathf.Abs(scale.z)
                        );
                    bottom = center.y - 0.5f * box.size.y * tall;
                    top = center.y + 0.5f * box.size.y * tall;

                    return;

                default:
                    center = volume.transform.position;
                    Bounds bounds = volume.bounds;
                    reach = Mathf.Max(bounds.extents.x, bounds.extents.z);
                    bottom = bounds.min.y;
                    top = bounds.max.y;

                    return;
            }
        }

        // A burning volume's footprint on the zone's plane: a circle of sqrt(r² - dy²), i.e.
        // smaller the higher the flame sits, and nothing at all when the flame does not reach the
        // ground a creature would stand on. The hover reads this same number off the object the
        // cursor points at, so the radius it names is the one the circle was painted from.
        internal static float Ground(Vector3 center, float reach, float height)
        {
            float above = center.y - height;
            float flat = reach * reach - above * above;

            return flat > 0f ? Mathf.Sqrt(flat) : 0f;
        }

        // One circle per fire. A fire that is out keeps its whole reach instead of the projection
        // above: it burns nothing anywhere, so its circle only marks where the dead fire hangs,
        // which is what a brazier near a ceiling has to show.
        private static void Add(
            Vector3 center,
            float reach,
            float height,
            string kind,
            List<List<Vector2>> polygons,
            List<string> named,
            bool lit
        )
        {
            if (reach <= 0f)
                return;

            float ground = lit ? Ground(center, reach, height) : reach;

            if (lit && ground <= 0f)
                return;

            polygons.Add(Circle(center, ground));

            // A volume painted but described in a line of its own passes none.
            named?.Add(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} r {1:F2} m ({2})",
                    ForcedSpawnPoints.Describe(center),
                    ground,
                    kind
                )
            );
        }

        // One line per capture, after every spawn attempt: the fires the overlay just painted, so
        // the circles on screen can be matched against what the collector found.
        private static void Log()
        {
            if (SpawnerInspector.Log == null)
                return;

            SpawnerInspector.Write(
                SpawnerInspector.LogCapture,
                $"Burn zones: {Describe(_burning, "burning")}, {Describe(_out, "out")}, "
                    + $"{_firesRegistered} Fire component(s) registered, {_dotless} of them without "
                    + $"a dot radius, {_inert} burning area(s) that set nothing alight"
            );

            SpawnerInspector.Write(
                SpawnerInspector.LogCapture,
                $"Fire damage: {Describe(_damage)}, {_once} one-off fire sphere(s), "
                    + $"{_blind} that cannot burn a body, {_cold} Aoe(s) without fire damage"
            );
        }

        private static string Describe(Dictionary<string, int> kinds)
        {
            if (kinds.Count == 0)
                return "no repeating sphere that sets a body alight";

            var lines = new List<string>(kinds.Count);

            foreach (KeyValuePair<string, int> kind in kinds)
            {
                lines.Add($"{kind.Key} (x{kind.Value})");
            }

            return $"{kinds.Count} kind(s) on a fire: {string.Join("; ", lines.ToArray())}";
        }

        private static string Describe(List<string> fires, string kind)
        {
            if (fires.Count == 0)
                return $"no {kind} fire";

            return $"{fires.Count} {kind} fire(s): {string.Join("; ", fires.ToArray())}";
        }

        internal static List<Vector2> Circle(Vector3 center, float radius)
        {
            var points = new List<Vector2>(CircleSegments);
            float step = Mathf.PI * 2f / CircleSegments;

            // The vertices sit on a circle wider than the reach, so the polygon circumscribes it
            // instead of cutting its chords inside: a chord leaves a band of ground the reach does
            // cover out of every test drawn from this polygon, and that band reads as sheltered
            // while a body standing in it burns.
            float outer = radius / Mathf.Cos(step * 0.5f);

            for (int i = 0; i < CircleSegments; i++)
            {
                float angle = i * step;

                points.Add(
                    new Vector2(
                        center.x + Mathf.Cos(angle) * outer,
                        center.z + Mathf.Sin(angle) * outer
                    )
                );
            }

            return points;
        }
    }
}

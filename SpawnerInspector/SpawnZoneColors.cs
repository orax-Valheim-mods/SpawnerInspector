using BepInEx.Configuration;
using UnityEngine;

namespace SpawnerInspector
{
    // The spawn zone overlay's colours, bound as Unity Colors so every tint can be edited in
    // BepInEx/config/orax.SpawnerInspector.cfg and applies on the next frame. BepInEx has no Color setting of
    // its own, so the converter registered here stores them as "#RRGGBBAA" HTML strings, which is
    // also what ColorUtility reads back.
    internal static class SpawnZoneColors
    {
        internal const string Section = "Colors";

        // The overlay's two texts share the Text section with their size and position, but they are
        // bound here so they get the same colour parser as the tints.
        internal const string TextSection = "Text";

        internal static ConfigEntry<Color> Open;
        internal static ConfigEntry<Color> Blocked;
        internal static ConfigEntry<Color> NoGround;
        internal static ConfigEntry<Color> Burn;
        internal static ConfigEntry<Color> BurnOut;
        internal static ConfigEntry<Color> CreatureBurn;
        internal static ConfigEntry<Color> BlockedOutline;
        internal static ConfigEntry<Color> NoGroundOutline;
        internal static ConfigEntry<Color> BurnOutline;
        internal static ConfigEntry<Color> BurnOutOutline;
        internal static ConfigEntry<Color> CreatureBurnOutline;
        internal static ConfigEntry<Color> Sheltered;
        internal static ConfigEntry<Color> ShelteredOutline;
        internal static ConfigEntry<Color> Ring;
        internal static ConfigEntry<Color> Header;
        internal static ConfigEntry<Color> Hover;

        internal static void Bind(ConfigFile config)
        {
            RegisterConverter();

            Open = config.Bind(
                Section,
                "Open area",
                new Color(0.45f, 1f, 0.45f, 0.2f),
                Tint("Ground inside the spawn zone a spawn can land on.")
            );
            Blocked = config.Bind(
                Section,
                "Blocked area",
                new Color(1f, 0.7f, 0.2f, 0.2f),
                Tint("Ground an object blocks, so IsBlocked rejects it.")
            );
            NoGround = config.Bind(
                Section,
                "No-ground area",
                new Color(0.95f, 0.35f, 0.35f, 0.45f),
                Tint("Ground the terrain stands above, so FindFloor finds no floor there.")
            );
            BlockedOutline = config.Bind(
                Section,
                "Blocked outline",
                new Color(1f, 0.55f, 0.1f, 0.9f),
                Tint("Outline drawn around each blocking object's footprint.")
            );
            Burn = config.Bind(
                Section,
                "Burn area",
                new Color(1f, 0.9f, 0.2f, 0.4f),
                Tint("Ground a lit fire would set a creature on fire on.")
            );
            BurnOut = config.Bind(
                Section,
                "Out fire area",
                new Color(0.6f, 0.7f, 0.9f, 0.35f),
                Tint("Ground a fire that is out stands on, so a dead fireplace is told apart.")
            );
            CreatureBurn = config.Bind(
                Section,
                "Creature burn area",
                new Color(1f, 0.35f, 0.15f, 0.4f),
                Tint(
                    "Ground a lit fire would burn the creature of 'Shelter creature prefab' "
                        + "standing on, so the green left around it is the sheltered ground."
                )
            );
            NoGroundOutline = config.Bind(
                Section,
                "No-ground outline",
                new Color(0.95f, 0.25f, 0.25f, 0.9f),
                Tint("Outline drawn around each terrain-covered region.")
            );
            BurnOutline = config.Bind(
                Section,
                "Burn outline",
                new Color(1f, 0.95f, 0.35f, 0.95f),
                Tint("Outline drawn around each burning fire's reach.")
            );
            BurnOutOutline = config.Bind(
                Section,
                "Out fire outline",
                new Color(0.65f, 0.75f, 1f, 0.95f),
                Tint("Outline drawn around each fire that is out.")
            );
            CreatureBurnOutline = config.Bind(
                Section,
                "Creature burn outline",
                new Color(1f, 0.45f, 0.2f, 0.95f),
                Tint("Outline drawn around each fire's reach against the creature body.")
            );
            Sheltered = config.Bind(
                Section,
                "Sheltered area",
                new Color(0.45f, 0.85f, 1f, 0.35f),
                Tint(
                    "Ground inside the open area no burning volume reaches the creature on, and the "
                        + "beams marking the middle of each such area."
                )
            );
            ShelteredOutline = config.Bind(
                Section,
                "Sheltered outline",
                new Color(0.5f, 0.95f, 1f, 0.9f),
                Tint("Outline drawn around each sheltered area.")
            );
            Ring = config.Bind(
                Section,
                "Spawn ring",
                new Color(0.85f, 0.95f, 1f, 0.8f),
                Tint("The spawn zone's edge, i.e. the radius FindSpawnPoint samples within.")
            );

            Header = config.Bind(
                TextSection,
                "Header colour",
                Color.white,
                Tint("Colour of the summary lines at the top of the overlay.")
            );
            Hover = config.Bind(
                TextSection,
                "Hover label colour",
                Color.white,
                Tint("Colour of the label naming the area the cursor is over.")
            );

            if (SpawnerInspector.Log != null)
            {
                SpawnerInspector.Write(
                    SpawnerInspector.LogSettings,
                    $"Spawn zone colours: open {Describe(Open.Value)}, blocked "
                        + $"{Describe(Blocked.Value)}, no ground {Describe(NoGround.Value)}, "
                        + $"burn {Describe(Burn.Value)}, out fire {Describe(BurnOut.Value)}, "
                        + $"creature burn {Describe(CreatureBurn.Value)}, "
                        + $"blocked outline {Describe(BlockedOutline.Value)}, no-ground outline "
                        + $"{Describe(NoGroundOutline.Value)}, burn outline "
                        + $"{Describe(BurnOutline.Value)}, out fire outline "
                        + $"{Describe(BurnOutOutline.Value)}, creature burn outline "
                        + $"{Describe(CreatureBurnOutline.Value)}, sheltered "
                        + $"{Describe(Sheltered.Value)}, sheltered outline "
                        + $"{Describe(ShelteredOutline.Value)}, ring {Describe(Ring.Value)}, "
                        + $"header {Describe(Header.Value)}, hover {Describe(Hover.Value)}"
                );
            }
        }

        // The configured colour, dimmed by the overlay's fade. The alpha in the setting is the
        // colour's own opacity, so the fade scales it instead of replacing it.
        internal static Color Faded(ConfigEntry<Color> entry, float alpha)
        {
            Color color = entry.Value;
            color.a *= alpha;

            return color;
        }

        // The same hue at a fixed opacity, for the beams that mark each area's middle: a beam is
        // meant to be read at a glance, whatever alpha the fill is drawn with.
        internal static Color Beam(ConfigEntry<Color> entry, float alpha)
        {
            Color color = entry.Value;
            color.a = 0.9f * alpha;

            return color;
        }

        internal static string Describe(Color color)
        {
            return "#" + ColorUtility.ToHtmlStringRGBA(color);
        }

        private static void RegisterConverter()
        {
            if (TomlTypeConverter.CanConvert(typeof(Color)))
                return;

            TomlTypeConverter.AddConverter(
                typeof(Color),
                new TypeConverter
                {
                    ConvertToString = (value, _) => Describe((Color)value),
                    ConvertToObject = (text, _) => Parse(text),
                }
            );
        }

        // ColourUtility also takes names ("orange", "yellow"), so a setting is not limited to the
        // hex form; a value it cannot read must not take the overlay (or the plugin) down.
        private static Color Parse(string text)
        {
            if (ColorUtility.TryParseHtmlString(text, out Color color))
                return color;

            if (SpawnerInspector.Log != null)
            {
                SpawnerInspector.Log.LogWarning(
                    $"Spawn zone colour '{text}' is not a colour Unity understands "
                        + "(use #RRGGBB, #RRGGBBAA or a name like \"orange\"); using magenta"
                );
            }

            return Color.magenta;
        }

        private static ConfigDescription Tint(string text)
        {
            return new ConfigDescription(text);
        }
    }
}

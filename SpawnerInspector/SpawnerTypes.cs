using System.Collections.Generic;
using BepInEx.Configuration;

namespace SpawnerInspector
{
    // One switch per spawner type, so a type can be left alone completely: with its switch off
    // the mod neither rewrites its attempt count, nor forces its spawn point, captures its zone,
    // logs its attempts or names it under the cursor, i.e. the game runs that spawner as
    // unmodded. The type is the spawner's own name, the one every attempt line prints, and its
    // switch is added to the config the first time that spawner is seen: the types a world holds
    // are only known by meeting them.
    internal static class SpawnerTypes
    {
        private static readonly Dictionary<string, ConfigEntry<bool>> _options =
            new Dictionary<string, ConfigEntry<bool>>();

        private static ConfigFile _config;

        // Called before any patch is applied, so no attempt can reach Applies() first.
        internal static void Bind(ConfigFile config)
        {
            _config = config;
        }

        // Read on every attempt and on every frame the cursor moves, like every other setting of
        // the mod, so a switch edited in the config applies to the next one.
        internal static bool Applies(SpawnArea area)
        {
            string name = area.gameObject.name;

            if (!_options.TryGetValue(name, out ConfigEntry<bool> option))
            {
                // Through Config.Bind, so a switch typed into the config file before this type
                // was ever seen keeps its value instead of being written over with the default.
                option = _config.Bind(
                    "Spawners",
                    name,
                    true,
                    new ConfigDescription(
                        "Apply the mod to the spawners named this: their attempt count, spawn "
                            + "interval, spawn timer tick, creature limit, forced points, zone "
                            + "capture, attempt logs and hover. Off leaves them exactly as the "
                            + "game runs them without the mod, their timer tick included."
                    )
                );
                _options[name] = option;
            }

            return option.Value;
        }
    }
}

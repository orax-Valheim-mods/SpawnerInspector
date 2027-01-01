using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SpawnerInspector
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    internal class SpawnerInspector : BaseUnityPlugin
    {
        public const string PluginGUID = "orax.SpawnerInspector";
        public const string PluginName = "Spawner Inspector";
        public const string PluginVersion = "0.1.0";

        internal static ManualLogSource Log;

        // Applies or lifts every patch and overlay at once, so the mod can be switched off without
        // a restart and the game runs exactly as it would unmodded.
        internal static ConfigEntry<bool> Enabled;

        internal static ConfigEntry<bool> BlockSpawns;
        internal static ConfigEntry<int> SpawnAttempts;
        internal static ConfigEntry<float> SpawnInterval;
        internal static ConfigEntry<int> MaxCreatures;
        internal static ConfigEntry<float> SpawnTimerTick;
        internal static ConfigEntry<string> ForcedPoints;
        internal static ConfigEntry<string> AllowedEnemies;
        internal static ConfigEntry<bool> NoCreaturePushing;
        internal static ConfigEntry<bool> RemoveDrops;
        internal static ConfigEntry<float> RemoveDropsInterval;
        internal static ConfigEntry<bool> ShowBlockedLabels;
        internal static ConfigEntry<bool> ShowAcceptedLabels;
        internal static ConfigEntry<bool> ShowOpenAreas;
        internal static ConfigEntry<bool> ShowBlockedAreas;
        internal static ConfigEntry<bool> ShowNoGroundAreas;
        internal static ConfigEntry<bool> ShowBurnAreas;
        internal static ConfigEntry<bool> ShowCreatureBurnAreas;
        internal static ConfigEntry<bool> ShowShelterAreas;
        internal static ConfigEntry<string> ShelterCreaturePrefab;
        internal static ConfigEntry<float> OverlayOffsetY;
        internal static ConfigEntry<HeightMode> OverlayHeight;

        internal static ConfigEntry<bool> ShowPointMarkers;
        internal static ConfigEntry<bool> ShowPointLines;
        internal static ConfigEntry<bool> ShowBlockedPointMarkers;
        internal static ConfigEntry<bool> ShowBlockedPointLines;
        internal static ConfigEntry<bool> ShowAcceptedPointMarkers;
        internal static ConfigEntry<bool> ShowAcceptedPointLines;
        internal static ConfigEntry<bool> ShowOpenBeams;
        internal static ConfigEntry<bool> ShowBlockedBeams;
        internal static ConfigEntry<bool> ShowNoGroundBeams;
        internal static ConfigEntry<bool> ShowShelterBeams;

        internal static ConfigEntry<bool> ShowDigDepth;
        internal static ConfigEntry<string> SpawnPointLine;
        internal static ConfigEntry<string> SpawnZoneLine;
        internal static ConfigEntry<int> HeaderFontSize;
        internal static ConfigEntry<int> HoverFontSize;
        internal static ConfigEntry<int> HeaderX;
        internal static ConfigEntry<int> HeaderY;
        internal static ConfigEntry<int> HoverX;
        internal static ConfigEntry<int> HoverY;
        internal static ConfigEntry<string> PiecePrefab;
        internal static ConfigEntry<float> PieceOffsetX;
        internal static ConfigEntry<float> PieceOffsetY;
        internal static ConfigEntry<float> PieceOffsetZ;
        internal static ConfigEntry<int> PieceButtonX;
        internal static ConfigEntry<int> PieceButtonY;
        internal static ConfigEntry<int> PieceButtonFontSize;
        internal static ConfigEntry<string> PieceButtonText;
        internal static ConfigEntry<bool> BeCreature;
        internal static ConfigEntry<string> PlayerCreaturePrefab;
        internal static ConfigEntry<bool> LogAttemptedPoints;
        internal static ConfigEntry<bool> LogBlockedPoints;
        internal static ConfigEntry<bool> LogAcceptedPoint;
        internal static ConfigEntry<bool> LogSettings;
        internal static ConfigEntry<bool> LogSpawns;
        internal static ConfigEntry<bool> LogFailures;
        internal static ConfigEntry<bool> LogDrops;
        internal static ConfigEntry<bool> LogCapture;
        internal static ConfigEntry<bool> LogShelterPockets;
        internal static ConfigEntry<bool> LogHover;

        private Harmony _harmony;

        // Every component that follows the switch: the four overlays and the drop sweeper.
        private GameObject[] _objects;

        private void Awake()
        {
            Log = base.Logger;
            Log.LogInfo("Spawner Inspector has landed");

            Enabled = Config.Bind(
                "General",
                "Enable",
                true,
                new ConfigDescription(
                    "Apply the mod: the spawn attempts, the spawn zone overlay and their logs. "
                        + "Off lifts every patch and hides every overlay, so the game runs "
                        + "unmodded."
                )
            );

            // What reaches LogOutput.log, by kind: a session read for one of them (the spawn
            // points, the capture summary, the shelter pockets, the hover label) can drop the
            // others instead of scrolling past them. A failed spawn is a warning of its own
            // kind and has its own switch; the other warnings and errors always print, since
            // they name something that does not work.
            LogSettings = Config.Bind(
                "Log",
                "Log settings",
                true,
                new ConfigDescription(
                    "Write what each setting means at startup and whenever it changes: the "
                        + "attempt count, blocked spawns, the interval, the forced points, the "
                        + "allowed enemies, the drop sweep and the creature body."
                )
            );
            LogSpawns = Config.Bind(
                "Log",
                "Log spawns",
                true,
                new ConfigDescription(
                    "Log each spawn a spawner makes, with the point it used, and the forced "
                        + "points a spawner applies. A failed spawn is written as a warning "
                        + "under 'Log failed spawns' instead."
                )
            );
            LogFailures = Config.Bind(
                "Log",
                "Log failed spawns",
                true,
                new ConfigDescription(
                    "Log each spawn attempt a spawner could not make, as a warning: the "
                        + "check that refused it and the open areas of its spawn zone. Off "
                        + "keeps the reason in the overlay's spawn point line without writing "
                        + "it to the log."
                )
            );
            LogCapture = Config.Bind(
                "Log",
                "Log spawn zone capture",
                true,
                new ConfigDescription(
                    "Log what each capture of the spawn zone found: the burn zones and fire "
                        + "damage, the shelter report and the spot the player stands on."
                )
            );
            LogShelterPockets = Config.Bind(
                "Log",
                "Log shelter pockets",
                true,
                new ConfigDescription(
                    "Log one line per sheltered pocket, with its surface, the box its outline "
                        + "spans and its farthest point from the spawner. The shelter report "
                        + "keeps its counts and areas either way."
                )
            );
            LogHover = Config.Bind(
                "Log",
                "Log hover label",
                true,
                new ConfigDescription(
                    "Log the label the cursor lands on, once per change, and the free area "
                        + "the game's block ray names under it."
                )
            );
            LogDrops = Config.Bind(
                "Log",
                "Log removed drops",
                true,
                new ConfigDescription(
                    "Log each sweep of 'Remove drops' that removed something, with the "
                        + "number of item drops removed. A sweep that removed nothing logs "
                        + "nothing either way."
                )
            );
            LogAttemptedPoints = Config.Bind(
                "Log",
                "Log attempted spawn points",
                true,
                new ConfigDescription(
                    "Log the coordinates of every spawn point FindSpawnPoint tries, with the "
                        + "check each one reached."
                )
            );
            LogBlockedPoints = Config.Bind(
                "Log",
                "Log blocked spawn points",
                true,
                new ConfigDescription(
                    "List the blocked points in the attempted spawn points line. The failure "
                        + "message keeps its blocked count either way."
                )
            );
            LogAcceptedPoint = Config.Bind(
                "Log",
                "Log accepted spawn point",
                true,
                new ConfigDescription("List the accepted point in the attempted spawn points line.")
            );

            // Read from the game's own method before anything is patched, so -1 can hand that
            // very number back instead of a count written here, which a game update would make
            // wrong.
            SpawnAttemptsPatch.Bind();

            // -1 by default: the setting only overrides the count when it is given a real one.
            SpawnAttempts = Config.Bind(
                "Spawn",
                "FindSpawnPoint attempts",
                -1,
                new ConfigDescription(
                    "How many candidate points SpawnArea.FindSpawnPoint tests before giving up. "
                        + "-1 leaves the count the game itself carries untouched, whatever this "
                        + "game version or spawner uses; 0 tests none at all, which stops the "
                        + "spawner from spawning.",
                    new AcceptableValueRange<int>(-1, 100000)
                )
            );
            SpawnAttempts.SettingChanged += (_, _) => LogAttempts();
            LogAttempts();

            void LogAttempts()
            {
                int value = SpawnAttempts.Value;
                int vanilla = SpawnAttemptsPatch.VanillaTries;

                if (value < 0)
                {
                    Write(
                        LogSettings,
                        vanilla > 0
                            ? $"FindSpawnPoint attempts: {value} (the game's own {vanilla})"
                            : $"FindSpawnPoint attempts: {value} (the game's own count, which "
                                + "could not be read)"
                    );

                    return;
                }

                string note = value == 0 ? " (no attempt, nothing spawns)" : "";

                Write(LogSettings, $"FindSpawnPoint attempts: {value}{note}");
            }

            // Checked, it stands for an attempt count of 0 and overrides the setting above, so
            // one switch stops every spawner the mod applies to without editing the count.
            BlockSpawns = Config.Bind(
                "Spawn",
                "Block spawns",
                false,
                new ConfigDescription(
                    "Stop the spawners from spawning: checked, every attempt runs as if "
                        + "'FindSpawnPoint attempts' were 0, which this overrides. Forced "
                        + "spawn points keep applying, since they do not use the attempt "
                        + "count."
                )
            );
            BlockSpawns.SettingChanged += (_, _) => LogBlockSpawns();
            LogBlockSpawns();

            void LogBlockSpawns() =>
                Write(
                    LogSettings,
                    BlockSpawns.Value
                        ? "Spawns blocked: on (overrides FindSpawnPoint attempts)"
                        : "Spawns blocked: off"
                );

            SpawnInterval = Config.Bind(
                "Spawn",
                "Spawn interval",
                -1f,
                new ConfigDescription(
                    "Seconds a spawner waits between two spawn attempts, e.g. 2 for one every "
                        + "two seconds. -1 leaves each spawner's own interval, whatever its "
                        + "prefab carries (6 s for a body pile, 30 s for most others, shown as "
                        + "the timer's second number under the cursor). The game checks that "
                        + "timer every 2 seconds only, adding 2 each time, so a delay fires on "
                        + "the first tick after it: the body pile's own 6 s spawns at its 8 s "
                        + "tick, and so does 6 here. Anything under 2 s spawns on every tick, "
                        + "i.e. every 2 s, unless 'Spawn timer tick' is lowered. "
                        + "Forced spawn points do not bypass the interval.",
                    new AcceptableValueRange<float>(-1f, 3600f)
                )
            );
            SpawnInterval.SettingChanged += (_, _) => LogSpawnInterval();
            LogSpawnInterval();

            void LogSpawnInterval() =>
                Write(
                    LogSettings,
                    SpawnInterval.Value < 0f
                        ? "Spawn interval: -1 (each spawner's own)"
                        : $"Spawn interval: {SpawnInterval.Value} s"
                );

            // How many creatures a spawner may keep: its own two limits, the near one and the far
            // one, are both set to this number, so the count that stops it is the one asked for.
            MaxCreatures = Config.Bind(
                "Spawn",
                "Maximum creatures",
                -1,
                new ConfigDescription(
                    "How many creatures a spawner may keep before it stops spawning, 1 to 100. "
                        + "Both of its own limits are set to that number: the creatures counted "
                        + "within its near radius, and those counted in the whole area, so "
                        + "reaching it near the spawner stops it first. -1 (the default) leaves "
                        + "each spawner's own limits, 2 or 3 near it and 20 or 100 in the area, "
                        + "as its prefab carries them. Both are shown under the cursor as 'Near "
                        + "limit' and 'Far limit'. A type switched off in Spawners keeps its "
                        + "own limits.",
                    new AcceptableValueRange<int>(-1, 100)
                )
            );
            MaxCreatures.SettingChanged += (_, _) => LogMaxCreatures();
            LogMaxCreatures();

            void LogMaxCreatures() =>
                Write(
                    LogSettings,
                    MaxCreatures.Value < 1
                        ? "Maximum creatures: -1 (each spawner's own limits)"
                        : $"Maximum creatures: {MaxCreatures.Value} (near and far limit)"
                );

            // The other half of the interval: the game only checks its timer every 2 seconds and
            // adds 2 each time, so a delay under 2 s is unreachable until this tick changes too.
            SpawnTimerTick = Config.Bind(
                "Spawn",
                "Spawn timer tick",
                -1f,
                new ConfigDescription(
                    "Seconds between two checks of a spawner's own timer, 0.05 to 2. -1 (the "
                        + "default) keeps the game's 2 seconds, and so does any value of 0 or "
                        + "less. The game adds that same number to the timer on every check, "
                        + "so a spawn interval under 2 s only takes effect once this is "
                        + "lowered: with 0.1, the timer grows by 0.1 s and a spawner can "
                        + "really try every 0.1 s to 2 s. The spawn still comes on the first "
                        + "check after the interval, and the game makes at most one creature "
                        + "per check, so the real delay is the interval plus up to one tick, "
                        + "and at least two ticks when the two are equal. A small tick runs "
                        + "the game's own checks that many times per second for every "
                        + "spawner. A type switched off in Spawners keeps the game's 2 s.",
                    new AcceptableValueRange<float>(-1f, 2f)
                )
            );
            SpawnTimerTick.SettingChanged += (_, _) => LogSpawnTimerTick();
            LogSpawnTimerTick();

            void LogSpawnTimerTick() =>
                Write(
                    LogSettings,
                    SpawnTimerTick.Value <= 0f
                        ? "Spawn timer tick: -1 (the game's 2 s)"
                        : $"Spawn timer tick: {SpawnTimerTick.Value} s"
                );

            ForcedPoints = Config.Bind(
                "Spawn",
                "Forced spawn points",
                "",
                new ConfigDescription(
                    "World coordinates spawns are forced to, as 'x, z' pairs separated by "
                        + "semicolons, e.g. '12.3, 46.7; 14.0, 45.1'. Only points inside a "
                        + "spawner's spawn zone apply to it. When points apply, that spawner "
                        + "only tries them (no random fallback). Empty keeps the vanilla "
                        + "random search."
                )
            );
            ForcedPoints.SettingChanged += (_, _) => LogForcedPoints();
            LogForcedPoints();

            void LogForcedPoints() =>
                Write(
                    LogSettings,
                    $"Forced spawn points: "
                        + $"{ForcedSpawnPoints.Describe(ForcedSpawnPoints.Parse(ForcedPoints.Value))}"
                );
            AllowedEnemies = Config.Bind(
                "Spawn",
                "Allowed enemies",
                "",
                new ConfigDescription(
                    "The enemies a spawner may spawn, as 'Name, level' entries separated by "
                        + "semicolons, e.g. 'Greydwarf,1;Greydwarf,2' spawns only level 1 and "
                        + "2 Greydwarfs. The name is the prefab's name, as the spawner lists it "
                        + "in the game, compared without case. Listed levels are spawned as "
                        + "written, without the game's level-up roll, and an enemy that is not "
                        + "listed never spawns from the spawners that list it; a spawner with "
                        + "no listed prefab spawns nothing. Empty (the default) keeps the "
                        + "vanilla prefab and level rolls."
                )
            );
            AllowedEnemies.SettingChanged += (_, _) => LogAllowedEnemies();
            LogAllowedEnemies();

            void LogAllowedEnemies() =>
                Write(
                    LogSettings,
                    $"Allowed enemies: {SpawnPrefabFilter.Describe(SpawnPrefabFilter.Entries())}"
                );

            // A spawner samples its points without looking at the creatures already there, so two
            // of its spawns can land on top of each other and shove apart. Checked, the bodies it
            // makes ignore one another; it is a local physics setting, nothing is written to the
            // world.
            NoCreaturePushing = Config.Bind(
                "Spawn",
                "No creature pushing",
                false,
                new ConfigDescription(
                    "Stop the creatures a spawner spawns from pushing each other: their bodies "
                        + "ignore one another, so they can stand overlapping instead of being "
                        + "shoved apart. Terrain, pieces, boats and the player still collide "
                        + "with them. Local only: physics runs on the client that simulates a "
                        + "creature, so in multiplayer the bodies the server simulates keep "
                        + "pushing. Unchecked, the bodies that were paired collide again."
                )
            );
            NoCreaturePushing.SettingChanged += (_, _) => LogNoCreaturePushing();
            LogNoCreaturePushing();

            void LogNoCreaturePushing()
            {
                Write(
                    LogSettings,
                    NoCreaturePushing.Value ? "No creature pushing: on" : "No creature pushing: off"
                );

                if (!NoCreaturePushing.Value)
                    CreaturePushing.Forget();
            }

            // The game's own "removedrops" command, run on a timer: it keeps a test session from
            // filling up with the resin and eyes the spawners leave behind.
            RemoveDrops = Config.Bind(
                "Drops",
                "Remove drops",
                false,
                new ConfigDescription(
                    "Remove the item drops lying on the ground every few seconds, the way the "
                        + "game's own 'removedrops' command does: over the whole loaded area, "
                        + "keeping a fish still in the water, an item placed in a piece, and a "
                        + "drop this client does not own. Off leaves every drop alone."
                )
            );
            RemoveDropsInterval = Config.Bind(
                "Drops",
                "Remove drops interval",
                60f,
                new ConfigDescription(
                    "Seconds between two sweeps of 'Remove drops'. Only runs while it is "
                        + "checked; the countdown stops while the game is paused.",
                    new AcceptableValueRange<float>(1f, 3600f)
                )
            );
            RemoveDrops.SettingChanged += (_, _) => LogRemoveDrops();
            RemoveDropsInterval.SettingChanged += (_, _) => LogRemoveDrops();
            LogRemoveDrops();

            void LogRemoveDrops() =>
                Write(
                    LogSettings,
                    RemoveDrops.Value
                        ? $"Remove drops: on, every {RemoveDropsInterval.Value} s"
                        : "Remove drops: off"
                );
            SpawnPrefabFilter.SelfCheck();
            ForcedSpawnPoints.SelfCheck();
            SpawnZoneHud.SelfCheck();
            SpawnZoneRegions.SelfCheck();
            SpawnZoneShelter.SelfCheck();

            ShowOpenAreas = Config.Bind(
                "Areas",
                "Show open areas",
                true,
                new ConfigDescription("Paint the ground inside the spawn zone a spawn can land on.")
            );
            ShowBlockedAreas = Config.Bind(
                "Areas",
                "Show blocked areas",
                true,
                new ConfigDescription(
                    "Paint the ground an object blocks, and outline each blocking footprint."
                )
            );
            ShowNoGroundAreas = Config.Bind(
                "Areas",
                "Show no-ground areas",
                true,
                new ConfigDescription(
                    "Paint the ground the terrain stands above, and outline each such region."
                )
            );

            ShowBurnAreas = Config.Bind(
                "Areas",
                "Show burn areas",
                false,
                new ConfigDescription(
                    "Paint the ground a lit fire would set a creature on fire on, and outline "
                        + "the reach of each burning fire; a fire that is out is drawn in its own "
                        + "colour."
                )
            );

            // The same fires, fitted against the collider of a creature a spawner brings in: the
            // ground a body standing there would burn on, which is wider than the flame's own
            // reach. The green it leaves is the ground a spawn can land on out of every fire.
            ShowCreatureBurnAreas = Config.Bind(
                "Areas",
                "Show creature burn areas",
                true,
                new ConfigDescription(
                    "Paint the ground where a lit fire would burn the creature named below "
                        + "standing on it, and cut it out of the open area, so the green left is "
                        + "the ground a spawned creature would be sheltered from every fire on. "
                        + "The sheltered layer narrows that further to the ground its body also "
                        + "fits on. Fires do not block a spawn, so only the drawing changes."
                )
            );
            // The ground that layer leaves: the open area no burning volume reaches the creature
            // on and no piece at its own height crowds, painted in a colour of its own so every
            // sheltered beam falls on a visible area.
            ShowShelterAreas = Config.Bind(
                "Areas",
                "Show sheltered areas",
                true,
                new ConfigDescription(
                    "Paint the ground inside the open area no lit fire would reach the creature "
                        + "on and where its body fits between the pieces standing at its own "
                        + "height, in the 'Sheltered area' colour with its own outline. It takes "
                        + "the place of the green it is a part of, which comes back when this is "
                        + "unchecked; a spawn can land there either way."
                )
            );
            ShelterCreaturePrefab = Config.Bind(
                "Areas",
                "Shelter creature prefab",
                "Greydwarf",
                new ConfigDescription(
                    "Creature whose body is fitted against the fires, e.g. 'Greydwarf' or "
                        + "'Greydwarf_Elite': its prefab's root colliders give the width and height "
                        + "the burning volumes are checked against, which is the volume the game "
                        + "hits a real creature with. A name this game version does not have is "
                        + "logged as a warning and no fire is checked against a body."
                )
            );

            OverlayOffsetY = Config.Bind(
                "Areas",
                "Overlay offset Y",
                0f,
                new ConfigDescription(
                    "Lift or sink the whole overlay, in metres, from the height it is drawn at "
                        + "(the floor under the spawner, plus its own 0.15 m so it does not sink "
                        + "into it). 0 keeps that height: a positive value raises "
                        + "the fill, the contours, the beams and the hover's own plane together, "
                        + "which is what a floor above uneven ground needs.",
                    new AcceptableValueRange<float>(-1000f, 1000f)
                )
            );

            // The whole overlay is one flat plane: this setting says where its height comes from,
            // and it is read at each capture so an edited value applies to the next attempt.
            OverlayHeight = Config.Bind(
                "Areas",
                "Draw at height",
                HeightMode.Terrain,
                new ConfigDescription(
                    "Where the whole overlay is drawn. Player: every outline sits at the "
                        + "player's lowest point, so a zone covered by a built floor or a roof "
                        + "stays readable from where he stands. Terrain: on the ground under the "
                        + "spawner. Spawner: at the spawner's own height. Lowest structure: on "
                        + "the lowest built piece standing in the spawner's column, i.e. the "
                        + "floor under it. Highest structure: on the highest one, i.e. the roof "
                        + "over it. Rocks and the terrain are not structures, so a column with no "
                        + "built piece falls back to the highest solid the game finds there. The "
                        + "plane is read at each capture, so it follows the player and the "
                        + "spawner between two attempts."
                )
            );

            ShowBlockedLabels = Config.Bind(
                "Labels",
                "Show blocked point labels",
                true,
                new ConfigDescription("Draw the '#N blocked' labels of the spawn point overlay.")
            );
            ShowAcceptedLabels = Config.Bind(
                "Labels",
                "Show accepted point label",
                true,
                new ConfigDescription("Draw the '#N accepted' label of the spawn point overlay.")
            );
            ShowPointMarkers = Config.Bind(
                "Points",
                "Show point markers",
                true,
                new ConfigDescription(
                    "Draw the colored squares of the points that are neither blocked nor accepted."
                )
            );
            ShowPointLines = Config.Bind(
                "Points",
                "Show point lines",
                true,
                new ConfigDescription(
                    "Draw the lines to the points that are neither blocked nor accepted."
                )
            );
            ShowBlockedPointMarkers = Config.Bind(
                "Points",
                "Show blocked point markers",
                true,
                new ConfigDescription("Draw the colored squares of the blocked points.")
            );
            ShowBlockedPointLines = Config.Bind(
                "Points",
                "Show blocked point lines",
                true,
                new ConfigDescription("Draw the lines from the spawner to the blocked points.")
            );
            ShowAcceptedPointMarkers = Config.Bind(
                "Points",
                "Show accepted point markers",
                true,
                new ConfigDescription("Draw the square of the accepted point.")
            );
            ShowAcceptedPointLines = Config.Bind(
                "Points",
                "Show accepted point lines",
                true,
                new ConfigDescription("Draw the line from the spawner to the accepted point.")
            );
            ShowOpenBeams = Config.Bind(
                "Beams",
                "Show open area beams",
                true,
                new ConfigDescription(
                    "Draw the vertical beam through the middle of each open area of the spawn "
                        + "zone overlay."
                )
            );
            ShowBlockedBeams = Config.Bind(
                "Beams",
                "Show blocked area beams",
                true,
                new ConfigDescription(
                    "Draw the vertical beam through the middle of each area an object blocks."
                )
            );
            ShowNoGroundBeams = Config.Bind(
                "Beams",
                "Show no-ground area beams",
                true,
                new ConfigDescription(
                    "Draw the vertical beam through the middle of each area the terrain covers."
                )
            );
            ShowShelterBeams = Config.Bind(
                "Beams",
                "Show sheltered area beams",
                true,
                new ConfigDescription(
                    "Draw the vertical beam through the middle of each open area a spawned "
                        + "creature would be out of every fire's reach on, which is the ground "
                        + "the overlay leaves green while 'Show creature burn areas' is checked."
                )
            );

            ShowDigDepth = Config.Bind(
                "Text",
                "Show dig depth label",
                false,
                new ConfigDescription(
                    "Show how deep the terrain is dug under the cursor, as a label next to it. "
                        + "Off draws no label at all."
                )
            );

            SpawnPointLine = Config.Bind(
                "Text",
                "Spawn point line",
                "FindSpawnPoint:{reason}{tried} tried  |  no ground {no_ground}  |  "
                    + "blocked {blocked}  |  ground ok {grounded}  |  {result}  |  "
                    + "spawns {spawns}",
                new ConfigDescription(
                    "Text of the summary line drawn over the spawn point attempts. A "
                        + "placeholder is a name in braces, replaced by its value: {tried}, "
                        + "{no_ground}, {blocked}, {grounded}, {result} (the outcome, "
                        + "'ACCEPTED #N', 'no valid point', or 'not tried' when the creature "
                        + "limits refused the attempt before it drew a point) and {reason} (why "
                        + "the last attempt could not spawn, in parentheses and followed by "
                        + "'  |  ' so it reads right after the label, empty when it could "
                        + "spawn). The session tallies have "
                        + "{spawns} (accepted out of all attempts, e.g. '5/10 (50%)'), "
                        + "{spawns_accepted}, {spawns_blocked} and {spawns_odds} (per cent); "
                        + "each spawner keeps its own tally of its attempts since the game "
                        + "started, and these are not saved. "
                        + "A number takes a format after a colon, e.g. {tried:00}; an unknown "
                        + "name is drawn as written. Write \\n for a line break."
                )
            );
            SpawnZoneLine = Config.Bind(
                "Text",
                "Spawn zone line",
                "Spawn zone: Ã˜ {zone:F1} m, flat at Y {Y:F1}  |  "
                    + "{objects} blocking object(s)  |  "
                    + "{blocked_areas} blocked area(s), {open_areas} open area(s)  |  "
                    + "{no_ground_regions} no-ground region(s)  |  "
                    + "{blocked_area:F1} mÂ² blocked, {no_ground_area:F1} mÂ² no-ground, "
                    + "{accepted_area:F1} mÂ² accepted \\nsheltered: {sheltered_areas} area(s), "
                    + "{sheltered_area:F1} mÂ² ({sheltered_per_try:F1}% per try)  |  per try: "
                    + "{blocked_per_try:F1}% blocked, {accepted_per_try:F1}% accepted  |  "
                    + "{tries} tries: {blocked_odds:F1}% blocked, {accepted_odds:F1}% accepted",
                new ConfigDescription(
                    "Text of the summary line drawn under the spawn point line. Placeholders: "
                        + "{zone} (diameter in m), {Y} (the disc's plane height), {objects}, "
                        + "{blocked_areas}, {open_areas}, {no_ground_regions}, {blocked_area}, "
                        + "{no_ground_area} and {accepted_area} (mÂ²), {blocked_per_try}, "
                        + "{accepted_per_try}, {blocked_odds} and {accepted_odds} (per cent), "
                        + "{tries}, {sheltered_areas} (areas of open ground no fire reaches the "
                        + "creature on and its body fits in), {sheltered_area} (mÂ²) and "
                        + "{creature_burn_area} (mÂ² the "
                        + "fires would burn the creature on), {sheltered_per_try} (per cent; the "
                        + "three sheltered values read 'n/a' when no creature could be read). "
                        + "A number takes a format after a colon, e.g. {zone:F1}; an "
                        + "unknown name is drawn as written. Write \\n for a line break."
                )
            );
            // Checked against the values each line provides, so a default that names a value it
            // does not have is logged at startup instead of drawn as braces.
            HudHeader.SelfCheck();

            HeaderFontSize = Config.Bind(
                "Text",
                "Header font size",
                13,
                new ConfigDescription(
                    "Font size of the two summary lines at the top of the overlay; their text is "
                        + "the two settings above.",
                    new AcceptableValueRange<int>(8, 48)
                )
            );
            HoverFontSize = Config.Bind(
                "Text",
                "Hover label font size",
                13,
                new ConfigDescription(
                    "Size of the label naming the area the cursor is over.",
                    new AcceptableValueRange<int>(8, 48)
                )
            );
            HeaderX = Config.Bind(
                "Text",
                "Header position X",
                12,
                new ConfigDescription(
                    "Left edge of the overlay's summary lines, in screen pixels from the left.",
                    new AcceptableValueRange<int>(-4000, 4000)
                )
            );
            HeaderY = Config.Bind(
                "Text",
                "Header position Y",
                12,
                new ConfigDescription(
                    "Top edge of the first summary line, in screen pixels from the top. The zone "
                        + "line follows the spawn point line under it.",
                    new AcceptableValueRange<int>(-4000, 4000)
                )
            );
            HoverX = Config.Bind(
                "Text",
                "Hover label position X",
                12,
                new ConfigDescription(
                    "Left edge of the label naming the area under the cursor, in screen pixels "
                        + "from the screen centre.",
                    new AcceptableValueRange<int>(-4000, 4000)
                )
            );
            HoverY = Config.Bind(
                "Text",
                "Hover label position Y",
                48,
                new ConfigDescription(
                    "Top edge of that label, in screen pixels from the screen centre. It stays "
                        + "fixed while the cursor moves, so only its text changes.",
                    new AcceptableValueRange<int>(-4000, 4000)
                )
            );

            PiecePrefab = Config.Bind(
                "Piece",
                "Piece prefab",
                "wood_pole2",
                new ConfigDescription(
                    "Prefab the button creates at the centre of the spawner, e.g. 'wood_pole2' "
                        + "or 'wood_beam'. A name the game does not know logs a warning and "
                        + "creates nothing."
                )
            );
            PieceOffsetX = Config.Bind(
                "Piece",
                "Offset X",
                0f,
                new ConfigDescription(
                    "Offset the piece is created at from the spawner's own (x, z), in metres "
                        + "along the world axes. The terrain height is read at the offset spot, "
                        + "so the piece follows the ground it is moved over.",
                    new AcceptableValueRange<float>(-1000f, 1000f)
                )
            );
            PieceOffsetY = Config.Bind(
                "Piece",
                "Offset Y",
                1f,
                new ConfigDescription(
                    "Offset above the terrain, in metres: 1 lifts the piece a metre off the "
                        + "ground, 0 stands it on it and a negative value sinks it into it.",
                    new AcceptableValueRange<float>(-1000f, 1000f)
                )
            );
            PieceOffsetZ = Config.Bind(
                "Piece",
                "Offset Z",
                0f,
                new ConfigDescription(
                    "Offset the piece is created at from the spawner's own (x, z), in metres "
                        + "along the world axes. The terrain height is read at the offset spot, "
                        + "so the piece follows the ground it is moved over.",
                    new AcceptableValueRange<float>(-1000f, 1000f)
                )
            );
            PieceButtonX = Config.Bind(
                "Piece",
                "Button position X",
                12,
                new ConfigDescription(
                    "Left edge of the button that creates the piece, in screen pixels from the "
                        + "left.",
                    new AcceptableValueRange<int>(-4000, 4000)
                )
            );
            PieceButtonY = Config.Bind(
                "Piece",
                "Button position Y",
                350,
                new ConfigDescription(
                    "Top edge of that button, in screen pixels from the top.",
                    new AcceptableValueRange<int>(-4000, 4000)
                )
            );
            PieceButtonText = Config.Bind(
                "Piece",
                "Button text",
                "Create {prefab} at the spawner centrer",
                new ConfigDescription(
                    "Text of the button that creates the piece. {prefab} is replaced by the "
                        + "prefab's name, so the label follows 'Piece prefab'; any other braces "
                        + "are drawn as written."
                )
            );
            PieceButtonFontSize = Config.Bind(
                "Piece",
                "Button font size",
                13,
                new ConfigDescription(
                    "Font size of the button's label. The button grows to fit it, from its own "
                        + "180 by 22 pixels.",
                    new AcceptableValueRange<int>(8, 48)
                )
            );

            // The player's own body, swapped for a creature's so the fires around a spawner can
            // be checked against the volume a spawned creature has. Local only: the player
            // object, its layer, its controls and its position stay the player's.
            PlayerCreaturePrefab = Config.Bind(
                "Player",
                "Creature prefab",
                "Greydwarf",
                new ConfigDescription(
                    "Creature whose body and collider the player wears while 'Be a creature' is "
                        + "checked, e.g. 'Greydwarf' or 'Greydwarf_Elite'. The collider is copied "
                        + "from the prefab's root, which is the volume the game hits a real "
                        + "creature with. A name this game version does not have is logged as a "
                        + "warning and the player keeps his own body."
                )
            );
            PlayerCreaturePrefab.SettingChanged += (_, _) => LogBeCreature();

            BeCreature = Config.Bind(
                "Player",
                "Be a creature",
                false,
                new ConfigDescription(
                    "Draw the local player as the creature above and give him its collider, so a "
                        + "fire's reach can be checked against the volume a creature spawned by a "
                        + "spawner really has. The player keeps his own object, layer, "
                        + "rigidbody, controls and position: only this client's rendering and "
                        + "collider change, and nothing is sent over the network. Unchecked, the "
                        + "viking and his own capsule are back."
                )
            );
            BeCreature.SettingChanged += (_, _) => LogBeCreature();
            LogBeCreature();

            void LogBeCreature() =>
                Write(
                    LogSettings,
                    BeCreature.Value
                        ? $"Be a creature: on ({PlayerCreaturePrefab.Value})"
                        : "Be a creature: off"
                );

            SpawnZoneColors.Bind(Config);
            SpawnerTypes.Bind(Config);

            _harmony = new Harmony(PluginGUID);
            Apply();
            Enabled.SettingChanged += (_, _) => Apply();
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            DestroyObjects();
        }

        // Both halves of the mod follow the switch together: an overlay left drawing with its
        // patches removed would show stale captures, and a patch left in place would keep
        // rewriting the game's own logic.
        private void Apply()
        {
            DestroyObjects();

            if (!Enabled.Value)
            {
                _harmony?.UnpatchSelf();
                // No attempt runs with the patches lifted, so the bodies paired by the setting are
                // left to collide again rather than stay ignored for the rest of the session.
                CreaturePushing.Forget();
                SpawnTickPatch.Forget();
                Log.LogInfo("Spawner Inspector is disabled: nothing patched, nothing drawn.");

                return;
            }

            _harmony?.PatchAll();

            _objects = new[]
            {
                CreateBehaviour<DigDepthHud>("DigDepthHud"),
                CreateBehaviour<HudHeader>("HudHeader"),
                CreateBehaviour<SpawnZoneHud>("SpawnZoneHud"),
                CreateBehaviour<SpawnPointDebugHud>("SpawnPointDebugHud"),
                CreateBehaviour<DropCleanup>("DropCleanup"),
                CreateBehaviour<PieceButton>("PieceButton"),
                CreateBehaviour<PlayerBody>("PlayerBody"),
            };

            Log.LogInfo("Spawner Inspector is enabled: patched and drawing.");
        }

        private void DestroyObjects()
        {
            if (_objects == null)
                return;

            foreach (GameObject obj in _objects)
            {
                if (obj != null)
                {
                    UnityEngine.Object.Destroy(obj);
                }
            }

            _objects = null;
        }

        // One log line of a kind: the setting above it decides whether it is written at all, so
        // a session can keep the log to the lines it is read for. A line written before that
        // setting exists (the first startup echoes) passes no gate and is always written.
        internal static void Write(ConfigEntry<bool> enabled, string text)
        {
            if (Log == null || (enabled != null && !enabled.Value))
                return;

            Log.LogInfo(text);
        }

        // The same gate for a line written as a warning, e.g. a failed spawn: the setting keeps
        // it out of the log while the rest of the warning kind stays ungated.
        internal static void WriteWarning(ConfigEntry<bool> enabled, string text)
        {
            if (Log == null || (enabled != null && !enabled.Value))
                return;

            Log.LogWarning(text);
        }

        // A component that follows the switch: destroyed with the mod and created again when it
        // is turned back on.
        private static GameObject CreateBehaviour<T>(string name)
            where T : MonoBehaviour
        {
            GameObject obj = new GameObject(name);
            obj.AddComponent<T>();
            UnityEngine.Object.DontDestroyOnLoad(obj);

            return obj;
        }
    }
}

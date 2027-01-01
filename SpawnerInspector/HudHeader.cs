using System.Collections.Generic;
using UnityEngine;

namespace SpawnerInspector
{
    // The summary lines of the two overlays, drawn as one block: what the last FindSpawnPoint call
    // tried, and the shape of the zone it drew from. The two HUDs used to place their own line at
    // its own anchor, so the lines drifted apart whenever one of the texts was moved or resized.
    // Each line is still shown on its own data's lifetime, so a fresh trace with an older map keeps
    // its line, and the block starts at Header position whether one line or both are drawn.
    // A line template may hold `\n` breaks, so the block measures what it drew rather than
    // assuming one line each.
    internal class HudHeader : MonoBehaviour
    {
        private HudPainter _draw;
        private GUIStyle _header;
        private int _fontSize;

        private void Awake()
        {
            _draw = new HudPainter();
        }

        private void OnDestroy()
        {
            _draw?.Dispose();
            _draw = null;
        }

        private void OnGUI()
        {
            // Only the Repaint event draws; the Layout event would repeat the same work for
            // nothing.
            if (Event.current.type != EventType.Repaint)
                return;

            bool hasTrace = SpawnPointTrace.TryGetRecent(
                HudPainter.MarkerLifetime,
                out var points,
                out float traceAge
            );
            bool hasZone = SpawnZoneMap.TryGetRecent(HudPainter.MarkerLifetime, out float zoneAge);

            if (!hasTrace && !hasZone)
                return;

            if (_header == null || _fontSize != SpawnerInspector.HeaderFontSize.Value)
            {
                _fontSize = SpawnerInspector.HeaderFontSize.Value;
                _header = HudPainter.CreateLabelStyle(_fontSize, TextAnchor.UpperLeft);
                _header.fontStyle = FontStyle.Bold;
            }

            // Assigned every frame, so a colour edited in the config applies on the next one.
            _header.normal.textColor = SpawnZoneColors.Header.Value;

            var position = new Vector2(
                SpawnerInspector.HeaderX.Value,
                SpawnerInspector.HeaderY.Value
            );

            if (hasTrace)
            {
                float height = _draw.DrawLabel(
                    _header,
                    position,
                    TraceLine(points),
                    HudPainter.Fade(traceAge)
                );

                // The line may have been given a break, so the zone line steps past every one of
                // its lines instead of a single line height.
                position.y += Mathf.Max(_header.lineHeight, height);
            }

            if (hasZone)
            {
                _draw.DrawLabel(_header, position, ZoneLine(), HudPainter.Fade(zoneAge));
            }
        }

        private static string TraceLine(List<SpawnPointTrace.Point> points)
        {
            return HeaderText.Format(
                SpawnerInspector.SpawnPointLine.Value,
                TraceValues(SpawnPointTrace.Count(points))
            );
        }

        private static Dictionary<string, object> TraceValues(SpawnPointTrace.Counts counts)
        {
            // The tally of the spawner this trace belongs to, so the line totals its own spawner
            // and not every spawner the game has run.
            SpawnCounter.Tally tally = SpawnCounter.For(SpawnPointTrace.Spawner);

            // An attempt the creature limits refused never reached FindSpawnPoint, so its counts
            // are empty because nothing was tried, not because every point failed: saying "no
            // valid point" would blame the ground for a refusal that happened before the draw.
            bool refusedEarly = SpawnPointTrace.Failure != null && !SpawnPointTrace.Sampled;

            string result;
            if (refusedEarly)
                result = "not tried";
            else if (counts.AcceptedIndex > 0)
                result = "ACCEPTED #" + counts.AcceptedIndex;
            else
                result = "no valid point";

            return new Dictionary<string, object>
            {
                { "tried", counts.Tried },
                { "no_ground", counts.NoGround },
                { "blocked", counts.Blocked },
                { "grounded", counts.Grounded },
                { "result", result },
                // Why the last attempt could not spawn, in parentheses and followed by the
                // separator that lets it sit right after the line's label: the reason is a note
                // on the label, not one of the counts beside it. It is empty when the spawn was
                // possible, so the counts follow the label as they always did.
                {
                    "reason",
                    SpawnPointTrace.Failure == null ? "" : " (" + SpawnPointTrace.Failure + ")  |  "
                },
                // That spawner's session tallies, which outlive this one trace and survive a
                // world reload.
                { "spawns", tally.Describe() },
                { "spawns_accepted", tally.Accepted },
                { "spawns_blocked", tally.Blocked },
                { "spawns_odds", tally.AcceptedShare * 100f },
            };
        }

        // The attempts `SpawnArea.FindSpawnPoint` makes: it draws a point up to this many times
        // and keeps the first one the game accepts, so the spawner only fails when every draw
        // lands on ground it rejects. The count is the one the patched loop asks for, which is
        // the setting or the game's own count, so an edited setting moves the odds with it. A
        // header formats itself before any zone exists, where there is no spawner to ask, and the
        // game's own count is the one that would run then.
        private static int Tries =>
            SpawnZoneMap.Spawner == null
                ? SpawnAttemptsPatch.VanillaTries
                : SpawnAttemptsPatch.AttemptsFor(SpawnZoneMap.Spawner);

        private static string ZoneLine()
        {
            return HeaderText.Format(SpawnerInspector.SpawnZoneLine.Value, ZoneValues());
        }

        // The values a zone line can name. The odds of a draw landing in each kind of ground are
        // shares of the disc: the chances are compared to their own total rather than to the
        // disc's nominal area, which the grid only fills to within a cell. They are not the
        // surfaces' own shares, though: the game picks a draw's angle and radius each on their
        // own, so the draws crowd the middle of the disc and ground there is likelier than its
        // surface says. SpawnZoneRegions weighs every cell by how often that radius lands in it.
        private static Dictionary<string, object> ZoneValues()
        {
            float blocked = SpawnZoneMap.BlockedArea;
            float noGround = SpawnZoneMap.NoGroundArea;
            float accepted = SpawnZoneMap.AcceptedArea;
            float blockedShare = SpawnZoneMap.BlockedChance;
            float acceptedShare = SpawnZoneMap.AcceptedChance;

            // The draws are independent, so at least one of them is accepted when the opposite
            // happens for none: one minus the chance every single draw is rejected. That is the
            // spawner's real odds; "blocked" here is the complement, no draw left a spawn, and the
            // m² figures beside it split the causes.
            float acceptedOdds = 1f - Mathf.Pow(1f - acceptedShare, Tries);
            float blockedOdds = 1f - acceptedOdds;

            return new Dictionary<string, object>
            {
                { "zone", SpawnZoneMap.Radius * 2f },
                { "Y", SpawnZoneMap.Height },
                { "objects", SpawnZoneMap.ObstacleCount },
                { "blocked_areas", SpawnZoneMap.BlockedRegions },
                { "open_areas", SpawnZoneMap.FreeRegions },
                { "no_ground_regions", SpawnZoneMap.NoGroundCount },
                { "blocked_area", blocked },
                { "no_ground_area", noGround },
                { "accepted_area", accepted },
                // The shelter of the spawner, counted on the same grid: how much of the open
                // ground no burning volume reaches a creature body on. A creature the game could
                // not read has no such ground to speak of, and the line says so instead of
                // calling every open area sheltered.
                {
                    "sheltered_areas",
                    SpawnZoneMap.ShelterKnown ? (object)SpawnZoneMap.ShelterRegions : "n/a"
                },
                {
                    "sheltered_area",
                    SpawnZoneMap.ShelterKnown ? (object)SpawnZoneMap.ShelteredArea : "n/a"
                },
                {
                    "sheltered_per_try",
                    SpawnZoneMap.ShelterKnown
                        ? (object)(SpawnZoneMap.ShelteredChance * 100f)
                        : "n/a"
                },
                {
                    "creature_burn_area",
                    SpawnZoneMap.ShelterKnown ? (object)SpawnZoneMap.CreatureBurnArea : "n/a"
                },
                { "blocked_per_try", blockedShare * 100f },
                { "accepted_per_try", acceptedShare * 100f },
                { "tries", Tries },
                { "blocked_odds", blockedOdds * 100f },
                { "accepted_odds", acceptedOdds * 100f },
            };
        }

        // Run at startup with the other self-checks: a default line naming a value its own line
        // does not provide would draw its braces in the HUD, so the typo is logged instead.
        internal static void SelfCheck()
        {
            CheckLine(
                "spawn point line",
                (string)SpawnerInspector.SpawnPointLine.DefaultValue,
                TraceValues(new SpawnPointTrace.Counts())
            );
            CheckLine(
                "spawn zone line",
                (string)SpawnerInspector.SpawnZoneLine.DefaultValue,
                ZoneValues()
            );
        }

        private static void CheckLine(
            string label,
            string template,
            Dictionary<string, object> values
        )
        {
            foreach (string name in HeaderText.Placeholders(template))
            {
                if (values.ContainsKey(name))
                    continue;

                SpawnerInspector.Log.LogWarning(
                    $"The default {label} names {{{name}}}, which it has no value for, so it "
                        + "would be drawn as written."
                );
            }
        }
    }
}

# Spawn Failure Reasons

Reference for `SpawnArea.SpawnOne()` (from the decompiled game assembly) and the
`SpawnAreaSpawnOnePatch` Harmony patch in `SpawnerInspector/SpawnAreaSpawnOnePatch.cs`, which logs each
attempt of a spawner and reports the failure reason.

The attempt is logged as a single line: the outcome first — `spawner_name spawned an enemy
successfully at (363.200012, -714.200012).` or `spawner_name could not spawn an enemy:
<reason>.` — then the coordinates of the spawn zone's open areas (one `x, z` pair
per area, from `SpawnZoneMap.FreeCenters`, `none` when the zone has none), for example
`... Open areas (X, Z): (12.3000002, 46.7000008).` The spawn point comes from
`SpawnPointTrace.DescribeAccepted()` (SpawnOne does not expose it), the open areas from
`SpawnZoneMap.FreeCenters`, captured by the prefix before `FindSpawnPoint` runs. The failure line
is a warning, written only while `Log/Log failed spawns` (`BepInEx/config/orax.SpawnerInspector.cfg`, default
`true`) is checked; the reason still reaches the overlay's spawn point line either way.

Each centre is validated as printed — at full float precision, so the log hands out the very
point that was checked, however small the area — against the real `FindFloor`/`IsBlocked`
checks and the disc's radius, so every listed coordinate is one the forcing prefix accepts as
is.

`SpawnOne()` returns `false` on failure. The checks run in this exact order; the first
one that matches is the reported reason.

## Enable switch

`General/Enable` in `BepInEx/config/orax.SpawnerInspector.cfg` (default `true`) applies or lifts the whole
mod at once. `SpawnerInspector.Apply()` does both halves together, because either one alone would lie: an
overlay kept drawing with its patches removed would show stale captures, and a patch left in
place would keep rewriting the game's own logic. On, it calls `PatchAll()` and creates the four
HUD objects (`DigDepthHud`, `HudHeader`, `SpawnZoneHud`, `SpawnPointDebugHud`), the piece button
(`PieceButton`), the player's creature body (`PlayerBody`) and the drop sweeper (`DropCleanup`);
off, it calls
`UnpatchSelf()` and destroys them, so no attempt is logged, no attempt count is rewritten, no
spawn point is forced and nothing is drawn. `SettingChanged` calls the same method, so the switch
works while the game runs, without a restart; it is only read on change, so it costs nothing per
frame. The first line of the log says which state was applied.

## Per spawner type

`Spawners/<spawner name>` in `BepInEx/config/orax.SpawnerInspector.cfg` (default `true` each) applies the mod
to one spawner type, or lifts it from that type alone. The type is the spawner's own name, exactly
the one every attempt line prints, so it is copied from the log into the config as written there.

That switch does not exist before its type is met: `SpawnerTypes` (`SpawnerInspector/SpawnerTypes.cs`) binds
it the first time a spawner of that name runs, so a new key with its description is written to the
config file the first time that spawner spawns, and a switch typed in by hand before that keeps
its value (`Config.Bind` reads back a value the file already holds instead of overwriting it with
the default). Switched off, that spawner is exactly as unmodded: its attempt count, spawn interval,
spawn timer tick and creature limits stay the game's own whatever `Spawn/FindSpawnPoint attempts`,
`Spawn/Spawn interval`, `Spawn/Spawn timer tick`, `Spawn/Maximum creatures` or `Spawn/Block spawns`
says, its `UpdateSpawn` keeps the game's two-second `InvokeRepeating`, no forced point applies to
it, its zone is not captured so the overlay never paints its disc, its attempts are neither traced
nor logged, and the cursor does not name it. `General/Enable` still lifts
everything at once, on top of these switches.

## 1. Spawning is globally disabled

`SpawnSystem.m_nospawn` is true (console command `nospawn`).
Log message: `spawning is globally disabled (nospawn command)`.

## 2. Too many creatures nearby

`GetInstances()` counts creatures of the spawner's type within a radius; if
`near >= m_maxNear`, the spawn is rejected.
Log message: `too many creatures nearby (near/m_maxNear)`.

## 3. Too many creatures in the zone

Same count, but against the whole zone: if `total >= m_maxTotal`, the spawn is rejected.
Log message: `too many creatures in the area (total/m_maxTotal)`.

## 4. No prefab configured

`SelectWeightedPrefab()` returns `null`, which only happens when the spawner's
`m_prefabs` list is empty.
Log message: `no prefab configured on the spawner`.

## 5. No valid spawn point found

`FindSpawnPoint()` makes 10 random attempts inside `m_spawnRadius` and fails when
`ZoneSystem.FindFloor` finds no ground, or the spot is blocked (`ZoneSystem.IsBlocked`)
while `m_onGroundOnly` is set.
Log message: `no valid spawn point found (ground check: 10 tried, 10 no ground, 0 blocked)`.

The two checks are both column raycasts on the sampled point (verified on
`assembly_valheim.dll`):

- `FindFloor(p, out height)` raycasts from `p + Vector3.up` down 1000 m on `m_solidRayMask`
  (`Default`, `static_solid`, `Default_small`, `piece`, `terrain`, set in `ZoneSystem.Awake`)
  and reports the hit's `y`. It fails when the ground is *above* that ray, i.e. when the point
  is buried more than a metre under the terrain, or when there is nothing below it.
- `IsBlocked(p)` adds 2000 to `p.y` and raycasts 10000 m down on `m_blockRayMask` (the same
  layers without `terrain`), so it fails as soon as any object on those layers stands in the
  column.

The summary after the colon is the state of the attempts recorded by `SpawnPointTrace`
(`SpawnerInspector/SpawnPointTrace.cs`), which tells the two failures apart: everything `no ground` means
the sampled points are under the terrain, `blocked` means an object covers them.

This reason is reached by elimination in `DescribeFailure()`: its logic is random and
must not be re-run from the patch.

## 5b. No forced coordinate passed the ground check

When the `Spawn/Forced spawn points` setting names points inside the spawner's zone (see
below), `FindSpawnPoint()` skips the random loop and only tries those points. If all of
them fail the same ground/blocked checks, the log message is
`no forced coordinate passed the ground check`, followed by the coordinates and the check
that rejected each one: `no floor`, or `blocked by "<object>" (<layer>)` where the object
is named by replaying `IsBlocked`'s ray (the forcing prefix records this during the
attempt). `DescribeFailure()` detects this case by re-running
`ForcedSpawnPoints.For()`, which only parses the config and measures distances, so it
stays deterministic.

## Spawner components, and the body pile

Three unrelated components spawn creatures in the game, and only the first one is patched here:

- `SpawnArea` (`Spawner_DraugrPile`, `BonePileSpawner`, `Spawner_GreydwarfNest`, ...): a pile that keeps
  spawning on a timer for as long as it stands. No day/night setting, no global key, no group limit, and
  no player-base check.
- `CreatureSpawner` (`Spawner_Draugr`, `Spawner_Skeleton`, ...): one tracked creature with a respawn time,
  `m_spawnAtDay`/`m_spawnAtNight`, `m_requiredGlobalKey`/`m_blockingGlobalKey`, spawn groups, location
  level overrides, and the `m_spawnInPlayerBase` check described below. This mod does not touch it.
- `SpawnSystem` (the zone's random spawners): biome, altitude, tilt, distance from the player, `IsBlocked`
  and `m_insidePlayerBase`. This mod does not touch it either.

The `Spawner_DraugrPile` prefab is `ZNetView` + `Destructible` + `SpawnArea` + `LODGroup` + `HoverText` +
`DropOnDestroyed`, so it is a `SpawnArea`: its zone, attempt count, reasons and HUD line all come from the
code above. Its prefab fields (values from the prefab data, not from the assembly) are: trigger distance
20 m, spawn interval 6 s, spawn radius 3 m, `m_nearRadius` 20 m with `m_maxNear` 2, `m_farRadius` 1000 m
with `m_maxTotal` 100, `m_levelupChance` 15, `m_maxLevel` 2, spawn weights Draugr 4 / Draugr Elite 1 /
Draugr Ranged 2 (57 / 14 / 29 %), `m_setPatrolSpawnPoint` on, and **`m_onGroundOnly` off**.

Its attempt, in the order the code runs it:

1. `UpdateSpawn` runs every 2 s (`InvokeRepeating("UpdateSpawn", 2f, 2f)`), and only when the pile's
   `m_nview.IsOwner()` is true, `ZNetScene.OutsideActiveArea(transform.position)` is false (the pile has to
   be in the active area around the reference position) and `Player.IsPlayerInRange(transform.position,
   m_triggerDistance)` is true, i.e. a player within 20 m in 3D — this overload uses
   `Vector3.Distance`, not `DistanceXZ`.
2. `m_spawnTimer` grows by 2 each call and resets to 0 when it passes `m_spawnIntervalSec`, so the pile
   spawns every 6 s while a player stays within 20 m.
3. `SpawnOne()` then applies reasons 1 to 4 above: `SpawnSystem.m_nospawn`, 2 own creatures within 20 m,
   100 within 1000 m, then the weighted prefab draw.
4. `FindSpawnPoint()` makes its attempts inside the 3 m radius (reason 5), with `m_onGroundOnly` off, so
   only `FindFloor` gates a point.

### Why building does not block a body pile

- `SpawnArea` never asks about `EffectArea.Type.PlayerBase`. That check exists only in `CreatureSpawner`
  (`if (!m_spawnInPlayerBase && EffectArea.IsPointInsideArea(transform.position, EffectArea.Type.PlayerBase))`)
  and in `SpawnSystem.SpawnData` (`m_insidePlayerBase`, on the spawn point). A base, a ward, or the
  `NoMonsters` area therefore has no effect on a pile: only the zone's random spawners and the standalone
  creature spawners are suppressed that way.
- The only structural check a `SpawnArea` knows is `ZoneSystem.IsBlocked`, one downward ray on `Default`,
  `static_solid`, `Default_small` and `piece` — and it is consulted **only when `m_onGroundOnly` is set**.
  The body pile leaves it off (the greydwarf nest is the prefab that sets it, hence its "open ground only"
  behaviour), so roofs, walls and floors never reject a body pile's point.
- `FindFloor` raycasts the same mask, which includes `piece`, so a player-built floor *is* ground: building
  over a pile hands its spawns a clean surface rather than blocking them. Walls do not help either, since
  the check is a straight drop over the candidate point inside the pile's own 3 m disc.
- Because `m_onGroundOnly` is off, the block ray never rejects a pile's point, so a roof or a floor over it
  costs no spawn; the overlay still outlines and fills those objects from the disc's own footprints, but
  the attempt log names `no ground` for a pile, never `blocked by`.

### What does stop it

- Destroying the pile: `Destructible`, 100 health, weak to spirit, immune to chop/pickaxe/poison, resistant
  to pierce/fire. `DropOnDestroyed` drops its loot.
- Reaching the near count: `GetInstances` counts living `BaseAI` whose name starts with one of the pile's
  prefab names (`Utils.CustomStartsWith(go.name, prefab.m_prefab.name)`) and that are not tamed
  (`Character.IsTamed()`), within 20 m of the pile. Any draugr of those kinds counts, including one spawned
  by another pile or by a room spawner in the same crypt — that is why a body pile can stay silent while
  other draugr are around, and why taming does not silence it.
- The `nospawn` console command (`SpawnSystem.m_nospawn`).
- Not being the owner of the pile's ZDO: spawns run server side only.

Levels: `m_levelupChance` 15 per star up to `m_maxLevel` 2 gives 15 % for one star and 2.25 % for two,
multiplied by the biome sector's level-up multiplier (and by the world level exponent when a world level is
set), which is why a body pile can put a two-star elite in the Meadows.

## Spawn point visualization

`SpawnPointDebugHud` (`SpawnerInspector/SpawnPointDebugHud.cs`) draws the points tried by the last
`FindSpawnPoint` call of any spawner. `SpawnPointTrace` (`SpawnerInspector/SpawnPointTrace.cs`) keeps
the recorded attempts and the three patches live in `SpawnerInspector/SpawnPointPatches.cs`.
`FindSpawnPoint(GameObject prefab, out Vector3 point)` samples up to 10 points at
`transform.position + Quaternion.Euler(0, random 0-360, 0) * forward * Random.Range(0, m_spawnRadius)`
and calls `ZoneSystem.FindFloor` followed by `ZoneSystem.IsBlocked` on each candidate.

The attempts are captured by patching `ZoneSystem.FindFloor` and `ZoneSystem.IsBlocked`
while `SpawnArea.FindSpawnPoint` is running, so the random sampling is never re-run:

- `FindFloor` prefix: the sampled point starts an attempt, marked `no ground` unless
  `FindFloor` returns `true`.
- `IsBlocked` postfix: marks the current attempt `blocked` when the ray hits something and
  `m_onGroundOnly` is set.
- `FindSpawnPoint` postfix: the last attempt is marked `accepted` when the call succeeded.

Every finished call also writes the tried points to the log, one `(x, z)` pair per point with
the check it reached, the coordinates at full float precision (`G9`, so they parse back to the
same value; `R` stops at 7 digits on Mono):
`spawner_name at (120.4, -88.2, 31.6) tried spawn points (X, Z): (363.200012, -714.200012) blocked,
(13.0, 44.9) blocked, (14.0, 45.1) accepted.` The first triple is the spawner's own world
position, printed with its height, so a line can be matched to one spawner when several of the
same type stand near each other; the height matters because the sampled points are tested at
the spawner's own y. The line comes from
`SpawnPointTrace.DescribePoints()`, which reuses the overlay's state names
(`SpawnPointTrace.StateText`), and is written by the `FindSpawnPoint` postfix only while
`Log/Log attempted spawn points` (`BepInEx/config/orax.SpawnerInspector.cfg`, default `true`) is set.
`Log/Log blocked spawn points` and `Log/Log accepted spawn point` (same file, both default
`true`) drop the entries of that kind from this line, and print `none logged` when nothing is
left; they only affect this line, so the failure message still counts every blocked point.

The rest of `LogOutput.log` is split by kind in the same `Log` section, all default `true`:
`Log/Log settings` writes what a setting means at startup and whenever it changes (attempts,
blocked spawns, interval, forced points, allowed enemies, drop sweep, creature body);
`Log/Log spawns` writes each spawn a spawner makes with the point it used, and the forced points a
spawner applies; `Log/Log failed spawns` writes each attempt a spawner could not make, the warning
that names the check which refused it and the zone's open areas (the overlay keeps that reason in
its spawn point line either way); `Log/Log spawn zone capture` writes what a capture found (the
`Burn zones` and `Fire damage` lines, the `Shelter:` report and the `Shelter here:` line), and
one `Spawn zone capture: N ms in M sweep(s) over a R m radius (ring …, no ground …, fires …,
obstacles …, regions …, shelter …)` line per capture that times each part of it, since the whole
disc is swept in the frame of the attempt that triggers it;
`Log/Log shelter pockets`
writes one `Shelter pocket N of M` line per pocket, while the report keeps its counts and areas
either way; `Log/Log hover label` writes the `Hover:` line once per change and the free area the
block ray names; `Log/Log removed drops` writes the `Removed N item drop(s) from the ground.` line
of each sweep that removed something. Every line goes through
`SpawnerInspector.Write(SpawnerInspector.Log<Kind>, text)` (a warning through `SpawnerInspector.WriteWarning`), which skips it when its
setting is off. The other warnings and errors are not gated, since they name something that does
not work.
Forced coordinates are listed the same way, because the forcing prefix runs the same
`FindFloor`/`IsBlocked` checks while the trace is active.

Markers are drawn for 20 seconds (fading over the last 3), colored red (no ground), orange
(blocked), green (ground ok, rejected) and cyan (accepted), with a line from the spawner.
Each marker carries a `#N <state>` label; `Labels/Show blocked point labels` and
`Labels/Show accepted point label` (`BepInEx/config/orax.SpawnerInspector.cfg`, both default `true`) hide
those two kinds of label while the markers, the lines and the header stay, and
`Points/Show point markers` / `Points/Show point lines` hide the squares or the lines of the
points that reached neither check, `Points/Show blocked point markers` /
`Points/Show blocked point lines` do the same for the blocked points, and
`Points/Show accepted point markers` / `Points/Show accepted point lines` for the accepted one.
Every setting is read on each frame, so editing the config applies immediately. Sounds are not
involved, so the overlay stays harmless when `FindSpawnPoint` fails.

## Spawn zone map

`SpawnZoneMap` (`SpawnerInspector/SpawnZoneMap.cs`) describes the whole disc a spawner draws from instead of
only the ten random candidates, and `SpawnZoneHud` fills it under the attempt overlay: green
where a spawn can land, orange where an object blocks the spot, red where the terrain stands
above the height the floor check starts from, yellow where a lit fire would burn the creature
that spawns there and a colder blue where a fire stands but is out. The fires are not limited to
the disc: each fire is drawn wherever it stands, so one standing next to the zone shows its whole
reach.

- The zone is the exact disc centred on `SpawnArea.transform.position` with radius
  `m_spawnRadius` (a `4 m` diameter means `m_spawnRadius = 2`), kept as a 64-point ring instead of
  a sampled grid. The overlay is a flat plane: one height is computed for the whole zone and
  every point is placed on it. `Areas/Draw at height` (`SpawnerInspector/HeightMode.cs`, read at each capture
  by `SpawnerInspector/SpawnZoneMap.cs` `FloorHeight`) says where that height comes from, one of five:
  `Terrain` (the default) uses `ZoneSystem.GetGroundHeight`, whose ray leaves from 6000 m up on
  the terrain mask; `Player` puts the plane at the player's own lowest point — the player
  collider's `bounds.min.y`, or the root when there is no collider — so a zone covered by a built
  floor or a roof stays readable from where he stands; `Spawner` uses the spawner's own `y`, the point the
  disc is drawn around; `LowestStructure` and `HighestStructure` use the lowest or the highest
  built piece standing in the spawner's own column. Those two read every hit of one ray through
  that column (1000 m above the spawner, 2000 m down, on the block mask) and keep the ones a
  `Piece` is attached to, so the terrain, the rocks and the spawner's own piece are not
  structures — the plane then sits on the floor of a construction or under its roof. A column
  with no piece falls back to `GetSolidHeight`, the highest solid (a ray from 1000 m above the
  point, 2000 m down, on `m_solidRayMask`), and to the spawner's `y` when even that meets nothing.
  The column is a line through the spawner, so a floor covering only part of the disc is not seen;
  a query as wide as the disc would mix several storeys of different heights into one number. The
  plane is read at each capture, so it follows the player and the spawner between two attempts; a
  dedicated server has no local player, and `Player` then falls back to the spawner's solid.
  `0.15` is added whatever the setting, so the fill never sinks into the surface it describes. The ring as well as every obstacle vertex sits at that
  height, so nothing follows the terrain. The plane moves the fill, the beams and the hover's own
  plane together; the no-ground contour keeps its own limit line at `origin.y + 1`, since that one
  is the game's floor check and not a drawing height.
  `Areas/Overlay offset Y` (default `0`, from -1000 to 1000 metres) is added on top of that
  height: it raises or sinks the whole plane, which is how a drawing over uneven ground is lifted
  clear of the bumps between two attempts. The `0.15` lift stays under it, so `0` never puts the
  fill exactly on the surface it describes. The setting is read on every capture, so an edited
  value applies to the next attempt without a restart.
- Blocked areas come from the objects, not from sample points. `IsBlocked` lifts the point by 2000
  and raycasts 10000 down on `m_blockRayMask`, which `ZoneSystem.Awake` sets to `Default`,
  `static_solid`, `Default_small` and `piece` (the terrain is not in it); a spot is blocked when a
  collider on that mask stands in its column. The footprints are painted whether or not
  `m_onGroundOnly` is set: the setting says what the game refuses, not what the drawing shows, so
  an object standing in the disc is orange even over a pile that still takes a spawn under it.
- `SpawnZoneObstacles` (`SpawnerInspector/SpawnZoneObstacles.cs`) runs one `Physics.OverlapCapsule` on that
  same mask (read from the field, so the layers stay the game's) spanning the exact column
  `IsBlocked` raycasts (2000 m above the zone down to 8000 m below, global trigger setting), and
  reduces each collider to its ground footprint: the eight corners of a `BoxCollider`, the circle
  of a `SphereCollider`, both ends of a `CapsuleCollider`, the convex hull of a `MeshCollider`'s
  projected vertices (its bounds above 4000 vertices), and the bounds of anything else. Each
  footprint is clipped to the disc, so an object straddling the edge only contributes what is
  inside it; its vertices are placed on the zone's flat plane.
- Concave meshes keep their convex hull: the silhouette that hides the ground is the blocking
  area anyway, so the outline stays an approximation for very irregular rocks.
- `SpawnZoneHud` projects the ring, the footprints and the terrain-covered regions, clips them
  against the camera near plane (a zone the player stands in reaches behind the eye), and
  rasterizes them into one span per screen row: the disc row minus the obstacle rows is drawn
  green, the obstacles' intersection orange and the terrain's intersection red, so the fill is
  exactly "zone minus objects minus buried ground" and no two tints stack. That span arithmetic
  is checked at startup by `SpawnZoneHud.SelfCheck()` (like `ForcedSpawnPoints.SelfCheck()`),
  because a wrong span would paint ground an object blocks as open.
- Every tint is a BepInEx setting in the `Colors` section of `BepInEx/config/orax.SpawnerInspector.cfg`,
  bound as a Unity `Color`: `Open area`, `Blocked area`, `No-ground area`, `Burn area`,
  `Out fire area`, `Creature burn area`, `Blocked outline`, `No-ground outline`, `Burn outline`,
  `Out fire outline`, `Creature burn outline`, `Sheltered area` (the ground no fire reaches a
  creature on and its body fits between the pieces at its own height, and the beams marking its
  areas) and `Sheltered outline` (the outline around each
  of those areas), `Spawn ring`. BepInEx has no colour
  type of its own, so `SpawnZoneColors` (`SpawnerInspector/SpawnZoneColors.cs`) registers a
  `TomlTypeConverter` that stores
  each one as an HTML string (`#RRGGBBAA`, e.g. `#73FF7380` for a half-transparent green, or a
  name like `orange`), and they are read every frame, so an edit applies without restarting. The
  alpha of the setting is the tint's own opacity and is scaled by the 3-second fade; the beams
  that mark each area's middle take the area's colour at a fixed 0.9 alpha, so they stay readable
  whatever alpha the fill uses. A value Unity cannot parse is logged and drawn as magenta.
- Blocked and buried ground is cut out of the green; a fire's ground is not, because a fire does
  not refuse a spawn.
- `SpawnZoneBurn` (`SpawnerInspector/SpawnZoneBurn.cs`) adds the ground a lit fire would set a creature on
  fire on. Two things burn a `Character`, and both are the flame itself:
  - `EffectArea`, the trigger volume at the fire: the game flags the flame with
    `EffectArea.Type.Burning` — `0.6 m` around a brazier's flame, `0.7 m` around a campfire's,
    `1.8 m` around a bonfire's — but the volume only hands `m_statusEffect` to the characters in it
    and sets the heat flag, so a flame that names no status effect (every brazier does) burns no
    body at all and is not a burn zone. `EffectArea.s_allAreas` is the game's own list, so those
    are read without scanning the scene; the same pieces also wear Heat, Fire, Comfort and Player
    Base volumes, and only the Burning ones with a status effect count. The footprint is a circle
    of the volume's widest ground extent, since the flame can be a box or a sphere.
  - `Fire`, the spreading fire and the flame of a fire pit, whose `Fire.Dot` damages the
    characters inside a sphere of `m_dotRadius` every `m_dotInterval`. `Fire.s_fires` is the
    game's own list of live instances.
  An `Aoe` these pieces also carry can burn as well — a brazier's `FireBurn` is a `4 m` sphere that
  hits every second — and a repeating sphere of fire damage that can hit characters is counted
  with them, because fire damage is what sets a body alight. Its reach is only `m_radius` when the
  sphere sweeps: a `m_useTriggers` sphere is never queried, the game calls it back from its own
  collider alone, so that collider is what reaches the ground, and one that is missing, switched
  off or on a layer the collision matrix keeps away from characters burns nothing. A sphere that
  cannot hit characters, or that hits once, is not counted either.
  Measured on the dev profile, the ceiling braziers of that zone all read
  `Aoe "FireBurn" on _enabled_high (layer character_trigger) r 0.60 m, 10.0 fire every 1.00 s;
  characters, triggers only` — the collider's own `0.60 m`, never the `m_radius`, since the sphere
  never sweeps — so each of them paints at most a `0.60 m` circle on the plane and, over it, the
  `1.00 m` circle of the creature burn layer: `0.60` for the sphere plus `0.40` for the
  Greydwarf's half width, which is the width the sphere has to clear to miss the body.
  Obstacles do not shield anybody — these are plain overlaps — so a fire's reach is exactly that
  volume. It is projected onto the zone's flat plane, a circle of `sqrt(r² - dy²)`, so a flame
  burning three metres up reaches less far sideways than one on the ground; a volume that does not
  reach the plane burns nothing a creature standing there would touch and is skipped. A fire whose
  `Fireplace` is out (no fuel, under water, smothered, switched off) or whose component is inactive
  burns nothing: its reach is collected into a list of its own and painted in the `Out fire area`
  colour with the `Out fire outline`, so a dead fireplace is told apart from a burning one instead
  of vanishing from the drawing. Both registries add their instance in `Awake` and only remove it
  in `OnDestroy`, and a `Fireplace` switches its flame object off (`m_enabledObject`) rather than
  destroying it, so an out fire is still listed with `isActiveAndEnabled` false — that is how a
  dead fire that was lit once is found. A flame that was **never** lit never ran `Awake` either,
  so it is in neither registry; those are found by walking the `Fireplace` components of the
  loaded scene (`FindObjectsByType<Fireplace>`) and reading their `EffectArea`/`Fire` children
  with `includeInactive`. Both kinds read their size from the collider's own geometry —
  `SphereCollider`/`CapsuleCollider` radius, `BoxCollider` size, scaled by `lossyScale` — and not
  from `bounds`: an out fire's flame is a switched-off object, whose bounds come back empty, which
  is what made a hanging brazier with a dead fire (`piece_brazierceiling01`, its `Burning` volume
  listed at `0.6 m` but inactive) draw nothing at all. Only the burning ones are cut out of the
  green. A creature is therefore safe on the green ground that no burning circle covers. Each
  reach is a 32-point circle, painted whole: unlike a footprint it is not
  clipped to the disc, so a fire outside the zone keeps its full circle (only the part inside the
  disc is cut out of the green) and the collector is not limited to fires within the spawner's
  radius either — every fire of the loaded world is collected and drawn. A **burning** flame is
  projected onto the plane as `sqrt(r² - dy²)` and disappears when it hangs too high to reach the
  ground; an **out** fire keeps its whole reach instead, because it burns nothing anywhere and its
  circle only marks where the dead fire is — a brazier hanging 1.5 m under a ceiling would
  otherwise project to nothing and stay invisible.
- `SpawnZoneShelter` (`SpawnerInspector/SpawnZoneShelter.cs`) turns those same fires into the ground a
  **creature** would be burned on, which is what the spawner's zone has to be judged by: a fire
  burns the ground over its own reach, and a body over that reach plus its own width, because a
  spawned creature is not a point. The burning volumes are `SpawnZoneBurn`'s, kept in 3D
  (`BurningVolumes`: centre, horizontal reach, lowest and highest point); valheim-esp draws those
  same `EffectArea` volumes as spheres of `EffectArea.GetRadius() * lossyScale.x`. The body is the
  collider of `Areas/Shelter creature prefab` (default `Greydwarf`), read from the prefab's root
  the way the game's overlap queries find it — a creature's root carries a capsule, not a box — and
  reduced to a half width and the height of its lowest and highest point, and to the axis that
  width is swept around — a capsule's inner segment, which stops short of both ends of the body,
  and a box's own height, whose face is what a flame meets. A point is burnable when the horizontal
  distance between the flame's centre and that axis is under `sqrt((flame + body)² - gap²)`,
  `gap` being how far the flame's own centre stands above or below the part of the axis it can
  still meet: a flame too high to burn the ground still burns a creature standing under it, and one
  hanging a whole reach above the creature's head burns nothing at all. The body's width is counted
  once, inside the root: the sphere touches the body exactly when the creature's own axis steps
  into `flame + body`, so that one circle is already the ground a whole creature standing on it
  burns on. Widening it by the body a second time counted the creature twice — it set every open
  spot of a ring of braziers alight and left the zone with no sheltered area at all, while a
  Greydwarf stood in it unburned. `SpawnZoneShelter.SelfCheck()` runs at startup with the other
  checks and pins those two answers down: flame level with the body at `flame + body`, flame a
  whole reach above the head at nothing. The result is one circle per burning volume, painted in
  `Creature burn area` with the `Creature burn outline` and cut out of the open fill like the
  fires' own ground. What is left is the sheltered ground a spawned creature would be safe from
  every fire on, and it is a layer of its own: `Areas/Show sheltered areas` (default `true`) paints
  it in `Sheltered area` with the `Sheltered outline`, taking the place of the green it is a part
  of — unchecking it gives the green back, and a spawn can land there either way. The fires widen
  their own circles by the body's half width, so a cell is sheltered when it is open, not under
  the terrain, and no widened burning circle reaches a body standing on it. The pieces are asked
  for room as well, and the room now decides the answer too: a creature pressed against a
  `wood_pole_log_4` is pushed
  off the cell's middle toward the fire, so it stands nearer the flame than the point the overlay
  judges, and ground no fire reaches on its point alone is sheltered only while the body fits
  where the point is. What a ring of braziers next to a fence really leaves is therefore refused
  as shelter and counted as `NoRoomArea`. The room is measured on the grid (`SpawnZoneRegions.BuildWallRoom`, the same two chamfer sweeps
  `_room` gets) from the footprints of the blocked colliders whose world bounds reach from the
  plane up to `SpawnZoneShelter.BodyTop`, so a roof or a brazier hanging over the column is no
  wall for a creature standing beside it: a blocked column says nothing about what stands at the
  body's own height. That height filter is what an earlier version lacked — it grew every blocked
  footprint by the body's width (`SpawnZoneObstacles.Widened`: each side pushed out along its
  normal, each corner capped with a round arc, one convex hull of the result) and erased the real
  shelter left between the fires and the build until the map showed no sheltered area at all. One class of cells answers before all of that: a
   cell a creature of the configured kind is standing on with no fire reaching it is sheltered
   whatever the room, the crack and the walk say (`SpawnZoneRegions.MarkStanding`, fed by
   `SpawnZoneShelter.Standing`, which scans the live characters of the prefab and keeps the ones
   no volume reaches, measuring at each creature's own feet). A Greydwarf wedged into a pocket
   between pieces keeps standing there and does not burn, so the overlay paints the ground its
   half width covers for the body the game itself put there rather than for a clearance that body
   would fail by measurement; a creature in flame marks nothing, since burning is the one thing
   the layer never paints over. The pocket's own hover line then reads
   `sheltered (a creature stands here)`.
   None of that can be found without a creature in it, and that was measured rather than
   assumed. The tight ground out of every fire is one connected component of 8.85 m² with the
   pockets inside it, so isolation separates nothing; the room bands of the cells a creature
   stood on (11/18/36/29/7 per cent below 0.05, from 0.05 to 0.10, from 0.10 to 0.20, from
   0.20 to 0.30 and at or above 0.30 m) match the rest of that ground's (15/18/32/26/9); both
   groups lie wholly under half a metre outside the widened burning circles; the game's own
   capsule posed at the feet of a living Greydwarf in a pocket penetrates a `wood_pole_log_4`
   by 0.23 m, the pocket cells themselves measure 0.05 to 0.31 m clear against the 0.40 the
   body asks for, while 76 per cent of the other tight ground is penetrated by 0.20 m or more
   and none of 1150 sampled cells fits at all; the pieces' footprints cover three or four
   eighths of a half-metre ring around a pocket against one to four around the rest; and
   `NavMesh.SamplePosition`, taken the way the game's own `FindValidPoint` takes one, finds
   none of the zone's tight ground — 0 of 1150 sampled cells and 0 of the 2009 cells a
   creature stood on, the creatures themselves standing off the bake — while two creatures
   away from the build are found on it, so the query itself works. A pocket is therefore not
   a shape the overlay can trace: it is a spot the game put a body in that does not burn, and
   only that identifies it; any threshold on those six measures would paint either nothing or
   all 8.85 m². The probes that took these measurements were temporary code and were removed
   once the numbers above were written down.
  The terrain is not asked for room either (a version that eroded the open ground against the blocked
  and the terrain-covered cells was withdrawn for it): a body standing on a bank is still unburned
  ground. Another earlier version asked for the room only against a walk
  (`SpawnZoneRegions.Fits`), which left a couple of centimetres of "shelter" between a brazier's
  reach and the side of a `wood_pole_log_4`. With no creature body read the half width is zero
  and the test asks for nothing. Both the fill and the outline come from that one set
  — the fill is the open spans cut to the grid's traces, the outline is the traces themselves
  (`SpawnZoneRegions.TryShelterOutline`, the same boundary walk the open areas get) — so a beam
  always stands inside a visible area. The counted sheltered, creature-burn and too-tight
  surfaces add up to the open ground again (bar the slivers the sheltered pass writes off):
  ground no fire reaches but no body fits in is neither of the first two, it is counted over the
  whole open ground as `NoRoomArea` and printed after the burn figure in the `Shelter:` line as
  `N m² of it too tight for its body` — except a tight cell a creature really stands on, which is
   counted as sheltered as well, so the too-tight figure can overlap the sheltered one. The prefab is read once per name, so a setting edit
  applies on the next capture.
- The answer itself is counted on the zone's own grid: `SpawnZoneRegions.Count` takes the
  creature's circles as a fourth kind of ground (the painted polygons, passed in as `covered`, so
  nothing is collected twice), flags every spawnable cell they cover, and splits the open ground
  into `CreatureBurnArea` (the ground a body would burn on) and `ShelteredArea`. The sheltered
  cells are flooded into `ShelteredAreas` areas, each with one centre for a beam
  (`Beams/Show sheltered area beams`, default `true`, drawn in the `Sheltered area` colour) and one
  draw's own share, `ShelteredChance`: the chance a `FindSpawnPoint` draw lands on sheltered ground,
  which is not its share of the surface because the draws crowd the middle of the disc. The open
  pass runs **after** this one, because `TryPoints` reads the distances the last pass left, and the
  sheltered pass refuses the cells its own flag covers. Those counts reach the summary line as
  `{sheltered_areas}`, `{sheltered_area}` (m²), `{sheltered_per_try}` (per cent) and
  `{creature_burn_area}` (m²); when no creature could be read they are `n/a` instead of every open
  area being called sheltered (`SpawnZoneMap.ShelterKnown`). The open area's own names say it too:
  `Open area: a spawn can land here, and no fire reaches a Greydwarf standing here` on its beam,
  the same clause on the green fill's `Free area: ...` line, which also carries the grid's own
  words for why the cell is not sheltered when it is not — `, not sheltered: no room for the body
  (0.28 m clear, 0.40 needed)` from `SpawnZoneRegions.Spot`/`Why`, naming the failing test (the
  crack, the room with both measurements, or the walk) — and
  `Creature burn area: a lit fire would burn a Greydwarf standing here` on the ground a body would
  burn on. Each capture logs one line, written once the grid has counted the areas:
  `Shelter: Greydwarf (capsule r 0.30 m, h 1.80 m at (0.00, 0.90, 0.00); 0.60 m wide, 1.80 m
  tall); 1 burning volume(s) reach it: Burning r 0.60 m at (12.4, 45.5), 0.90 m up -> r 0.90 m on
  the ground; sheltered: 3.4 of 5.1 m² of open ground (67%) in 2 of 3 open area(s) (1.2 m² of it a
  body would burn on)`, with `... stay out of its reach` for
  the volumes too far off
  and `no creature body to fit the fires against, so no fire is
  checked against a body and no open area is called sheltered` when no prefab of that name exists
  (the name is warned once about, not once per attempt). The `m up` figure is the volume's own
  centre above the plane, which is the height `gap` is measured from, so a flame moved up or down
  can be seen to change the ground it burns a creature over. The figure after the share is the
  open ground a body would burn on, followed when there is any by `, N m² of it too tight for
  its body` — the open ground a piece at the body's own height crowds, which is neither
  sheltered nor burning — so `sheltered: 0.0` means every open spot burns (or is ground no
  walk reached), and that first figure says which.
- The same capture logs where the player itself stands, because that is the one spot the map can
  be held against: `Shelter here: you stand at (522.51, -842.49), 3.42 m from the spawner and 0.00 m
  above its plane; the grid calls it sheltered; the nearest Burning r 0.60 m at
  (521.00, -842.10) is 1.56 m away and reaches 1.00 m for a Greydwarf body: out of that reach by
  0.56 m`. The grid answer is `SpawnZoneRegions.Spot`, read from the cells the last Count built (a
  blocked footprint, terrain, open and burned, ground no walk reached, sheltered, outside the
  disc, or past the disc edge), so it cannot disagree with the fill; the fire answer is `SpawnZoneShelter.Spot`, the
  body fitted against every burning volume with the fire that has the least room to spare named.
  The feet height is measured, not the overlay's plane, so a creature standing on a structure is
  checked where it really stands — that is the whole point of the line, since a spot the summary
  never fitted as sheltered is exactly what an unburned creature inside a build looks like.
- A sheltered pocket is not cut at the spawn radius: the region grid is built from
  `radius + SpawnZoneRegions.Beyond` (1 m), so the shelter test, the trace and the fill carry a
  pocket up to
  one metre past the ring, and the resting edge of a drawing is the strip's edge rather than the
  disc's. The strip is drawn only — every count, chance and beam stays the ground inside the disc
  (the cells past it are marked and skipped by the counting loop), and a pocket lying wholly past
  the disc is not an area at all. The fill adds the strip back (`sheltered − disc`), because the
  green fill stops at the ring.
- The strip only carries on over ground the creature could walk to, and the walk is a walk, not a
  local test. `SpawnZoneRegions` samples the terrain at the body's own half width (`WalkStep`,
  0.5 m) and marks a cell crossable only when the ground is there, stands above the 30 m line
  `Heightmap` measures its ocean depth against, and its slope is at most 45° (a height gradient of
  1). The slope limit is the mod's own: the game has no field for the steepest climb, so
  `WalkSlope` is the reading to change if a creature turns out to climb more. The answers are
  cached on a 25 cm grid (`WalkNode`), so a capture reads the terrain a few thousand times instead
  of four times per centimetre cell.
- Flat, dry ground is not enough: a row of `wood_pole_log_4` across it blocks the passage the same
  way the sea does. `BuildReach` floods from every disc cell (a spawn lands anywhere in it)
  through the cells a body fits through — crossable ground with half the creature's width of room,
  from `SpawnZoneShelter.BodyHalfWidth`. `_room` is the distance to the nearest
  cell a body cannot cross (two chamfer sweeps), which makes a gap narrower than the body a wall
  too; the strip's own edge is left out of it, since the world goes on past the grid. Ground with
  no walk to it from the disc is not painted: `Spot` names it `past the disc edge, ground a body
  could not walk to`, so the line still agrees with the fill. Inside the disc the walk is not
  asked about — that ground is where a spawn can land, whether or not a body could walk there —
  but the room is: `_wallRoom` is the same two sweeps seeded by the footprints reaching
  into the body's own height alone (so terrain and a roof hanging over the column are no walls to
  it), and it feeds both `NoRoomArea` and the sheltered answer, which a cell loses when the body
  does not fit where the cell is (see the sheltered layer above). What the walk still decides inside the disc is one thing: the
  single cell of the disc that touches the strip. `SpawnZoneRegions.Sheltered` asks the walk for
  that cell too, so a rim the walk never reached is not painted, counted or
  beamed. Without it a spawner fenced with `wood_pole_log_4` painted a dotted ring of
  two-centimetre crumbs along its rim — the cracks between the fence and the edge — and reported
  135 sheltered areas, 134 of them one cell of 0.0004 m² (0.01 m² in all), around the one real
  area of 2.57 m². The rim is the one place the walk itself is asked for because it is where the
  zone hands over to the strip, which only carries ground a body fits on: a band beside a fence
  is still counted inside the disc, but a crumb of the rim behind one is not.
- A sheltered pocket also has to be thicker than the grid's own sampling. Where a piece's
  footprint and a fire's reach stop a cell short of each other, the fill leaves one or two cells
  of ground that no fire is counted on and no piece covers, and the beams then promise a creature
  a spot its body would hang into the post: the `GreydwarfNest` zone at `(520.32, -839.88)`
  reported `Shelter pocket 4 of 19` as a box of `0.04 x 0.02 m` at `(521.265, -843.09)` (and its
  mirror at `(521.265, -836.63)`, `0.02 x 0.04 m`) while the real pockets of the same capture
  were bands `0.27 x 0.96 m` (0.14 m²) and `0.94 x 0.42 m` (0.16 m²). `SpawnZoneRegions.Thin`
  writes off a whole pocket when no cell of it is more than `CrackRoom` cells (2, about 4 cm) from
  its own edge, and `Sheltered` reads the flag, so the sliver leaves the counts, the outlines and
  the beams together. The test is on the pocket's width, not on its surface: a thin band is still
  shelter, and the areas kept by the same capture are seven cells deep at their widest. The
  pieces' own room writes none of it off — a cell two cells from a `wood_pole_log_4` has no room
  for a body and is sheltered all the same now — so `Thin` is the only thing that writes a sliver
  off: one left where two fires' reaches meet has a body's width of room around it and is still a
  sliver, and `Thin` writes that off too. Asking the
  walk of every cell instead was tried and withdrawn: it removed the real `0.27 x 0.96 m` pocket
  and left both slivers, which lie where a body does fit and can walk.
- One more line per sheltered pocket, so a drawing that is not the full circle a build leaves says
  why: `Shelter pocket 1 of 2: 3.12 m², box X 519.30..521.46, Z -841.10..-838.81 (2.16 x 2.29 m),
  farthest point 5.00 m of the 4.00 m disc + 1.00 m strip, 0 of 46 outline point(s) on that edge`.
  The surface is the traced contour (holes subtracted), the box is that contour's bounds in world X
  and Z, and the last count is how many of its points sit within `RimTolerance` of the strip's edge:
  a pocket the grid ends has a curved edge there and a non-zero count, one cut by a piece has a
  straight edge and none.
- What burns a creature is fire *damage*, not the glow: `Character.AddFireDamage` is what adds
  `SE_Burning`, and `EffectArea`'s `Burning` flag only applies its own `m_statusEffect` (empty on
  the braziers) and registers a bounds for the cooking and working checks. So the collector also
  reads the repeating `Aoe` spheres that carry fire damage on a fire (`m_hitInterval > 0`, enabled,
  on the same object or parent chain as a `Fireplace`, `Fire` or `EffectArea`), as a volume of
  `m_radius` (or its `m_useCollider` box) around its own position, or of its own collider when it
  is trigger-only and therefore never swept. Only a sphere that can hit characters burns a body,
  so one with `m_hitCharacters` false is left out and counted, and so is a trigger-only one with
  no live collider or one on a layer that never meets a character. A sphere
  that hits once is not a fire standing in the ground and is only counted, and so is one without
  fire damage. The `Fire damage:` line says what was taken — the object's name and the piece it
  hangs on, radius, fire damage per hit, interval, status effect and who it may hit, read from its
  caster and its own ignore flags (`not its owner Player` for the sphere that spares the player
  who built it), its layer and whether it is `triggers only` — so a burn radius, or a burn area
  with an unharmed player standing in it, is read back from the component it came from.
- A brazier's `FireBurn` sphere really does burn a body: a probe that patched
  `Character.AddFireDamage` and `Character.ApplyDamage` (since removed) logged `caught 10.00 fire
  from Aoe "FireBurn"` on a body standing 0.71–0.91 m from the sphere's centre, then
  `took 2.00 fire (Burning)` every second — the status ticks `ApplyDamage` on its own once the hit
  has been folded into `SE_Burning`. So the sphere is a real burn volume and must stay collected,
  and the creature ground fitted against a body (sphere reach + body radius) is the reach the game
  applies to the creature's own axis: the sphere touches the body exactly when that axis steps
  into it, so the circle drawn from it already holds a whole creature — it used to be widened by
  the body's half width once more, which counted the creature twice. The probe only ever stood
  inside that reach, so it shows where a burn starts and not where it stops. A body that stays
  unharmed in a fire is therefore a god-mode body, not evidence that
  the sphere misses: `ApplyDamage` keeps a god's health at 1 after the damage is applied.
  A Greydwarf spawned 0.95 m from the sphere's centre settled that reach in game: it burned
  40 → 24 → 7 health and died in 3 s while the grid still called the spot outside the reach,
  because `Bounds()` handed `Reach()` the capsule's centre point instead of its cap-to-cap axis
  (the two clamps were the wrong way round), which shaved every flame's ground reach to 0.91 m
  instead of 1.00 m. `SelfCheck` now reads a capsule through `Bounds()` as well.
- Two approximations could still name ground sheltered that a body standing on it burns on, and
  both are closed. `SpawnZoneBurn.Circle` put its vertices **on** the reach, so the polygon it
  traced lay inside the circle and left a band up to its sagitta (4.8 mm at 1.00 m) outside every
  test drawn from it — the fill, the count, the outline and the hover label, which reads
  `ShelterOutlines` (whole cells) after `CreatureBurn` (that polygon) and could therefore answer
  `Sheltered area` for a point the game burns. The vertices now sit on a circle wide enough to
  circumscribe the reach, so the polygon never leaves covered ground out of the answer. And
  `_covered` judged a cell by its **middle**, so a cell whose middle stood clear while its own
  body reached into the circle was counted, outlined and labelled sheltered — up to half the
  cell's diagonal, about a centimetre. It now takes the whole cell, the point being tested at a
  margin of half that diagonal (`Inside` gained the margin, and the distance is only measured for
  the few points the widened bounds do not already rule out). `SelfCheck` gained a fire phase that
  plants a one metre circle in an empty disc and refuses any sheltered cell whose own body reaches
  into it, so neither can come back unnoticed.
- Height is the other way a body escapes a fire, and it is the game's own rule rather than the
  mod's: `FireBurn` is a sphere of 0.60 m around a centre 0.48 m above the ground, so it spans
  0.12 m below to 1.08 m above it and touches nothing higher. Standing on a
  `wood_roof_ocorner_45` at `y 73.01` over that sphere topping out at `y 72.08` is out of it
  however close the ground underneath is, and `SpawnZoneShelter.Reach` says the same by measuring
  `gap` — how far the flame's centre sits below the part of the body's axis it can still meet —
  and shrinking the reach to `sqrt((flame + body)² - gap²)`, which is nothing once the gap is a
  whole reach. The `Shelter here:` line is handed the **measured** feet height
  (`SpawnZoneMap.LogStanding` passes `feet`, not the plane), so a body on a structure is judged
  where it really stands. The overlay itself stays a drawing of the ground on the zone's plane:
  the cursor is projected onto that plane, so the fill, the counts and the hover label answer
  where a creature standing on that ground would burn, not whether the air above it is hot.
- That reach was measured end to end in the game, driving the player with the Valheim MCP
  (`goto x z` to stand at a distance, `get_player.statusEffects` and `get_threats.lastDamage` to
  read what happens there): the fire's own `Burning` status appears only inside the reach — 0.405 m
  and 0.890 m from a brazier's `FireBurn` sphere show it with hits of 8-10 fire plus the status
  ticks — while 1.030 m and 1.067 m never show it in six samples each, and 15.8 m shows nothing at
  all. The real boundary therefore lies between 0.89 m and 1.03 m, which is the 1.00 m the grid
  draws. What the spots outside did take was `Smoked`: a flat 2 damage with no `Burning` at all.
  Smoke is not fire, and `Sheltered area` promises only the absence of fire, so smoke damage never
  makes a sheltered claim wrong. Two more statuses read the same way and are not damage: `CampFire`
  is the warmth of standing near a fire (`Player.UpdateEnvStatusEffects`, `m_nearFireTimer`) and
  deals nothing, and under the god command `ApplyDamage` keeps health at 1, so health is useless as
  a damage meter while `lastDamage` keeps counting.
- Every capture logs one line so the circles can be checked in the game:
  `Burn zones: 2 burning fire(s): (12.4, 45.5) r 0.57 m (Burning); (13.1, 45.8) r 1.00 m (Fire),
  1 out fire(s): (14.2, 46.1) r 0.70 m (burning area, out)` — the position is the fire's own
  `(x, z)` in the same form as the forced spawn points, the radius is its reach on the zone's plane
  (and that of the whole reach, even where it leaves the disc) and the kind names the volume it
  came from and whether it is out, so a fire the game burns with but the collector misses can be
  told from one that is merely out. The kind of an `EffectArea` also carries what the component
  itself says it does — `Burning -> Burning, player only` for one that sets a player alight and
  never a monster — and a burning area with no status effect is not drawn at all: the line counts
  them instead, `N burning area(s) that set nothing alight`, which is what every brazier's flame
  is. The line
  ends with `N Fire component(s) registered, M of them without a dot radius`, because a zone whose
  fires are all hollow has no `Fire` volume at all and looks like one without a fire. A capture
  that finds nothing says `no burning fire, no out fire`.
- A kind that is switched off leaves no hole: the yellow ground is subtracted from the green only
  while its own switch is on, so turning the tint off restores the fill instead of punching it.
- `Areas/Show open areas`, `Areas/Show blocked areas` and `Areas/Show no-ground areas` (all
  default `true`) hide one kind of fill each, its outline included. `Areas/Show burn areas`
  (default `false`) does the same for the fires' ground, `Areas/Show creature burn areas`
  (default `true`) for the fires fitted against the creature body, and `Areas/Show sheltered areas`
  (default `true`) for the open ground no fire reaches a body on and its body fits on, which then
  takes the green's place (and leaves it when no open spot is left sheltered). A hidden kind is
  only left off the
  screen: it still cuts itself out of the kinds drawn around it, so ground that is
  blocked or buried is never painted as if a spawn could land on it, and the ground stays
  unpainted instead of turning green. The beams of the zone are the `Beams` settings, so they
  stay independent of these switches.
- The area under the mouse is named next to the cursor by `SpawnZoneHover`
  (`SpawnerInspector/SpawnZoneHover.cs`): the cursor's ray meets the map's flat plane, and the polygons
  already captured are tested in the fill's own priority (footprint, then terrain, then fire,
  then the creature's wider burn, then the sheltered layer, then open), so nothing is sampled
  again and the name agrees with the tint. The sheltered layer is tested before the ring, since
  it is the one fill drawn past the disc (the strip a pocket is followed through): it is two
  lines, `Sheltered area: a spawn can land here, no fire reaches a Greydwarf standing here and
  its body fits between the pieces`
  over `The creature does not burn in this zone; it comes from the 'Shelter creature prefab'
  setting`, with the block ray's finding appended the same way a free area gets it — the label
  does not wrap, so the setting the body was fitted from gets a line of its own. When the cursor is
  within 8 px of a beam's 3 m segment that beam wins and its kind is named, because a beam has to
  be aimed at; its line says `(beam of this area)` instead of naming a middle, since the beam
  marks the cell farthest from the area's edges and not its centre. A kind switched off paints
  nothing, so it names nothing either. Before either of those, the collider the cursor's ray
  stops at is asked whether it carries a fire: `SpawnZoneBurn.VolumesOn` keeps the collected
  burning volumes whose source transform is that object or one of its children (the sphere is
  usually a child of the piece, and the cursor usually hits the piece), so a piece such as
  `piece_brazierceiling01` answers with the very volumes its circles were painted from. The
  label is `Burn area of "<object>" (<layer>)` over one pair of lines per volume,
  `'Show burn areas': Aoe r 0.60 m reaches 0.55 m on the ground` and
  `'Show creature burn areas': r 1.00 m for a Greydwarf`, both numbers read at the zone's own
  plane through `SpawnZoneBurn.Ground` and `SpawnZoneShelter.CreatureReach` — the two functions
  the fills are painted from, so the label cannot disagree with the circles. Both are shown
  whatever the switches say and each line names the switch its number belongs to; a flame that
  misses the plane says so instead of printing a radius it does not paint, while its creature
  line can still be non-zero, since a body is taller than the ground it stands on. The answer is
  keyed as `burn …`, wins over the beam and the fill behind the object (the object is what the
  cursor is on), and needs a captured zone like the fills do, because both the volumes and the
  plane come from the last capture. A piece carrying no collected volume answers nothing, and
  the ground under it is named as before. Every line ends with the world coordinates the cursor
  points at, as `(x, y, z)` in invariant culture with all their digits (`G9`, so a copied
  coordinate parses back to the very point shown) — the shape the forced points setting accepts:
  the point where the ray meets the map's plane for a fill, the beam's foot for a beam, and the
  point the ray stops at for a spawner, its own position for the one-metre fallback, and for an
  object the point its collider was hit at. A blocked
  area is
  named with the object that takes the ground there: the collider the game's own block ray meets
  (`SpawnZoneObstacles.Blocker`), and when that ray passes beside it — a concave mesh is drawn as
  its convex hull, so the footprint can be wider than the object — the collider the painted
  footprint was made from (`SpawnZoneMap.ObstacleOwnerAt`, an owner list kept index for index
  with the blocked outlines, filled by the overlap collection and by every repair's `Paint`).
  A free area is checked against that same ray: `SpawnZoneHover.FreeArea` names the object when
  the game's block ray meets one at the pointed-at point, because the overlay then paints that
  ground green while the game would refuse a spawn there — the footprint of that object was
  never collected, and its name is what the missing footprint is found from. The same line names
  the branch that lost it (`SpawnZoneObstacles.Missing`, which replays the collection's own
  segmented query in the pointed-at column): the collection does not return the collider, its
  footprint is empty, its footprint does not cover the point, or it covers it and nothing is
  painted over it. The label keeps that branch as three or four words (`collection misses it`,
  `no footprint`, `footprint off the point`, `collection lost it`, `painted`); the measurement
  behind it — how many colliders the collection gathered, what a single long capsule and a
  capsule on the point answer, and where the collider's bounds sit — goes to the BepInEx log,
  once per answer
  (`Free area named by the block ray: "<object>" (<layer>) (<measurement>) at (x, y, z)`): the
  label goes away with the cursor, so the detail is read back from `LogOutput.log` instead of
  being copied off the screen, and the screen line stays narrow. A forced coordinate the block
  check rejects carries the same measurement in the attempt line
  (`blocked by "<object>" (<layer>) (<measurement>)`), so the point listed for a mistake is
  diagnosed without hovering it at all.
- Every answer the cursor lands on is also written to the log once, exactly as it was drawn and
  with the coordinates it had at that moment: `Hover: Free area: … (x, y, z)`, a beam's line with
  `(beam of this area)`, its lines joined by ` | ` (a spawner's settings, the sheltered area's
  second line, an object's burn radii keyed `burn`). The answer is keyed
  without its coordinates (a spawner by its name alone, since its timer advances every second),
  so crossing one area pixel by pixel writes one line instead of one per frame, and pointing at
  nothing clears the key so the same spot answers again on the next pass. A kind switched off
  names nothing, so it is not logged either.
- Reading that log settled the green sliver at `(519.5, -836.1)` in a `GreydwarfNest` zone
  (4 m radius around `(520.32, -839.88)`): the block ray meets `"wood_floor(Clone)/collider"`
  (`piece`) there, its footprint is built and covers the point, and the collection still never
  had it. The mask was never the limit — the length of the query was: the same disc radius asked
  as a single capsule of 10 km returned 23 colliders and lost that one, while a column of 8 km
  lost it too (21 colliders) and 4 km and 2 km (24) and 1 km, 500 m, 250 m and 100 m (25)
  returned it. PhysX stops reporting colliders near the axis of a capsule once it is
  long enough, and the piece — straddling the rim, its bounds 4.94 m from the axis and 2.83 m
  wide — was one of those lost.
- `SpawnZoneObstacles.Gather` therefore asks the column the game's block check covers in segments
  of `SegmentLength` (1 km, 10 queries instead of 1), each kept once by instance id, and
  `Collect` builds the footprints from that. Consecutive segments share an endpoint and each
  capsule's end cap reaches a radius beyond it, so nothing falls between two of them. After that
  change the same forced coordinate answers `its footprint is painted over this point`, and no
  free-area line is logged for it any more. Nothing here has been seen on screen by the
  assistant: it is read from the attempt lines of `LogOutput.log`.
- The spawner itself answers the cursor as well, with or without a captured zone: `SpawnerInfo`
  (`SpawnerInspector/SpawnerInfo.cs`) prints the lines the ESP mod prints for a `SpawnArea` —
  `Timer: <elapsed>/<interval> seconds (<percent>)` (`m_spawnTimer`, `m_spawnIntervalSec`),
  `Area: <m_spawnRadius> m radius`, `Trigger: <m_triggerDistance> m`,
  `Near limit: <near>/<m_maxNear> within <m_nearRadius> m` and
  `Far limit: <total>/<m_maxTotal> within <m_farRadius> m` — under the spawner's name and
  coordinates, read fresh every frame so the timer keeps advancing. `near`/`total` come from
  `SpawnArea.GetInstances`, private in the assembly and read by reflection (the same lookup the
  attempt patch uses); the limits are plain fields and still show as `?` counts if that lookup
  ever fails. The pick is a plain `Physics.Raycast` (200 m) followed by
  `GetComponentInParent<SpawnArea>()`; the zone spawners are invisible placeholders with no
  collider, so the spawner of the painted zone is also accepted when the ray passes within a
  metre of it. A spawner wins over the area fill and the beams, and its label sits where the area
  label does (`Text/Hover label position X` / `Y`). A spawner type switched off answers nothing
  there either (see per spawner type), so the cursor falls through to the fill of whatever zone
  does cover that spot.
- The two summary lines (`FindSpawnPoint: ...` and `Spawn zone: ...`) are drawn as one block by
  `HudHeader` (`SpawnerInspector/HudHeader.cs`): the spawn point line, then the zone line directly under it
  at the style's `lineHeight`, so they share a style, a colour and a left edge instead of each
  HUD placing its own line. Each line is drawn on its own freshness, so an older capture keeps
  its line out without moving the other.
- The overlay speaks about one spawner at a time: the nearest to the player, found by
  `SpawnerFocus` (`SpawnerInspector/SpawnerFocus.cs`), which keeps the list of `SpawnArea` components
  (rebuilt every two seconds, the game keeping no registry of its own) and picks the closest
  once per frame, shared by every HUD asking in that frame. Several spawners can stand next to
  each other, and each of them captures its zone, traces its points and logs as it attempts a
  spawn, so before this the overlay jumped from one to the next, every attempt overwriting the
  picture of the spawner before it. `SpawnerFocus.Shows(spawner)` — its type switched on and
  this spawner the nearest — now gates the zone capture, the trace, the attempt log and the
  tally, and `SpawnZoneMap.TryGetRecent` / `SpawnPointTrace.TryGetRecent` hide whatever belongs
  to a spawner out of focus, so walking closer to another spawner clears the picture instead of
  leaving it drawn under that one. The label the cursor names (`SpawnZoneHover`) still follows
  the cursor: it is asked for on purpose, not painted.
- The text of both lines is configurable. `Text/Spawn point line` and `Text/Spawn zone line`
  hold a template each, defaulting to the lines described above, and a placeholder is a name in
  braces replaced by its value: `{tried}`, `{no_ground}`, `{blocked}`, `{grounded}`,
  `{result}` (`ACCEPTED #N`, `no valid point`, or `not tried`), `{reason}` (why the last attempt
  could not spawn, in parentheses and followed by `  |  ` so it reads right after the label,
  empty when the spawn was possible), and that spawner's session tallies `{spawns}`
  (accepted out of all its attempts,
  drawn as `5/10 (50%)`), `{spawns_accepted}`, `{spawns_blocked}` and `{spawns_odds}` (per cent)
  for the spawn point line; `{zone}` (diameter in m), `{Y}` (the disc's plane
  height), `{objects}`, `{blocked_areas}`, `{open_areas}`, `{no_ground_regions}`,
  `{blocked_area}`, `{no_ground_area}` and `{accepted_area}` (m²), `{blocked_per_try}`,
  `{accepted_per_try}`, `{blocked_odds}` and `{accepted_odds}` (per cent), `{tries}`,
  `{sheltered_areas}`, `{sheltered_area}` and `{creature_burn_area}` (m²) and
  `{sheltered_per_try}` (per cent, the sheltered values reading `n/a` when no creature could be
  read) for the zone line. `{name:format}` formats a number with that format, invariant culture, so
  `{zone:F1}` is one decimal and a bare `{zone}` keeps every digit the float holds; a name the
  line does not provide is drawn as written, so a typo is visible rather than fatal.
  `HeaderText` (`SpawnerInspector/HeaderText.cs`) does the substitution per frame, so an edit applies
  without a restart, and `HudHeader.SelfCheck()` runs at startup with the other checks: it
  formats each default template against the values its own line provides and logs a warning for
  any name left over. A setting is stored on one line, so `\n` in a template is drawn as a line
  break and `\\` as a backslash (any other `\` is kept as written). `HudHeader` therefore steps
  below the spawn point line by the height it was actually drawn at, so a broken line does not
  run into the zone line.
- `SpawnCounter` (`SpawnerInspector/SpawnCounter.cs`) tallies the traced `FindSpawnPoint` calls, one accepted
  or one blocked per call, recorded by `SpawnPointTrace.EndFind`, and it keeps one tally per
  spawner **object**: the dictionary is keyed by the spawner's `GetInstanceID()`. The name will
  not do — world spawners share the prefab's name, so keying by it merged every spawner of one
  creature into a single total. `SpawnPointTrace.BeginFind` stores the spawner with the trace, so
  the spawn point line prints the tally of the spawner whose last attempt it describes, and each
  spawner starts from zero instead of inheriting another's numbers. It is deliberately session
  only: the counts are a plain static dictionary with no config entry, so closing the game starts
  them over and nothing about them reaches the disk. They last as long as the spawner objects
  themselves, so a reloaded world, which creates new spawner objects, starts over as well. The
  line prints them through `{spawns}`, which rounds the share to whole per cent.
- The spawn point line is drawn for a refused attempt as well. `SpawnArea.SpawnOne` checks the
  creature limits — `nospawn`, the near limit, the total limit, an empty prefab list — before it
  ever calls `FindSpawnPoint`, so such an attempt samples no point and would leave the HUD blank.
  `SpawnAreaSpawnOnePatch` therefore arms the attempt with `SpawnPointTrace.BeginAttempt()` and,
  on a failure, hands its own `DescribeFailure` reason to `SpawnPointTrace.RecordFailure`: the
  reason is kept with a fresh capture time, and when no point was sampled the previous attempt's
  points are dropped, since they belong to another spawner and would be read as this one's. The
  line then reads `FindSpawnPoint: (too many creatures nearby (3/5))  |  0 tried  |  …  |  not
  tried  |  spawns 0/0 (0%)`, `TryGetRecent` accepting a trace whose reason is set even with no
  point in it. A refused attempt is not tallied: `SpawnCounter` counts `FindSpawnPoint` calls,
  and this one made none.
- Both texts are configured in the `Text` section, each on its own: `Header font size` and
  `Hover label font size` (8-48, both default 13), `Header position X` / `Header position Y`
  (default 12 / 12) placing the block's top-left corner in screen pixels, and
  `Hover label position X` / `Hover label position Y` (default 12 / 48) placing the hover label
  at a fixed spot on the screen: following the cursor made the text tremble with every mouse
  move, so only its content changes now. Its origin is the screen centre, so 0 / 0 puts the
  label's top-left corner there.
  `Header colour` and
  `Hover label colour` sit in the same section but are bound by `SpawnZoneColors`, so they take
  `#RRGGBBAA` or a Unity colour name like the tints; they are assigned to the styles every frame,
  so an edit applies on the next one.
- The header reports `Ø`, the plane's `Y`, the number of blocking objects, how many separate
  areas the disc is split into (blocked ones, touching outlines merge, so two opposite objects
  count as two; and open ones, no object at all ⇒ one open area) and how many regions the terrain
  covers. Each of those counts is the number of areas of the grid, which is also the number of
  beams of that kind. It ends with the three **surfaces** in m² — blocked, no-ground and
  accepted — counted in one pass over the grid's cells: one cell's area times the cells of that
  state, so a cell is one state however many outlines cover it, the three add up to the disc and
  two overlapping footprints count once instead of twice. The line then gives the odds, first
  for one draw and then for the whole attempt. `SpawnArea.FindSpawnPoint` picks each point's
  angle and its radius on their own — an integer-degree direction and `Random.Range(0f,
  m_spawnRadius)` — so the draws are uniform over the radius, not over the surface: a ring near
  the middle is drawn as often as a ring of the same width at the rim, and a kind of ground's
  share of the surface is not its chance of being picked. The grid therefore weighs every cell
  by how often that radius lands in it (`SpawnZoneRegions.DrawChance`) and normalises the three,
  so `per try: …% blocked, …% accepted` are shares of one draw and add up with the no-ground
  share to 100%. The number of draws is the one the attempt count setting gave that spawner (see
  Attempt count), read through `SpawnerTypes.AttemptsFor` like the patched loop reads it, so
  `{tries}` and the odds follow an edited setting instead of staying at ten. A spawner only
  fails when every draw lands on ground the game rejects, so those independent draws give
  `1 - (1 - accepted)ⁿ` for the spawner handing out a spawn and its complement,
  `(1 - accepted)ⁿ`, for `blocked` at n tries — the surfaces before it say whether that failure
  was an object or the terrain. The accepted surface is the green ground (the disc minus the
  blocked and the terrain-covered parts); the note that lists a free area the game rejects, if
  there is one, is the authority on those. The grid samples each cell at its middle, so an edge
  is placed to within half a cell (`1 cm` at the usual 2 m radius).
- Those two counts are the areas that hold a point (or an object), not the ones the geometry
  paints: a free area whose point the game rejects is not counted, so the header can never
  announce an open area while the attempt log lists `none`.
- Each counted area gets a vertical beam through its middle (3 m high), in the tint of its own
  kind: green for an open area, orange for a blocked one and red for a no-ground region.
  `Beams/Show open area beams`, `Beams/Show blocked area beams` and
  `Beams/Show no-ground area beams` (all default `true`) hide one kind each, so a crowded zone
  can show only the kind being looked at. `Beams/Show sheltered area beams` (default `true`) adds
  the open areas no fire reaches a creature body on and its body fits in, one beam per area, in
  the `Sheltered area` colour: green says where a spawn lands, and those beams say where it lands
  out of every fire with room for the creature. The point is the cell farthest from the area's edges
  (a chamfer distance field over the grid), i.e. the middle of its widest part: averaging the
  cells of an area that curves around an object gives a point in the gap, and a cell hugging the
  object would put the beam, and the listed coordinate, against the edge.
- Open and free are distinct words: a **free** area is ground the overlay paints green because
  no collected obstacle outline covers it, an **open** area is a free area holding a point the
  game itself accepts. A free area where no tested point is accepted is never called an open
  area, so the attempt log appends those with their middle and the check that rejected it:
  `(1 of 1 free area(s) painted green without a spawnable point: (12.3, 45.6) blocked by "<object>" (<layer>))`.
  The hover label follows the same split: the green fill names a free area, a beam (which only an
  accepted point gets) names an open area.
- A green area the game rejects is repaired, not just reported, and the areas are counted again —
  up to `MaxSweeps` (3) times, and only while something was painted. The last sweep of those never
  repairs: a paint only pays when a recount follows it, so it validates alone, and the counts, the
  beams and the note it ends with then all describe the same fill. The centre is not the only
  point an area is judged by: up to nine are tested (`SpawnZoneRegions.TryPoints`), the middle
  first, then the roomiest cell of each third of the area's own bounds. The middle is the cell
  farthest from the edges, which on a slope is the highest ground of the disc — the terrain can
  stand above that one point while the rest of the area takes spawns, as the server does with its
  own draws — so an area is written off only when every tested point fails, and the first point
  the game accepts becomes the area's beam and the coordinate the log hands out. What gets
  painted depends on the check that rejected those points:
  - `IsBlocked` rejected it: the game's own block ray is replayed
    (`SpawnZoneObstacles.Blocker`) and the collider it meets is painted orange, with the blocked
    footprints.
  - `FindFloor` rejected it: that ray leaves from 1 m above the point and only meets nothing when
    it starts *inside* a collider. An object spanning that start (a rock, or a piece the point is
    buried in) is named by the block ray (`SpawnZoneObstacles.Enclosing`, which keeps the first
    hit only when its collider spans the start's height, so a roof overhead is not blamed) and
    painted orange when `m_onGroundOnly` is set — the block ray would hit it too — and red, with
    the no-ground regions, when it is not. With no such object, only the terrain stands above the
    point, and the whole free area is painted no-ground from the outline of its own grid cells
    (`SpawnZoneRegions.TryOutline`): the ground a floor check rejects stops looking spawnable
    whatever the heightmap says about it.
  An object the overlap query missed therefore still stops the ground it covers from being offered
  as a free area, and the note above only survives a rejection painting cannot fix (`outside the
  disc`, a collider with no usable outline, or a zone walled in by more pieces than the sweeps
  cover). A painted collider is deduplicated by instance id, so the same object cannot extend the
  sweeps.
  The note is printed with the area's middle in the same `(x, z)` form as the listed
  coordinates, and the reason is the first failing check at that middle: `outside the disc`, `blocked by "<object>" (<layer>)`, or `no floor
  under the point` — with `(<object> stands in the column)` when an object is what the ray starts
  inside. Several such areas are separated by `; `.
- The note also reports the areas the capture had to repaint, since those no longer stay green to
  explain themselves:
  `2 free area(s) painted no-ground, the floor check rejecting every point tested in them:
  (12.3, 45.6) no floor under any point tested; (13.4, 46.2) no floor under any point tested`.
- `SpawnZoneRegions` counts those areas on a grid (384 cells across the disc's bounding square,
  i.e. about `1 cm` at a 2 m radius, four-way flood fill, three states: open, blocked by an
  object, covered by terrain). The grid is bounded by the very ring polygon the overlay fills,
  and no area is discarded however small it is: it is counted and beamed like any other open
  ground. The grid is only used for the counts and the beam positions;
  the overlay itself stays made of exact polygons.
- The tested points and the painted outlines are grid cells turned back into world coordinates,
  so `SpawnZoneRegions.SelfCheck()` (run at startup with the other two) builds a disc far from the
  world origin with an island covering its left half, and checks that every tested point and every
  outline vertex lands back on that disc: a centre taken from anywhere else would hand out
  coordinates outside the zone, which only somebody reading the attempt log would catch. It then
  counts the same disc once more with the island passed as a wall at the body's own height, and
  checks that the ground the body's half width crowds along the chord the island cuts is the
  band it should be (`NoRoomArea`, about 4 m² of it, neither none nor all of it), so a rule
  asking for no room or for twice the width both fail it, while the sheltered split leaves that
  band out of the sheltered share, which is the open ground minus it.
- The cost per capture is one overlap query, a few projections, one flood fill per free area for
  its tested points, and up to nine `FindFloor`/`IsBlocked` pairs per free area (the validation
  described above), far less than the old grid. It
  runs once per spawn attempt, from the `SpawnAreaSpawnOnePatch` prefix in
  `SpawnerInspector/SpawnAreaSpawnOnePatch.cs`, before `FindSpawnPoint` runs, because the attempt log
  prints the open areas of the zone.
- `SpawnZoneNoGround` (`SpawnerInspector/SpawnZoneNoGround.cs`) adds the ground the game's floor check
  rejects. Every attempt runs `ZoneSystem.FindFloor` on the sampled point, which casts from one
  metre above the spawner's own height, so a point whose terrain stands higher than that finds no
  floor and can never spawn however open the disc looks there; on rising ground that is a thin
  crescent along the rim, where the overlay used to paint green. The region is the terrain's
  contour at that height: `Heightmap.GetHeight` sampled on a 64-cell grid over the disc's
  bounding square (about 6 cm at a 2 m radius) with one ring of vertices pinned below the height
  so every contour closes, then traced with marching squares and clipped to the disc like a
  footprint. Unlike `IsBlocked`, it does not depend on `m_onGroundOnly`: the floor check always
  runs. The contour only measures the terrain, so a built floor standing under the limit line
  makes `FindFloor` succeed there while the region stays painted red for a spawner without
  `m_onGroundOnly`; with it, that floor is an obstacle instead and is painted orange, its centre
  rejected with the rest.
- Those regions are merged with the footprints for the area count, so the ground they cover is a
  blocked area and never becomes a listed open area, and the attempt log stops offering a
  coordinate there. They keep their own red tint (fill and outline) rather than the orange of the
  objects, so the two reasons stay readable apart.
- `no ground` is otherwise not a zone state: `FindFloor` only gates the ring, the footprint
  vertices and the listed centres, while the attempt overlay still shows candidates that found
  no floor. The contour comes from `Heightmap`, so a spot the heightmap calls low but a collider
  covers is still caught as an object, not as no ground.
- The sampling is continuous — `Random.Range(0f, m_spawnRadius)` along an integer-degree
  direction, verified on the assembly — so no open area is set apart for being hard to hit: a
  sliver of a few square centimetres is still spawnable ground, and the map treats it as such,
  the attempt count only deciding how likely it is to be drawn.
- `IsBlocked` is only consulted when `m_onGroundOnly` is set; when it is off, no column check
  applies and only `FindFloor` gates every point, which is what the red no-ground regions paint.
- The prefab argument does not change the result: `FindSpawnPoint` only samples from the spawner
  position, radius and `m_onGroundOnly`.
- Both overlays expire after 20 seconds and fade over the last 3.

## Attempt count

`FindSpawnPoint` guards its retry loop with a constant in its own IL (a literal followed by
`blt`, `10` in the versions seen so far). `SpawnAttemptsPatch` (`SpawnerInspector/SpawnAttemptsPatch.cs`)
rewrites that constant into `ldarg.0` + the game's own literal + a call to
`SpawnAttemptsPatch.AttemptsFor(SpawnArea, int)`: the loop sits at the bottom of the method body,
where argument 0 is the `SpawnArea`, so the count can be the spawner's own, and the game's number
travels into the call so the setting can hand that very number back.

The count is never copied into the mod. `SpawnAttemptsPatch.Bind()` reads it from the original
method at startup with `PatchProcessor.GetOriginalInstructions` (the transpiler also refreshes it
from the instruction it replaces), so a game update changing the literal changes what `-1`
keeps, and no stale ten is left to mistake for the game's own. The literal is accepted in any
`ldc.i4` form and for any positive value, and the last constant/branch pair in the method is
taken for the retry loop, since that loop is the method's last one.

The answer comes from the BepInEx setting `Spawn/FindSpawnPoint attempts` in
`BepInEx/config/orax.SpawnerInspector.cfg` (-1 to 100000, default -1) while the mod applies to that spawner
type, and from the game's own count when its switch is off (see per spawner type), so a type
switched off runs its own attempts whatever the setting says. `-1`, the default, hands back the
constant the method carries, so the loop runs exactly as the game wrote it; any negative value
does the same. `0` is a real count: the candidate loop never runs, so the spawner tests nothing
and cannot spawn.

`Spawn/Block spawns` (default off) overrides that count while checked: `AttemptsFor` answers `0`,
so the loop never runs and nothing spawns, whatever the count setting says. It goes through the
same per-type switch, so a spawner type the mod does not apply to keeps its own count. Forced
spawn points do not use the count (their own prefix returns before the loop), so they still
spawn while it is checked, exactly as they do with the count set to `0`. The zone line's `{tries}`
and odds read the same answer, so they show `0` and `0%` as well.

The transpiler reads the setting on every call, so editing the config applies to the next
attempt without restarting, and the zone line's odds use the same count through
`SpawnAttemptsPatch.AttemptsFor`. When no such loop is found (a game update reshaping the
method), it logs `FindSpawnPoint's retry loop was not found: the attempt count setting does not
apply to this game version.` and leaves the method untouched; the startup scan warns on its own
when it cannot read the count. Spawns are server-authoritative, so in multiplayer the mod has to
run where spawning happens.

## Spawn interval

The BepInEx setting `Spawn/Spawn interval` in `BepInEx/config/orax.SpawnerInspector.cfg` changes the seconds a
spawner waits between two spawn attempts (default `-1`, which leaves every spawner its own
interval). The delay belongs to the spawner, not to `FindSpawnPoint`: the attempt count setting
says how many points one attempt tests, this one says how often an attempt runs.

`SpawnArea` keeps the delay on itself as `m_spawnIntervalSec` (30 s by default, 6 s on
`Spawner_DraugrPile`), and `UpdateSpawn` grows `m_spawnTimer` by 2 before comparing the two. The
`Awake` of the spawner calls `InvokeRepeating("UpdateSpawn", 2f, 2f)`, so the timer ticks every two
seconds and only while the spawner's `ZNetView` owns it, is inside the active area and has a
player within `m_triggerDistance`; the rest of the attempt follows reasons 1 to 5 above.

`SpawnIntervalPatch` (`SpawnerInspector/SpawnIntervalPatch.cs`) prefixes `SpawnArea.UpdateSpawn` and writes the
configured value into `m_spawnIntervalSec` just before the method reads it. The game's own number
is captured the first time each spawner is seen and kept in a `ConditionalWeakTable` keyed by the
spawner, so:

- `-1`, the default, hands back the prefab's number instead of a number written in the mod, and
  restores it in place if the setting is changed back while the game runs.
- A spawner type switched off in `Spawners` keeps its own interval whatever the setting says, and
  loses an override that was applied before its switch was turned off.
- The number is read on every tick, so an edited config applies without a restart, and the timer
  `SpawnerInfo` draws under the cursor (`Timer: <elapsed>/<interval> seconds`) shows the value the
  game is actually using.
- A spawner the world has not created yet is untouched, so nothing is written before it exists.

The timing is the game's own grain: the timer is only advanced every two seconds, so an interval
fires on the first tick **after** it. The body pile's own 6 s spawns at its 8 s tick, and so does
`6` here; a value under 2 s spawns on every tick, i.e. every 2 s, and `0` (as the setting's range
allows) does the same. That tick is the game's own unless `Spawn/Spawn timer tick` is lowered, see
below. A longer interval applies from the timer's current value, a shorter one fires on the next
tick when the timer already passed it. Spawns are server-authoritative, so in multiplayer the mod
has to run where spawning happens, like the attempt count.

Only `SpawnArea` spawners are covered, like the rest of the mod: `CreatureSpawner` respawns on its
own timer and `SpawnSystem` spawns zone creatures, and neither is patched here.

## Spawn timer tick

The BepInEx setting `Spawn/Spawn timer tick` in `BepInEx/config/orax.SpawnerInspector.cfg` (default `-1`,
range `-1` to `2`) says how often a `SpawnArea` checks its own spawn timer. `-1` keeps the game's
two seconds, and so does any value of 0 or less.

The game's grain is two seconds in two places, and both have to change for a spawn interval under
two seconds to be real:

- `SpawnArea.Awake` starts the check with `InvokeRepeating("UpdateSpawn", 2f, 2f)`, so the method
  only runs every two seconds;
- `UpdateSpawn` adds that same two seconds to `m_spawnTimer`, then compares it with
  `m_spawnIntervalSec`.

`SpawnTickPatch` (`SpawnerInspector/SpawnTickPatch.cs`) changes both:

- the repeating rate is re-installed on the spawner, `CancelInvoke("UpdateSpawn")` then
  `InvokeRepeating("UpdateSpawn", tick, tick)`, as soon as the tick asked for differs from the one
  the spawner runs with. The rate this mod installed is kept per spawner in a
  `ConditionalWeakTable`, so the game's two seconds come back when the setting is `-1` again or
  the type is switched off in `Spawners`;
- the `2` in `UpdateSpawn` is replaced by the same configured number, by a transpiler that looks
  for the `ldc.r4 2` followed by `add` — the approach the attempt count takes for its loop. The
  number is read on every tick, so an edited config applies without a restart. When the literal
  is not found (a game update reshaping the method), no rate is re-installed either, so the
  game's own two seconds stay as they are, and a warning names it.

The real delay between two spawns is the interval rounded up to the next check, with at least two
checks when the two are equal: the comparison is `m_spawnTimer > m_spawnIntervalSec`, so a timer
that lands exactly on the interval does not fire yet. A tick of `0.1` with an interval of `0.1`
therefore tries every `0.2 s`, and `0.05` with `0.1` tries every `0.15 s`. The game makes at most
one creature per check.

A tick longer than the interval wins over it, since an attempt waits whole ticks: with the tick
left at the game's `2` and an interval of `0.1`, the spawner tries every `2 s` and the interval
has no effect. `SpawnIntervalPatch` therefore passes the delay the spawner really holds and the
tick `SpawnTickPatch.TickFor` gives it to `SpawnTickPatch.WarnIfTickBeatsInterval` on every tick,
and that method writes one warning per combination of the two — not one per tick, which would
bury the log: `Spawn timer tick 2 s is longer than the spawn interval 0.1 s: the spawner tries
once every 2 s, so lower the tick for the interval to apply.` The wait it names is
`(floor(interval / tick) + 1) * tick`, the interval rounded up to whole ticks. A type switched
off in `Spawners` is left out, and the warning is ungated, like every warning that names
something which does not work.

A small tick runs the game's own checks (owner, active area, player in range) that many times per
second for every spawner, so the cost follows the tick and the number of spawners. Spawns are
server-authoritative, so in multiplayer the setting matters where spawning happens. Only
`SpawnArea` spawners are covered; `CreatureSpawner` and `SpawnSystem` keep their own timers.

`General/Enable` off, and `SpawnerInspector.Apply()` lifting the patches, puts every spawner this setting
hurried back to the game's two seconds (`SpawnTickPatch.Forget()`), so nothing keeps checking its
timer many times a second after the mod is switched off.

## Maximum creatures

The BepInEx setting `Spawn/Maximum creatures` in `BepInEx/config/orax.SpawnerInspector.cfg` (default `-1`,
range `-1` to `100`) says how many creatures a spawner may keep before it stops spawning. `-1`
leaves every spawner its own limits, the pair its prefab carries.

`SpawnArea` guards its attempts with two counts of its own (`GetInstances`, read again by the
failure line), and `SpawnOne` refuses the spawn as soon as either is reached:

- `m_maxNear`, the creatures of the spawner's own kinds within `m_nearRadius` (10 m and 3 by
default; 20 m and 2 on a body pile), i.e. `too many creatures nearby`;
- `m_maxTotal`, the same kinds within `m_farRadius` (1000 m and 20 by default; 100 on a body
pile), i.e. `too many creatures in the area`.

`MaxCreaturesPatch` (`SpawnerInspector/MaxCreaturesPatch.cs`) prefixes `SpawnArea.UpdateSpawn`, like the
interval setting, and writes the configured number into **both** fields just before the method
reads them. Both take the same number on purpose: the near count is the one that stops a spawner
working close to it, so a cap on `m_maxTotal` alone would change nothing while fewer creatures
stand near it. The prefab's own pair is captured per spawner in a `ConditionalWeakTable`, so:

- `-1`, the default, hands the prefab's pair back instead of numbers written in the mod, and
  restores it if the setting is changed back while the game runs;
- a spawner type switched off in `Spawners` keeps its own limits, and loses an override applied
  before its switch was turned off;
- the number is read on every tick, so an edited config applies without a restart, and the two
  lines `SpawnerInfo` draws under the cursor (`Near limit: <near>/<m_maxNear> within ...`,
  `Far limit: <total>/<m_maxTotal> within ...`) show the numbers the game is really using;
- the failure line names the same numbers, e.g. `too many creatures nearby (10/10)`;
- both are public fields of the component, so the game's own checks read them with nothing else
  patched, and a creature the player kills frees its slot on the next tick.

The counts are the game's own and follow `IsSpawnPrefab`: every living, untamed creature whose
name starts with one of the spawner's prefab names counts, including ones another spawner made.
A cap of 10 can therefore be reached by creatures the spawner did not create, exactly as the
vanilla limits are.

Only `SpawnArea` spawners are covered, like the rest of the mod: `CreatureSpawner` and
`SpawnSystem` keep their own limits.

## Forced spawn points

The BepInEx setting `Spawn/Forced spawn points` in `BepInEx/config/orax.SpawnerInspector.cfg` forces
spawns onto predefined world coordinates. Format: `x, z` pairs separated by semicolons, e.g.
`12.3, 46.7; 14.0, 45.1` (a three-number `x, y, z` entry is also accepted; `y` is ignored
because the spawn height comes from the floor check, as in vanilla). Values are parsed with
`CultureInfo.InvariantCulture`, so the decimal separator is always `.`. Empty (the default)
keeps the vanilla random search.

- `ForcedSpawnPoints` (`SpawnerInspector/ForcedSpawnPoints.cs`) parses the setting and keeps only the
  points inside a spawner's spawn disc: the vanilla sampling offsets horizontally from
  `transform.position` by at most `m_spawnRadius`, so the test is an XZ distance. One
  setting can therefore drive several spawners; a point outside every zone never applies.
- When at least one point applies, the `FindSpawnPoint` prefix in
  `SpawnerInspector/SpawnPointPatches.cs` skips the vanilla random loop (the prefix returns `false`)
  and tries each forced point with the same checks as vanilla: `ZoneSystem.FindFloor`, plus
  `ZoneSystem.IsBlocked` when `m_onGroundOnly` is set. The first point that passes is
  returned at `height + 0.1f`, exactly like a vanilla candidate.
- There is no random fallback: if every forced point fails the check, the spawn attempt
  fails with `no forced coordinate passed the ground check` (see reason 5b). A spawner with
  no forced point in its zone is unaffected and keeps searching randomly.
- The prefix logs `spawner_name is forcing spawn at (x, z), ...` before trying the points,
  so the config's effect is visible in the log. Both the forced points and their ground
  checks are recorded by `SpawnPointTrace`, so the debug HUD shows them like any other
  candidate.
- The setting is read on every `FindSpawnPoint` call, so editing the config applies to the
  next attempt without restarting.

## Allowed enemies and levels

The BepInEx setting `Spawn/Allowed enemies` in `BepInEx/config/orax.SpawnerInspector.cfg` fixes which prefabs
a `SpawnArea` spawns and at which level. Format: `Name, level` entries separated by semicolons,
e.g. `Greydwarf,1;Greydwarf,2` spawns only level 1 and 2 Greydwarfs. The name is the prefab's own
name (`Greydwarf`, `Greydwarf_Shaman`, `Draugr`…), compared without case; the level is an integer
of at least 1. Empty (the default) keeps the vanilla rolls.

- Vanilla picks the prefab by weight (`SelectWeightedPrefab`) and then rolls the level upward
  with `GetLevelUpChance`, `m_minLevel` to `m_maxLevel`; a level can therefore only be observed
  by waiting for the roll. The setting replaces both steps.
- `SpawnPrefabFilter` (`SpawnerInspector/SpawnPrefabFilter.cs`) postfixes `SpawnArea.SelectWeightedPrefab`
  and returns a **copy** of the chosen `SpawnData` with `m_minLevel` and `m_maxLevel` both set to
  the listed level. `SpawnOne` reads the prefab and the level range from that returned object,
  so `SetLevel` is then called with exactly that level (the game's own loop leaves `i` at
  `m_minLevel` when the range is one wide, and skips `SetLevel` entirely at level 1, its
  default). The spawner's own prefab list is never mutated.
- A prefab the spawner lists but the setting does not is never spawned from it; a spawner whose
  prefabs are all unlisted spawns nothing (the postfix returns `null`, which `SpawnOne` treats
  as `no prefab`). A listed `(name, level)` pair the spawner does not carry is ignored.
- Between listed pairs the pick stays weighted by the prefab's `m_weight`, divided by the number
  of levels listed for that prefab, so listing an enemy twice weights its levels and not the
  enemy: the spawner's own mix of creatures survives the filter. A spawner whose listed weights
  are all zero picks a listed level evenly instead of spawning nothing.
- The filter follows the per spawner type switch like every other rewrite, so a type switched off
  in `Spawners` keeps the vanilla rolls whatever the setting says. It does not follow the focus:
  it applies to every `SpawnArea` whose type is switched on, near the player or not.
- When the filter picked the enemy, the success log names it:
  `spawner_name spawned an enemy successfully at (x, z), Greydwarf at level 2. Open areas ...`.
  Without the setting the line is unchanged.
- The setting is read on every selection, so editing the config applies to the next attempt. Only
  `SpawnArea` spawners are covered: `CreatureSpawner` and `SpawnSystem` roll their own prefabs
  from their own tables and are not patched by this mod.

## Creatures do not push each other

The BepInEx setting `Spawn/No creature pushing` in `BepInEx/config/orax.SpawnerInspector.cfg` (default off)
stops the creatures a spawner spawns from pushing each other apart. Every creature carries the
capsule `Character.m_collider` on its own object and moves through its `Rigidbody`, so two bodies
standing closer than their two radii shove each other away. `SpawnArea.FindSpawnPoint` only checks
the floor and, when `m_onGroundOnly` is set, the block ray: it never looks at the creatures already
there, so two of a spawner's own spawns can land on top of each other and be pushed apart inside
the disc.

- `CreaturePushing` (`SpawnerInspector/CreaturePushing.cs`) keeps the bodies a spawner made while the setting
  is checked and tells each new one to ignore the ones before it: `Physics.IgnoreCollision` on the
  two root capsules, both ways. The bodies then overlap instead of shoving each other. Terrain,
  pieces, boats and the player are other layers and still collide with them.
- The creature is caught as it wakes: `Character.Awake` is postfixed, and the `SpawnOne` prefix
  opens a window around the attempt. `SpawnOne` instantiates one creature and activates it, so
  that creature's `Awake` runs inside the call and lands in the list the attempt closes in its
  postfix. Any other character waking in the game finds no attempt running and is left alone.
- The setting does not follow the focus: it applies to every `SpawnArea` whose attempt runs, near
  the player or not, so a spawner keeps pairing its creatures after the player walks away. It is
  read on every spawn, so unchecking it takes effect at once: the pairs it made collide again
  (`SpawnerInspector.Apply()` also clears them when the mod is switched off).
- Local only: physics runs on the client that simulates the body, and nothing is written to a ZDO
  or sent over the network, so in multiplayer the bodies the server simulates keep pushing.
- Only `SpawnArea` spawners are covered: `CreatureSpawner` and `SpawnSystem` are not patched.

## Player body

`Player/Be a creature` in `BepInEx/config/orax.SpawnerInspector.cfg` (default `false`) draws the local player
as `Player/Creature prefab` (default `Greydwarf`) and gives him that creature's collider, so the
fires placed around a spawner can be checked against the volume a creature the spawner produces
really has. It is a local test switch: the player object keeps its layer (the one
`Character.UpdateLayer` maintains), its rigidbody, its controls and its position, and nothing is
written to a ZDO or sent over the network.

- The collider is the part that matters: the game's fire damage (`Aoe.FindHits`, an
  `OverlapSphere` or `OverlapBox` on the `character` layers, then `Projectile.FindHitObject` and
  `GetComponent<Character>`) and `ZoneSystem.IsBlocked` read colliders, never models. The volume
  is read from the collider on the creature prefab's **root**, which is the one
  `Character.m_collider` points at; a prefab whose collider is on a child is not copied.
- The common creature carries a single capsule. That case resizes the player's own
  `CapsuleCollider` (centre, radius, height, direction) instead of replacing it, so the game keeps
  one enabled collider whose `bounds` stay valid for `Character.GetCenterPoint`, cover, stealth
  and the rest, and no hit is counted twice. Any other shape (a box, a sphere, several
  colliders) takes the other path: the player's colliders are disabled, not destroyed, so the
  values many game paths read stay in place, and a copy of each creature collider (type, centre,
  size, radius, height, trigger flag, material; a mesh is made convex for the player's rigidbody)
  is added to the player object itself. Keeping the copies there also keeps the layer the game
  maintains on that object, which is the `character` layer the fire's mask looks for.
- The body is a stripped clone of the prefab, built the way Disguise builds its self view: the
  prefab is deactivated for the `Instantiate`, so no `Awake` runs, and everything but the visuals
  (transforms, `Animator`, `LODGroup`, renderers, `MeshFilter`, particles, lights) is removed
  with `DestroyImmediate`, in several passes, before the clone is activated. It carries no
  `Character`, no `BaseAI`, no `ZNetView` and no collider, so it cannot move, block, be hit or
  reach the network.
- The clone is not parented to the player: every `GetComponentsInChildren` the game runs on the
  player would walk a whole creature. Its transform copies the player's every `LateUpdate`, once
  the game has moved him, so it lands on him before the frame is drawn.
- The player's own renderers and cloth are switched off, and re-scanned every `0.1 s` so gear the
  game spawns later is hidden too. Unchecking the setting (or `General/Enable`, whose switch
  destroys `PlayerBody`) hands back every renderer, cloth, collider and the capsule's own values
  exactly as found, and logs one line.
- One line is logged when the body goes on, naming the volume that now stands for the player, for
  example `Player body: Greydwarf, the player's own capsule now matches its capsule r 0.35 m, h
  1.4 m at (0, 0.7, 0) (was capsule r 0.4 m, h 1.8 m at (0, 0.9, 0)).` A prefab this game version
  does not have, or one without a root collider, logs a warning and leaves the player alone; that
  name is retried at most every `5 s` instead of every frame.

## Piece button

`PieceButton` (`SpawnerInspector/PieceButton.cs`) draws one button on the screen, and pressing it creates a
piece at the centre of the spawner the overlay speaks about: the one `SpawnerFocus.Nearest()`
returns, so the piece lands under the zone that is drawn rather than under another spawner.
The button reads its settings on every frame:

- `Piece/Piece prefab` (default `wood_pole2`) is the prefab's own name, as `ZNetScene.GetPrefab`
  knows it. The prefab is instantiated as it stands, so the new object carries the components a
  placed piece has (`ZNetView`, `Piece`, `WearNTear`); only the placement ghost, the resource
  cost and the rotation from the player's build input are skipped, so the piece is created with
  the prefab's own rotation. A name this game version does not have is logged as a warning and
  nothing is created.
- `Piece/Button position X` and `Piece/Button position Y` (defaults: 12 px from the left, 350 px
  from the top) place the button in screen pixels, with the same convention as
  `Text/Header position`. The button is at least 180 by 22 pixels and grows past that when the
  label needs the room; the zone summary lines sit at the header's own position above it.
- `Piece/Button text` (default `Create {prefab} at the spawner centrer`) is the label, and
  `{prefab}` is replaced by the `Piece prefab` value, so renaming the prefab renames the button
  with it. Braces it does not know are drawn as written. The disabled label, `No spawner in
  focus`, stays fixed: it says why there is nothing to create, not what would be created.
- `Piece/Button font size` (default `13`, from 8 to 48) is the label's font size. The style is
  built from `GUI.skin.button` the first time and rebuilt when the value changes, since a style
  can only be made inside `OnGUI`.
- `Piece/Offset X`, `Piece/Offset Y` and `Piece/Offset Z` (from -1000 to 1000 metres) move the
  spot the piece is created at, in metres along the world axes. X and Z default to `0` and are
  added to the spawner's own `(x, z)` before anything is read, so the terrain height is taken
  at the offset spot and a piece moved sideways follows the ground it is moved over instead of
  floating at the spawner's height. Y defaults to `1` and is added on top of that height: `1`
  lifts the piece a metre off the ground, `0` stands it on the ground and a negative value sinks
  it into it. The offsets are read when the button is pressed, so an edited value applies to the
  next piece.

The centre is the spawner's own `(x, z)`, the point `SpawnZoneMap.Capture` draws its disc
around. The height is the terrain's, read with `ZoneSystem.GetGroundHeight`, whose ray tests the
terrain only: the spawner floats above the ground, and a floor or another piece beside it must
not lift the new piece onto that surface. A piece whose pivot sits at its foot, like a pole, so
stands on the ground instead of being buried in it.

Every creation logs one line, so a piece that landed somewhere unexpected can be found from the
log, with the spot as created (offsets included): `Created wood_pole2 at (530.63, 62.15,
-694.44), the centre of Spawner_GreydwarfNest(Clone) on the terrain.` While no spawner holds
the focus the button is drawn disabled with
`No spawner in focus` instead of disappearing, and a dedicated server draws nothing since it has
no player. The button does not pause the game and follows the mod's `General/Enable` switch like
the overlays.

## Drop cleanup

The BepInEx setting `Drops/Remove drops` in `BepInEx/config/orax.SpawnerInspector.cfg` (default off) removes
the item drops lying on the ground on its own timer, and `Drops/Remove drops interval` (default
60 s, 1 to 3600) says how many seconds pass between two sweeps. It is the game's own console
command `removedrops` ("remove all item-drops in area") put on a timer: `DropCleanup`
(`SpawnerInspector/DropCleanup.cs`) walks every loaded `ItemDrop` and destroys those that pass
the command's own test, in its own order:

- a `Fish` that is not out of the water is left alone, so fish keep swimming;
- an `ItemDrop` whose `IsPiece()` is true is left alone, so an item placed on an item stand or
  built into the world stays;
- the drop's `ZNetView` must exist, be valid and be owned by this client, which is what the
  command checks before it destroys anything.

The whole loaded area is swept, not the player's surroundings: `FindObjectsOfType` only returns
the objects this client has loaded, so the reach follows the zones the way the command's does.
The countdown is real time and only runs while the setting is checked; `Update` adds
`Time.deltaTime`, so a paused game holds it instead of bursting through it on resume, and a
sweep that removed nothing logs nothing. The line `Removed N item drop(s) from the ground.` is
logged for the sweeps that did remove something, while `Log/Log removed drops` (same `Log` section
as the other switches, default `true`) is checked.

The setting is independent of the per spawner type switches and of the spawner under the
cursor: it is not tied to a spawner at all, and the creatures the spawners make are untouched.
Like the command (`isNetwork: false`) it is local: nothing is sent to the server, so in
multiplayer each client removes the drops it owns, and a dedicated server needs the mod to clear
the drops its own players leave behind.

## Notes

- After the five checks above, `SpawnOne()` always returns `true`, and the patch logs
  `spawner_name spawned an enemy successfully at (x, z). Open areas (X, Z): ...` for every
  spawner.
- `GetInstances` is private, so the patch invokes it by reflection to read the
  `near` / `total` counts; if the lookup fails, the reason is reported as
  `unknown reason (GetInstances lookup failed)`.
- The game logic may change on update; the patch mirrors the checks in the same order,
  so keep both in sync.
- The build writes `SpawnerInspector.dll` straight into `BepInEx/scripts/SpawnerInspector/`, which is where Script
  Engine loads it from; never copy it into `BepInEx/plugins/`, where the chainloader would
  load it a second time.
- Script Engine reloads the plugin when the DLL's timestamp changes (a touch is enough, a
  rebuild of unchanged code is not), and that reload re-reads `BepInEx/config/orax.SpawnerInspector.cfg`.
  So a logging flag (`Log spawn zone capture`, `Log hover label`) can be turned on without
  restarting the game: edit the file, touch the DLL, wait for `Loading orax.SpawnerInspector` in
  `LogOutput.log`, and read the `Shelter here:` / `Hover:` lines that follow a capture.

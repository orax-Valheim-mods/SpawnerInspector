**This mod isn't optimized and can cause performance issues. Use it only for testing purposes.**

# Description

Shows how Valheim spawners work in game: each spawn attempt and its failure reason, the spawn points
it tries, and the whole spawn zone with open, blocked, buried, burning and sheltered ground. It can
also log spawns, force spawn points and change spawn settings.

# Installation

This mod is client-side only and has not been tested in multiplayer.

## Using a mod manager (recommended)

You can install the mod using Vortex or Gale.

## Manual

Install BepInExPack for Valheim. Copy the DLL file to
`Steam\steamapps\common\Valheim\BepInEx\plugins\`.

# How greydwarf nests work

- A nest tries to spawn a creature at regular times, but only while a player is near it.
- It first checks that it does not have too many creatures around it already.
- Then it picks which creature to spawn and looks for a free spot near the nest.
- It tries up to 10 random spots. It stops at the first spot that works. If no spot works, nothing
  spawns.
- A spot is refused if a solid object stands in its column: a wall, a floor or a roof. A roof counts
  too, because it is above the spot.
- A built floor also counts as ground. The spot is refused because the floor stands there, not
  because the ground is missing.

This is true for the greydwarf nest. Other spawners, such as the draugr body pile in the crypts, do
not have this rule: they can spawn under a floor.

# Blueprint

You can download the structure's blueprint here:

https://www.valheimians.com/build/greydwarf-farm-with-braziers-infinite-wood-stone-resin/

## How the blueprint was created

The structure is generated using the `generate-farm-greydwarfs.ps1` script, which creates an
`out.txt` file for use with [BatchBuild](https://www.nexusmods.com/valheim/mods/1480). Both
`generate-farm-greydwarfs.ps1` and `out.txt` are downloadable from
[GitHub](https://github.com/orax-Valheim-mods/SpawnerInspector/tree/master/scripts/BatchBuild). Once
the structure was generated with [BatchBuild](https://www.nexusmods.com/valheim/mods/1480), I saved
the blueprint using [PlanBuild](https://www.nexusmods.com/valheim/mods/1125).

## PlanBuild: How to install and basic usage

https://www.valheimians.com/article/planbuild-how-to-install-and-basic-usage/

# Video

GREYDWARF FARM with brazier | Infinite WOOD, STONE...

https://youtu.be/kkMEZDkI5os

# Other mods

I recommend pairing this mod with [SpawnerTester](https://www.nexusmods.com/valheim/mods/5328). You
can also find it on thunderstore.io and hexium.gg.

# Misc.

Source code:
[GitHub repositories for my Valheim mods](https://github.com/orgs/orax-Valheim-mods/repositories)

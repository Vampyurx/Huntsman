# Huntsman

A Dalamud plugin for Final Fantasy XIV. Huntsman is a bestiary of every monster in the game: where it spawns, what it
drops and which hunting log entries it fills. It can also hunt for you, farming a set number of a drop or working
through your hunting log in a couple of clicks.

## Install

Add this URL as a custom plugin repository:

```
https://raw.githubusercontent.com/Vampyurx/Huntsman/main/repo.json
```

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Paste the URL under **Custom Plugin Repositories**, click **+**, tick **Enabled**, and save.
3. Type `/xlplugins`, search for **Huntsman**, and install it.
4. Install the [required plugins](#requirements), then type `/hunt` and check the **Requirements** page.

## Features

- **Bestiary** of every monster, in a sortable, filterable table with level, zone, camps, drops and hunting log entries.
  Flag any camp on the map.
- **Drop lookup**: pick an item and see every monster that drops it.
- **Farm queue**: add items and amounts, then start farming. Huntsman picks the best mob and camp, travels there, and
  stops once every amount is in your bags.
- **Hunting log in 2–3 clicks**: pick a class or Grand Company and a rank. Huntsman hunts every open-world target left,
  lowest level first, and can carry on into the higher ranks. It kills only as many as each entry needs.
- **Smart travel**: teleports to the closest unlocked aetheryte, mounts, and flies or walks with vnavmesh. If a camp is
  empty it moves on to the next camp or mob instead of waiting. It recovers from failed landings on its own.
- **Finds mobs out of sight**: watches every loaded target within a range you set (150 yalms by default) and chases
  them down.
- **Your choice of combat plugin**: BossMod, Wrath Combo or Rotation Solver Reborn.
- **Humanizer**: varied reaction times, targets and paths; breaks every so many kills, spent wandering a city between
  bells, market boards and vendors; varied dodge timing; party invites declined after a short wait.
- **Safety**: auto-revive with a death limit, stops when a Game Master is nearby, pauses in duties, unsticks itself,
  and an optional session time limit.
- **When finished**: stay where you are, Return, or teleport to an aetheryte of your choice.
- **Requirements page** that shows which needed plugins are installed and turns green when you are ready.

## Requirements

Huntsman bundles no other plugins. Install these from their own repositories so they stay up to date:

| Plugin | Needed for | Repository |
| --- | --- | --- |
| vnavmesh | Moving (required) | `https://puni.sh/api/repository/veyn` |
| BossMod, Wrath Combo or Rotation Solver Reborn | Fighting (at least one) | veyn, `https://love.puni.sh/ment.json`, `https://raw.githubusercontent.com/FFXIV-CombatReborn/CombatRebornRepo/main/pluginmaster.json` |

## Commands

- `/hunt` opens the window.
- `/hunt stop` stops a running hunt.

All options live under **Settings** (General, Humanizer and Appearance tabs).

## Data sources

| What | Source |
| --- | --- |
| Mob names, zones, items | Game sheets via Dalamud |
| Spawn points and drops | [LuminaSupplemental.Excel](https://github.com/Critical-Impact/LuminaSupplemental) |
| Mob levels | `Huntsman/Data/moblevels.json`, from [FFXIV Teamcraft](https://github.com/ffxiv-teamcraft/ffxiv-teamcraft) |
| Hunting log targets | `Huntsman/Data/huntinglog.json`, from [Hunty](https://github.com/Infiziert90/Hunty) |

## Building from source

Needs the .NET 10 SDK and Dalamud's dev files. On Windows with XIVLauncher installed, `dotnet build` finds them.
Elsewhere, unzip Dalamud's `latest.zip` (from the `goatcorp/dalamud-distrib` repository) and pass its folder:

```
dotnet build Huntsman/Huntsman.csproj -c Release -p:DalamudLibPath=/path/to/dalamud/
```

Load `Huntsman/bin/x64/Release/Huntsman.dll` as a dev plugin.

## License

AGPL-3.0. See `LICENSE` and `THIRD_PARTY_NOTICES.md`.

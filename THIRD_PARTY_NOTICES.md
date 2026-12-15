# Third-party notices

Huntsman is licensed under the GNU Affero General Public License v3.0 (see `LICENSE`).
It includes or adapts material from the projects below.

## Hunty

`Huntsman/Data/huntinglog.json`, the hunting log model classes in `Huntsman/Data/HuntingLogData.cs`
and the progress reading in `Huntsman/Game/HuntingLogProgress.cs` come from or follow
[Hunty](https://github.com/Infiziert90/Hunty).

```
MIT License

Copyright (c) 2024 Infi

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## FFXIV Teamcraft

`Huntsman/Data/moblevels.json` (lowest and highest level per mob) is reduced from `monsters.json` in
[FFXIV Teamcraft](https://github.com/ffxiv-teamcraft/ffxiv-teamcraft), MIT License, Copyright (c) 2017 Flavien Normand.

## LuminaSupplemental

Mob spawn points and drops come from the
[LuminaSupplemental.Excel](https://github.com/Critical-Impact/LuminaSupplemental) NuGet package (GPL-3.0),
used as a library.

## GatherBuddyReborn

`Huntsman/Ui/Tables/Table.cs` and `Huntsman/Ui/Tables/Columns.cs` are adapted from the `RebornUI/Tables` folder of
[GatherBuddyReborn](https://github.com/FFXIV-CombatReborn/GatherBuddyReborn), licensed under the Apache License 2.0
(full text in `LICENSES/Apache-2.0.txt`). Changes: namespace, removed helpers that depend on the rest of GatherBuddyReborn.
The map coordinate maths and aetheryte map positions in `Huntsman/Automation/WorldMap.cs` follow the same project.

## RebornMaterial

The window shell, widgets and colour scheme come from the
[RebornMaterial](https://github.com/LTS-FFXIV/RebornMaterial) NuGet package (LGPL-3.0-or-later), used as a library.

## Questionable

The combat layer in `Huntsman/Automation/Combat/` (target priorities, FATE mob skipping, attack range and moving
into range, and the BossMod, Wrath Combo and Rotation Solver Reborn modules), the IPC wrappers in
`Huntsman/Automation/Ipc/`, the mount, teleport and flying checks in `Huntsman/Automation/GameActions.cs`, and the
BossMod preset `Huntsman/Automation/Presets/BossModPreset_Overworld.json` are adapted from
[Questionable](https://github.com/PunishXIV/Questionable), licensed under the GNU Affero General Public License v3.0.
Changes: quest-specific logic removed, targets chosen by Huntsman's mob ids, preset renamed to "Huntsman".

## WrathCombo.API

Wrath Combo is driven through the [WrathCombo.API](https://www.nuget.org/packages/WrathCombo.API) NuGet package
(AGPL-3.0-only), used as a library.

## Plugins Huntsman calls

vnavmesh, BossMod, Wrath Combo and Rotation Solver Reborn are separate plugins you install yourself.
Huntsman only talks to them over Dalamud IPC and bundles none of their code.

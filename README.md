# QBU202 (SPT 4.1.x bundle mod, TEST BUILD)

Modular QBU-202 rifle (8.6x70, .338 Lapua Magnum) made from the uploaded part bundles. Same pipeline as the M98B mod (WTT-ServerCommonLib + `db/CustomItems` + `config.json`).
Requires WTT-ServerCommonLib (com.wtt.commonlib).

## Build / install
1. `dotnet build -c Release` here (.NET 10 SDK; `WTT-ServerCommonLib.dll` is already next to `QBU202.csproj`).
2. Copy the contents of `bin/Release/net10.0/` to `SPT/user/mods/QBU202/` (QBU202.dll, config.json, bundles.json, db/, bundles/).

## What is in it
| item | slot | bundle |
|---|---|---|
| QBU-202 rifle (clone of the SWORD Mk-18 .338 lower; recoil 700 vert / 300 horiz) | - | weapon_qbu202 (rig + attach nodes) |
| receiver / bolt / trigger / pistol grip | mod_reciever / mod_charge / mod_trigger / mod_pistol_grip | qbu202_receiver / bolt / trigger / pistol_grip |
| stock, stock (folded variant) | mod_stock_001 | qbu202_stock (has fold bone) / qbu202_stock_folded |
| barrels 8" / 12" / 20" | mod_barrel | qbu202_barrel_extra_short / short / long |
| handguards standard / short | mod_handguard | qbu202_handguard_standard / short |
| tactical grip | handguard `mod_foregrip` | qbu202_tactical_grip |
| muzzle brake | barrel `mod_muzzle` | qbu202_muzzle_brake |
| magazines 10 / 20 rd | mod_magazine | mag_qbu202_standard / extended |

## "Any compatible attachment" (testing)
Pools come from the live database (M4A1 + HK 416A5 slot trees), so other mods' parts are picked up too:
- weapon: `mod_scope` (every scope / scope mount, no scope list restriction), `mod_sight_rear` (no carry handles), `mod_mount`, `mod_mount_000`
- standard handguard: `mod_foregrip` (+ QBU tactical grip), `mod_sight_front`, `mod_tactical_000/001`, `mod_mount_001/002`
- short handguard: `mod_sight_front_000`, `mod_tactical_002/003`, `mod_mount_002/003`
- barrels: `mod_muzzle` takes every muzzle device / suppressor that any .338 weapon can take (+ the QBU brake)
- ammo: every round with caliber `Caliber86x70` (.338 Lapua) (`ammoByCaliber`)
The slot names match the transforms that exist in the part prefabs (handguards: `mod_tactical_000/001`, `mod_mount_001/002`, `mod_foregrip`, `mod_sight_front`; short: `mod_tactical_002/003`, `mod_mount_002/003`, `mod_sight_front_000`; barrels: `mod_muzzle`).

## Getting it in game
Prapor sells the bare rifle (150k) and two builds (`QBU-202 Long` / `QBU-202 Short`, 300k); every rouble trader sells the parts and magazines; everything is also on the flea.
Handbook / profile editors work too (ids start with `6c4d2a7e9f1b4c3053e0a`).

## Weapon prefab (`bundles/qbu202/weapon_qbu202.bundle`)
The weapon root is the animated rig `weapon_qbu202_eft` (hands, aim camera, bolt / trigger / magazine bones) built in Unity.
EFT puts every attached part on the transform whose **name is exactly the slot id** (mod_reciever, mod_charge, ...). The prefab must therefore contain
*only* empty attach nodes, never the parts themselves. See `FIXES.md` for what was wrong and the rules to follow when you re-export from Unity.

## Not tested / assumptions
- Not compiled and not run (no .NET SDK / NuGet / game in the sandbox). Server log lines start with `[QBU202]` and `[QBU202 slots]`.
- Magazine sizes (10/20), part weights, part ergonomics/recoil and prices are assumptions (caliber, rifle recoil and base stats come from you / the Mk-18): edit `config.json` and `db/CustomItems/*.json`.
- Parts are clones of a vanilla rail mount (category "Mount"), like the M98B stock; slots are emptied (`stripSlots`) and rebuilt from `extraSlots.partSlots`.
- Materials in `qbu202_shared.bundle` use Unity's embedded `Standard` shader (no EFT shader dependency).

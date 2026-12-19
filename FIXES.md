# QBU202 – what was fixed so the in-game rifle matches the Unity assembly

Only the AssetBundles changed (server code, `config.json` and `db/` are untouched, nothing to recompile:
copy the files in `bundles/qbu202/` over the ones in `SPT/user/mods/QBU202/bundles/qbu202/`).

## Why it looked nothing like Unity
In Unity the rifle was a finished assembly: the demo parts were nested inside `weapon_qbu202_eft` under nodes with *your* names.
In game, EFT attaches a part to the transform called exactly like the server slot id, so:

| server slot (config.json) | node in the old prefab | result in game |
|---|---|---|
| `mod_reciever` (EFT's own typo) | `mod_receiver` | receiver on the rig origin |
| `mod_charge` | `qbu_mod_bolt` | bolt on the rig origin |
| `mod_trigger` | `qbu_mod_trigger` | trigger on the rig origin |
| `mod_stock_001` | `mod_stock` | stock on the rig origin |
| `mod_magazine` | `mod_magazine` > `qbu_mod_magazine` (+90 deg X wrapper) | magazine attached *above* the wrapper, so it was rotated 90 deg |
| `mod_scope`, `mod_sight_rear`, `mod_mount`, `mod_mount_000` | none | scopes / mounts on the rig origin |

On top of that the demo parts (receiver, grip, stock, long barrel + brake, standard handguard, tactical grip, bolt, trigger, standard mag)
were baked into the weapon prefab, so every build (e.g. "QBU-202 Short") also showed the long-barrel demo parts underneath the real ones.

## Changes
`weapon_qbu202.bundle`
- renamed `mod_receiver` -> `mod_reciever`, `mod_stock` -> `mod_stock_001`, `qbu_mod_bolt` -> `mod_charge`, `qbu_mod_trigger` -> `mod_trigger`
  (same position / rotation, they still ride on the bolt rotor and the trigger bone)
- removed the 9 baked demo parts and the unused weapon level `mod_foregrip` (the foregrip slot lives on the handguard)
- added attach nodes `mod_scope`, `mod_sight_rear`, `mod_mount`, `mod_mount_000` on the receiver top rail (y 0.090; rotation cancels the model's +90 deg so
  stock EFT scopes / mounts are oriented normally). Positions along the rail are my estimate, nudge them in Unity if you want them elsewhere.
- AssetBundle preload table updated accordingly

`mag_qbu202_standard.bundle`, `mag_qbu202_extended.bundle`
- `mod_magazine` is animated (reload), so the +90 deg conversion can not live on the node. It is now baked into the part: mesh and `patron_00x`
  nodes converted to the rig frame (rotation identity, position (x,y,z) -> (x,-z,y)). The look relative to the rig is identical to your Unity assembly.
  Note the mag *icon* uses `PreviewPivot`, which was set up for the old frame, so the inventory icon may need a re-tune.

`qbu202_handguard_standard.bundle`
- `mod_foregrip` moved from (0, -0.0209, 0.0310) to (0, -0.0149, 0.0311) so the tactical grip sits exactly where it did in your Unity assembly
  (the demo used the weapon level node, 6 mm higher).

## Rules for the next Unity export
1. Node name == slot id, always. Weapon: `mod_reciever`, `mod_charge`, `mod_trigger`, `mod_pistol_grip`, `mod_stock_001`, `mod_barrel`, `mod_handguard`, `mod_magazine`,
   `mod_scope`, `mod_sight_rear`, `mod_mount`, `mod_mount_000`. Handguards / barrels carry their own child slot nodes (already named correctly).
2. The weapon prefab holds attach nodes only: no part prefabs inside (keep them in a separate preview scene / variant).
3. Never put the compensating rotation on a *differently named* wrapper node. Put it on the slot node itself, or bake it into the part.
4. Bare rifle: with no parts attached the weapon is now invisible (nothing is baked in any more). That is expected for a fully modular gun.

## Not verified
I could not run Unity or the game here. The bundles were rebuilt with a custom writer (uncompressed UnityFS, same Unity version / typetrees) and checked by
re-parsing every object (no dangling references, hierarchy consistent, untouched objects byte-identical). If a bundle fails to load in game, send me the `LogOutput.log` / `Player.log` line.
`tools/` contains the scripts used (`python3 tools/fix_bundles.py <in dir> <out dir>`), only needed if you want to redo the edit.

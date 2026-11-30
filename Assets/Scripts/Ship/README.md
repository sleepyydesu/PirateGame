# Ship System

Sea of Thieves–style crewed ship, built from `ShipController_Specs_documentation`. Nothing is
driven from a "ship mode" — the player walks around the deck and uses **stations**.

Test scene: `Assets/Scenes/TestScene_Ship.unity`
(rebuild any time with **Tools > Pirate Game > Ship > Build Ship Test Scene**;
prefabs with **Tools > Pirate Game > Ship > Build Ship Prefabs**).

## Controls

| Where | Keys |
|---|---|
| Anywhere on deck | walk as normal, **E** use the nearest station |
| Ladder (from the pier / water) | **E** climb aboard (only when the ship is under 1 m/s) |
| Wheel | **A/D** steer (the wheel stays where you leave it; the ship only turns while it's moving), **Space** boost/dodge, **S** reverse (sails up, stopped), mouse orbit, scroll zoom, **E** leave |
| Sail rope (both side walls by the wheel) | **W** lower sails = faster, **S** raise sails = slower, **E** let go |
| Anchor capstan (bow) | **E** drop / raise |
| Cannon (4 per side) | mouse aim (45° arc), **LMB** fire, **E** leave |

Fell overboard? There's no swimming yet, so the player is put back on deck at the ladder.

## How it fits together

```
PlayerShip (root)                 ShipController  — movement, states, rules, collisions, damage, sinking
 │                                ShipHealth      — 300 HP (enemy 250)
 │                                ShipEffects     — wake, damage smoke/fire, sinking FX
 │                                ShipCameraRig   — 3rd-person ship camera + shake
 ├─ Model                         ← the art. Static parts live here.
 ├─ Colliders                     hull + deck mesh colliders, mast capsule
 ├─ Helm            ShipHelm      └─ Wheel (spins), StandPoint
 ├─ SailRope_L/R    ShipSailRope  └─ pulley + rope meshes, StandPoint
 ├─ Anchor          ShipAnchor    └─ Capstan (spins), Anchor (drops), ChainStart
 ├─ Cannons/Cannon_L1..R4  ShipCannon └─ YawPivot └─ PitchPivot └─ Barrel, Muzzle, CannonCamera
 ├─ Ladders/Ladder_L/R     ShipLadder └─ TopPoint
 ├─ CameraTarget, ShipCamera
 └─ FX: WakePoint, BowPoint, DamagePoint_*
```

The ship is moved kinematically (no physics forces): sail level sets the target speed, the
rudder sets the turn rate, a box sweep against land/ships handles collisions. Anyone standing in
the **deck volume** is parented to the ship so they ride along.

## Swapping in the real ship model

Every part is a reference on the ShipController, so the system doesn't care what the mesh is.

1. Open `Assets/Prefabs/Ship/PlayerShip.prefab`. Drop the new model in next to `Model`, line it up
   (bow = +Z, waterline at the root's Y = 0), then delete the placeholder meshes from `Model`.
2. For each station, move its object onto the matching part of the new model and swap the child mesh:
   - **Helm** → put the new wheel mesh under `Helm` and drag it into *Wheel Visual*; set *Wheel Spin Axis*.
   - **SailRope_L/R** → move to the pulleys; optional *Handle Visual* / *Sheave Visual*.
   - **Sails** → add `ShipSail` to each sail mesh. Either put the mesh pivot on the top edge (it scales
     down to furl), or give it an Animator with a `SailLevel` float (0 = furled, 1 = full).
   - **Anchor** → *Anchor Visual* (moves down), *Capstan Visual* (spins), *Chain Start*.
   - **Cannons** → per cannon: `YawPivot` forward must point out to sea; put the barrel under `PitchPivot`,
     `Muzzle` at the barrel mouth. Add or remove `Cannon_xx` objects freely — count isn't fixed.
   - **StandPoint**s → where the player stands while using each station (green gizmo).
3. Replace the mesh colliders under `Colliders` with the new hull/deck (the player walks on these,
   cannonballs hit them).
4. On the ShipController: right-click → **Find Ship Parts In Children**, then
   **Fit Hull And Deck Volumes To Model** and check the gizmos (orange = collision box,
   cyan = "riding along" deck box — its bottom should sit just under the deck).
5. Move `WakePoint` / `BowPoint` to the waterline at stern/bow and the `DamagePoint_*` onto the deck.

`EnemyShip.prefab` is a **variant** of PlayerShip (team 1, 250 HP, `EnemyShipAI`, dark sails), so it
picks up the new model automatically.

To use the ship in another scene: drop the prefab in (its Y = sea level), make sure the player is
tagged `Player` (InteractionController is added automatically) and has a CharacterController.

## Spec coverage

- States: **Docked** (anchor down + stopped: no move, no damage — cannons still fire),
  **Sailing**, **In Combat** (enemy ship within 150 m — cannons only fire with one in range),
  **Destroyed** (sinks).
- Speed 0–12 m/s, +2 m/s², coasts down with sails raised, reverse up to 4 m/s.
  Turns faster when slow (30°/s → 12°/s), but not at all when stopped: steering fades in up to
  2 m/s (`Steer When Stopped` / `Full Steer Speed`). Raise the sails and the ship coasts to a stop.
- Camera 15 m, zoom 10–25 m, pulls back to 20 m in combat. Distances are measured from the end of
  the hull (`ShipCameraRig > Measure From Hull End`) so a long ship doesn't fill the screen.
- Cannons: 4 per side, 45° arc, 40 dmg, 5 s reload, 30 m/s straight shots, 150 m range, target marker
  on enemy ships inside the arc.
- HP 300 / 250, smoke + fire at ≤ 20%, light/medium/critical damage stages, screen shake on hits,
  hull diagram on the HUD flashes the side that was hit.
- Dodge: Space → quick side turn + 1 s boost, 4 s cooldown.
- Collisions: ship-ship over 4 m/s closing = 15 HP each + 1 s slow; land/rocks = 25 HP + full stop.
  The hull can't be turned into a rock or pier either.
- Audio: wind (louder with speed), cannon fire, hit/splash, hull creaks when damaged, sinking,
  reload ready, anchor chain, rope. **All synthesised placeholders** — drop real clips into
  `ShipAudio > Sound Overrides`.
- FX use Cartoon FX Remaster prefabs via `Assets/Prefabs/Ship/ShipFxSet.asset`; any empty slot
  falls back to a simple procedural effect.

## Changes from the spec (on purpose — Sea of Thieves model)

- **No W/S throttle at the wheel.** Speed comes from the sail ropes. Tick
  `ShipHelm > Sail Control From Wheel` for solo testing if you want W/S on the wheel too.
- **Anchor instead of "dock":** Docked = anchor down anywhere at sea. Because the spec says docked
  ships can't be damaged, an anchored ship is invulnerable — untick
  `ShipController > Invulnerable While Docked` if that's too safe for open-sea anchoring.
- **Cannons fire while anchored** (spec said no). Untick `ShipController > Can Fire While Docked`
  to restore the spec rule. Note that with both defaults on, an anchored ship can shoot but not be hit.
- **No turning on the spot:** the rudder only works while the ship is moving.
- **Player ship can't be destroyed** (acceptance criteria) — HP stops at 1. Tick
  `ShipHealth > Can Be Destroyed` on PlayerShip for the "sink = lose" rule (the HUD already shows it).
- **Boarding/leaving above 1 m/s:** enforced on the ladder; walking/jumping off the side can't be blocked.

## Placeholders / known limits

- `PlaceholderShip.fbx` was made in Blender — source at `BlenderSource/PlaceholderShip.blend`
  (outside Assets so Unity doesn't import it).
- HUD is IMGUI (`ShipHUD`, on the ShipSystems object) — untick *Show Ship Panel* to hide the
  bottom-left info panel (or set `ShipHUD.ShowShipPanel = false` from code, e.g. in builds);
  *Show Controls Hint* hides the key hints. Swap for real UI later; everything it reads is public on ShipController/ShipCannon.
- `EnemyShipAI` is a simple broadside captain (patrol circle → close in → turn broadside → fire).
- No swimming, no ship repairs, no player-ship respawn yet.
- Changing a default value in code doesn't update the prefabs — edit the prefab, or re-run
  **Build Ship Prefabs** (that rebuilds them from scratch, losing manual prefab edits).

## Eitr Turrets

- Adds eitr turrets which are massive consumers of power when in use.
- Eitr turrets hit enemies in a radius around them configurable by adding targetting priority by health and type of enemy
- Eitr turret target can be set by a cone or sphere.
- Min distance / Max distance for each turret
- Ensure there are no obstacles
- Splash damage support and VFX

## Energy and Targetting logic
- All turret energy is controlled by server power loop
- enemy detection is determined by server
- Turret shots are determined by nearby clients (require colliders), but only report if they can fire and which enemies are in range to server.
- Turret VFX are synced on all clients.
- Turrets recharge based on priority system. If an enemy is nearby a turret in range and in need of energy will demand that over other turrets

## Can Leverage Cannon Logic for most of this?

Questions
- Does this belong in cannon lib or do cannons need to have a shared lib that is used for Both EitrTurrets and Cannons


## Turret: Eitr Energy Blast

- Shoots an eitr beam that can travel between enemies nearby. Doing 1/2 damage per jump.
- Beam attack takes (X) seconds
- Beam attack takes X eitr energy from system

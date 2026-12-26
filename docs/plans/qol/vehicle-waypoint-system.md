# Waypoint system

> **Specification & Implementation Plan**: [vehicle-waypoint-system-spec.md](./vehicle-waypoint-system-spec.md)

- Leverage Rafts and Land Vehicles and add support for vehicles to travel between rail systems based on terrain map checks.
- Leverage ability to place markers on the vehicle waypoint map to set the vehicle destination. Vehicle will auto steer to this destination and be synchronized by all peers

## Vehicles logic

- Positions or points that cannot be reached must be rejected. EG telling a water vehicle to travel to a enclosed lake. It would have to go over land. Reject it.
- Air Vehicles waypoints = current height OR the final height. And while it flies it must arc over all terrain/obstacles so it does not hit anything.


## Why?

- This will allow vehicles to be self guided.
- This will allow multiplayer to be much more stable as all vehicle movement can be simulated fully and synchronized without desyncs in client/peer.
- Should fix the jitter / jumps for non-owners similar to rail stability


## Technical

This would likely require leveraging railsystem for scheduling or making the scheduling a shared lib in core that is only initialized if rails and vehicle waypoints is enabled.

alternative is to duplicate most of railsystem's scheduling only inside waypoints system. This could offer a cleaner approach provided running both rail + waypoints is not heavy or conflicting.

GUI/Map pins would require a fix for worldmap so it's forced to load otherwise cloned maps are empty/blank.
# add shield generator to power system

> **Full Technical Specification & TODOs:** [powersystem-shield-generator-spec.md](./powersystem-shield-generator-spec.md)

- shields are physical obstacles
- types
  - bubble (bubble around area)
    - Cost = radius size set. Max size based on number of shields nearby
  - rectangle = area affected use a panel to place it.
  - custom = convexhull area. The shield would cover entire convex hull exterior.
  

## Visuals

Shields will leverage Valheim's shield bubble materials but apply it to a convexhull. This is MVP if that does not work or look good or not configurable enough, then it will be a custom shader.

Effects
- A hit shield should distort where it's hit.
- Color of shield = health blue -> red
- Add cracks as it gets further brokens
- Should be adaptive based on prefab size EG does not look bad for large or small shields
  
## Balance
 - shields can be destroyed by overwhelming their transfer rate of eitr power
 - Destroyed shield will break the prefab for N seconds default 5mins. Configurable. A broken shield will not re-deploy a shield or drain power until it's cooled down. 
 - Shields either prevent attacking (both sides) or allow attacking through them from interior.

## Prefabs
 - shield remote 
    - exiting a shield cannot be re-entered. This needs a remote to turn off the shield.
- Shield emitter Custom 
- Shield emitter 4x4
- Shield emitter 8x8
- Shield emitter dome (center piece where dome is created)
- Shield Generator (what powers each shield). Less shield generators larger chance of them being overwhelmed.
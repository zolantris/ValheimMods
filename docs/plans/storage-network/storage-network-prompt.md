Plan: Need to add storage crate support for the rail system and vehicles in general.

Concepts
1. Logistics
2. Supply / Demand / Buffer EG input / export crates. These are prefabs.
3. Works with all vehicles and will automatically supply / demand when nearby.
4. Performance. This feature must be performant. EG not syncing crates too frequently and not breaking multiplayer and when it does sync it should be performant. Additionally sync speed should be configurable
5. Configurable for most settings. These configs should leverage the global config for defaults. But each prefab should be able to save it's settings and persist it across the game similar to vehicle config sync.
6. A visual system where the supply/demand/buffer crates visualize the item transferring. This will allow debugging when items are transferred too. This is important for immersion but functionality is more important and performance is king.

Supply Demand
- With items selection GUI and native valheim <Container> which has it's own storage. 
- GUI should allow choosing specific in game items by either searching or dragging a current item into a box and selecting the max quantity to supply or demand
- When a vehicle travels from 1 location to another location. If there is a buffer crate on a vehicle. It can demand from that buffer. Similiarly if that buffer crate goes near a supply crate with those items then it would migrate those items into the vehicle's buffer crate.
- All migrations/items supplied should be balanced across the crate so there cannot ever be a overage which would result in item loss. EG we must know the max stack size and the max number of slots available otherwise it could break player storage.
- All storage aspects should leverage the container approach.
- The item id detector likely could leverage container approach too which would allow for detection of the item. Maybe 1 slot max. Let player drop an item in. Grab the item id, then set quantity. And add that to the list of supply/demand/buffer chest.

Presets
- By default any chest will not use a preset. Eg unset state. But it can covert to a preset and then have additional items added to it essentially forking the preset and adding more items unless that preset is saved again with the new changes
- A supply/demand/buffer crate will
- A preset system for supply/demand/buffer items will be allowed. This will allow players to easily save and share presets across worlds and expose presets in the current game world. 
- Presets need to be stored as JSON so it's easy to test and customize and share.
- Presets should be syncable across server if selected. When a preset is synced it means that the preset is persisted for the world across all clients/server which will have access to it.
- The must be a CRUD create/revise/delete/update GUI for presets.
- The GUI should be clean and easy to use in game. Follow patterns used by the RailPrefabs for visuals.

Prefabs for supply / demand can be stubbed out for meshes/material using base game elements until they are hooked in with AssetBundle assets at later step.

Let me know if you think I'm missing anything. The gist of this mod addition is to make transportation of good much easier.
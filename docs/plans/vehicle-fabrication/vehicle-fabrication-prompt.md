
## Vehicle Fabrication

- This can be added to the Rail Station menu. As a Builder Tab
- Add support for generating vehicles from their resource requirements any saved vehicle will be referenced and the prefabs in the game will add a list of all materials required to build the vehicle.
- Players can add materials into multiple containers that will be scanned and will show that it can build the vehicle once all the resources are found in either player inventory + containers nearby.
- This allows for the game to be balanced.
- Building vehicles requires eitr or power. Lots of coal or eitr power to be balanced.
- Vehicle builder cannot execute all resources are available. It will have a GUI showing the icon and the resource quantity needed Current/Required. These can be combined in a scrollable view to show all resources.
- Computing vehicle requirements should not need to be done each time the panel is opened. It should save this data and only unload it if memory is needed to be free.
- Fabrication is basically the non-instant cheat way of using the vehicle snapshot to serialize a vehicle.
- Fabrication plans need to be sharable across clients. EG server side should be able to store this and share it. EG store the vehicle snapshot json and broadcast it to other clients so the set fabrication vehicle is known to all hosts.
- Cost/Recipe etc are all computed server side. Server is the trust.
- Work flow
  1. A vehicle would be selected for building
  2. The game prefabs would be looked up from the serialized snapshot and the total resource count would be generate as a dictionary of keys <resourceId> and values <quantity>
  3. Rendering each resource and total cost.
  4. An info tab showing all the prefabs.
  5. A way to visualize what the final vehicle would look like without actually generating it. Not sure if this is possible or if we need to add a snapshot tool when saving a vehicle.
  6. A selected vehicle would then be pinned for the builder to attempt to make allowing the user to not have to find the vehicle again. (And other team mates would see the vehicle everyone needs to save up for)
  7. Must be performant, must be server-side ownership. Must not allow loss of items. All items built on the vehicle cannot be destroyed while it's being fabricated visually.
  8. Vehicle physics must not be enabled until after fabrication completes
  9. Any complex items that fabricate to connect to other items must still connect to those items post fabrications like RopeAnchors in the RopeAnchorComponent. 
  
- Vehicle scrapping
    - vehicles brought within the radius of the Rail Station can be scrapped and all contents will be transfered to available chests.
    - This requires calculating full vehicle refund and also all items inside containers as they need to be transferred too.
    - Once this is done. It would know if it has enough room to scrap a vehicle or if it needs to request the user to place more container stores slots. We should tell the user how many slots they need to safely scrap.
    - scrapping is not instant by default (configurable same as builder)
    - scrapping will transfer all items to the local containers.
    - scrapping will freeze the vehicle physics and prevent usage of the vehicle.
    - scrapping will generate new resources and place those in the container and delete the game objects using ZNetScene not wearNTear destroy so those items do not drop other items
    - scrapping will ensure that it does not delete Characters on the vehicle.
    - scrapping will only delete vehicle pieces
    - scrapping cannot delete same vehicle twice. This must be server side controlled all scrapping must be done by the server owner eg host or dedicated server to ensure that scrapping is not a cheat.
    - scrapping must be performant


- Vehicle Building is Slow and animated showing each piece being created
- Building will then animate in each Prefab and instantiate thing in order of complexity. EG all floors/walls will be built then more complex things will be added.
- This will all be visualized.
- Additionally there will be a projection of all pieces visually shown as a holographic hovering view. EG we clone the meshes and render them as pure graphics as the vehicle assembles itself potentially at the dock we can see it on the projector/controller for building vehicles.
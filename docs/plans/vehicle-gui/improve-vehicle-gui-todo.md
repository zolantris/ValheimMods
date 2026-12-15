# Plan Need to improve the Valheim Vehicle Config and Debug Menus. They should leverage modern/improve look that the RailSystem panels use.

Additionally leverage Tabs approach. To swap content and show much more data. Furthermore each panel must have the ability to be closed completely without problems re-opening a new one with the `vehicle` commands or via the Mechanism Switch.

Buttons or commands that are admin only will be shown as greyed out and given [Admin Only] notice in red. If the user is an admin for the server they will see it in Green it will not be greyed out and it will have a button to press.

The UI will be clean and not cluttered.

Each tab will save it's last known/opened location. Opening the panel again will go to that tab. Unless the open command has a tab set to open. Eg using the mechanism for vehicles should open the config panel.

## Critical

- Local Vehicle Settings tab (the vehicle config). Just add the settings and remove the Old dedicated vehicle config panel which might not be very helpful.
- Vehicle Snapshots tab
    - Public Tab (For downloading remote builds)
      - Ability to add remote packs via Github or via thunderstore.
      - JSON Schema for vehicle json to ensure it's sanitized.
      - A schema validator to ensure the vehicle is safe to spawn.
      - Guards on mods that do not exist inside the package. And what mod would be required based on bepinex name and id.   
      - Ability to download prebuilt ships by the community. Some default vehicles will be retrievable via valheim mods repo. We should support the ability to download from github and list files available from a github branch.
      - Once a vehicle is downloaded it can be showthe local tab for spawning and a origin will be listed as part of the "name" vehicle pack.
    - Local Tab showing
        - Save Vehicle / Spawn Vehicle logic must be migrated to a Vehicle Storage Tab Where all vehicles are listed.
        - Saved vehicles should be shown as a list of vehicles. Show the number of pieces, showorigin (local or github or potentially somewhere else). Have ability to sort by data and name and search.
        - Sort vehicles by version.
        - Sort vehicle pack
        - Warning symbols for packages or local snapshots items that prefabs inside them that would not work with current available mods.
        - Error Symbol if the json fails to parse.
        - Migration option for any migrations can be applied to keep a snapshot up to date with current mod.
        - Migrations should be a whole sub tab allowing the user to apply each migration to keep support.
        - Migrations logic must be fully tests. 100% coverage. Additionally we need to have a way to prevent releases / merges / ci process if a json scheme has a breaking change that would require bumping the json schema version and adding a migration to the mod.
- Mod Info Tab. This should be a scrollview that renders our readme for ValheimRAFT and handles link/sub readme embedded readmes.
    - EG parses full markdown.
    - Can render screenshots from github source. Likely avoid embedding images if they are larger than 500KB.
    - Videos can link to youtube etc but should never be autoplayed or embedded in the mod.
    - Should have the current version of ValheimRAFT displayed.
    - Sub tabs
        - Docs
        - Changelog 
        - Additional Info
            - List all detected and require binaries of ValheimRAFT and their associated versions to ensure people are up to date.
- Debugger Tab
   - Providing debug / forced commands like Rebuild in a section
   - Physics Debugger
   - Delete Vehicle
   - Delete all Sails on vehicle command (new feature). Mention using the sail deletion cube is much safer/less destructive.
- Must be fully tested

## Less Critical
- Tabs for other commands. Find a good grouping. Do not need tabs for everything.


## Screenshots of the hold panel

![alt text](image.png)
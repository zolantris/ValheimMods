using System.Runtime.CompilerServices;
using ValheimVehicles;
using ValheimVehicles.Compat;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Prefabs;

// Forward core public types that moved into VehicleCore.dll so third-party mods referencing
// ValheimRAFT.dll remain binary-compatible across the v6 -> v7 modular split (Section 0.6).
[assembly: TypeForwardedTo(typeof(VehicleManager))]
[assembly: TypeForwardedTo(typeof(VehiclePiecesController))]
[assembly: TypeForwardedTo(typeof(VehicleMovementController))]
[assembly: TypeForwardedTo(typeof(VehicleOnboardController))]
[assembly: TypeForwardedTo(typeof(VehicleZSyncTransform))]
[assembly: TypeForwardedTo(typeof(VehicleCoreApi))]
[assembly: TypeForwardedTo(typeof(ValheimVehiclesPlugin))]
[assembly: TypeForwardedTo(typeof(PrefabRegistryController))]
[assembly: TypeForwardedTo(typeof(VehicleControllersCompat))]

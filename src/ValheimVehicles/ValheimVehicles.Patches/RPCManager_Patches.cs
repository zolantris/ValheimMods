using System;
using System.Collections.Generic;
using HarmonyLib;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts;
using Zolantris.Shared;
namespace ValheimVehicles.Patches;

/// <summary>
/// For all global RPC methods we call Register.
/// - We do not use jotunn due to it spamming debug logs & not picking up correct bepinex package invoked from. 
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public static class RPCManager_Patches
{
  private static bool _hasRegisteredRpcEntities = false;
  public static bool hasRegisteredAllRPCs => RPCManager.HasRegistered;

  /// <summary>
  /// This must be invoked in Game, ZNetScene, and ZNet so RPCs always bind to the active
  /// ZRoutedRpc.instance—including when ZRoutedRpc is null during early startup or recreated on reconnect.
  /// </summary>
  public static void RegisterAllRPCs()
  {
    if (!_hasRegisteredRpcEntities)
    {
      LoggerProvider.LogDebug("Registering Global RPC entities for ValheimVehicles");

      // registers the methods so RPCManager can reference them.
      SwivelPrefabConfigRPC.RegisterAll();
      PrefabConfigRPC.RegisterAll();
      PowerSystemRPC.RegisterAll();
      RailSystemRPC.RegisterAll();
      RailTrackedZdoRPC.RegisterAll();
      VehicleDeletionRPC.RegisterAll();
      FabricationRPC.RegisterAll();
      LogisticsRPC.RegisterAll();
      PlayerEitrRPC.RegisterAll();
      CannonHandHeldController.RegisterCannonControllerRPCs();
      TargetController.RegisterCannonControllerRPCs();

      _hasRegisteredRpcEntities = true;
    }

    // Always attempt binding against the current ZRoutedRpc.instance (handles reconnects & late init).
    RPCManager.RegisterAllRPCs();
  }

  [HarmonyPatch(typeof(Game), "Start")]
  [HarmonyPostfix]
  private static void Game_Start_InjectRPC()
  {
    RegisterAllRPCs();
  }

  [HarmonyPatch(typeof(ZNetScene), "Awake")]
  [HarmonyPostfix]
  private static void ZNetScene_Awake_InjectRPC()
  {
    RegisterAllRPCs();
  }

  [HarmonyPatch(typeof(ZNet), "Start")]
  [HarmonyPostfix]
  private static void ZNet_Start_InjectRPC()
  {
    RegisterAllRPCs();
  }
}
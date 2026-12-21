using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace MultiPeer.Patches;

public static class MultiPeerPatches
{
  [HarmonyPatch]
  private static class PatchServerDevcommandsLocationIds
  {
    [HarmonyTargetMethod]
    [ExcludeFromCodeCoverage( /* Justification = "External ServerDevcommands target discovery adapter; pure normalization is tested separately." */)]
    private static MethodBase? Target()
    {
      var parameterInfo = AccessTools.TypeByName(
        "ServerDevcommands.ParameterInfo");
      return parameterInfo == null
        ? null
        : AccessTools.PropertyGetter(parameterInfo, "LocationIds");
    }

    [HarmonyPrefix]
    [ExcludeFromCodeCoverage( /* Justification = "External ServerDevcommands compatibility adapter over Valheim ZoneSystem runtime data." */)]
    private static bool Prefix(ref List<string> __result)
    {
      if (ZoneSystem.instance == null || ZoneSystem.instance.m_locations == null)
        return true;
      __result = LocationIdCompatibility.Normalize(
        ZoneSystem.instance.m_locations
          .Where(location => location != null)
          .Select(location => location.m_name));
      return false;
    }
  }

  [HarmonyPatch(typeof(ZNet), nameof(ZNet.LocalPlayerIsAdminOrHost))]
  private static class PatchClientAdminDisplay
  {
    [ExcludeFromCodeCoverage( /* Justification = "Harmony adapter applies per-process MultiPeer UI policy." */)]
    private static bool Prefix(ref bool __result)
    {
      if (!MultiPeerConfig.Enabled || !MultiPeerConfig.FakePeer) return true;
      __result = MultiPeerConfig.IsAdmin;
      return false;
    }
  }

  [HarmonyPatch(typeof(ZNet), "RPC_RemoteCommand")]
  private static class PatchRemoteCommandPermission
  {
    [ExcludeFromCodeCoverage( /* Justification = "Harmony RPC adapter resolves sender peer and applies MultiPeer server policy." */)]
    private static bool Prefix(ZNet __instance, ZRpc rpc, string command)
    {
      if (!MultiPeerConfig.ServerPeerPolicyEnabled) return true;
      var getPeer = AccessTools.Method(typeof(ZNet), "GetPeer", new[] { typeof(ZRpc) });
      var peer = getPeer?.Invoke(__instance, new object[] { rpc }) as ZNetPeer;
      if (peer == null || !MultiPeerConfig.TryGetServerPermission(peer, out var admin))
        return true;
      if (!admin)
      {
        __instance.RemotePrint(rpc, "Not an admin");
        return false;
      }

      AccessTools.Method(typeof(ZNet), "InternalCommand")
        ?.Invoke(__instance, new object[] { rpc, command });
      return false;
    }
  }

  [HarmonyPatch(typeof(ZNet), "ServerLoadWorld")]
  private static class PatchServerWorldLoaded
  {
    [ExcludeFromCodeCoverage( /* Justification = "Harmony adapter logs native Valheim server world metadata for MultiPeer verification." */)]
    private static void Postfix()
    {
      var world = ZNet.World;
      if (world == null) return;
      MultiPeerPlugin.Log.LogInfo(
        $"[MultiPeerVerify] serverWorld={world.m_name} " +
        $"worldUid={world.m_uid} seed={world.m_seedName}");
    }
  }

  private static int _sessionGeneration;
  private static long _activeSessionId;

  public static long ActiveSessionId =>
    _activeSessionId != 0 ? _activeSessionId : MultiPeerConfig.FakePeerId;

  internal static void ResetSessionState()
  {
    _sessionGeneration = 0;
    _activeSessionId = 0;
  }

  [HarmonyPatch(typeof(ZDOMan), MethodType.Constructor, typeof(int))]
  private static class PatchZdoSessionIdentity
  {
    [ExcludeFromCodeCoverage( /* Justification = "Harmony constructor adapter writes Valheim's native ZDOMan session field." */)]
    private static void Postfix(ZDOMan __instance)
    {
      if (!MultiPeerRuntimeRules.UsesFakePeer(
            MultiPeerConfig.Enabled,
            MultiPeerConfig.FakePeer)) return;
      var sessionIdField = AccessTools.Field(typeof(ZDOMan), "m_sessionID");
      if (sessionIdField == null)
      {
        MultiPeerPlugin.Log.LogError("Valheim ZDOMan.m_sessionID was not found.");
        return;
      }
      _sessionGeneration++;
      _activeSessionId = MultiPeerRuntimeRules.ComputeSessionId(
        MultiPeerConfig.FakePeerId,
        _sessionGeneration);
      sessionIdField.SetValue(__instance, _activeSessionId);
      MultiPeerPlugin.Log.LogInfo(
        $"Applied MultiPeer ZDO session ID {_activeSessionId} " +
        $"(basePeerId={MultiPeerConfig.FakePeerId}, generation={_sessionGeneration}).");
    }
  }

  [HarmonyPatch(typeof(ZDOMan), nameof(ZDOMan.GetSessionID))]
  private static class PatchSessionId
  {
    [ExcludeFromCodeCoverage( /* Justification = "Harmony adapter forwards tested MultiPeer identity rules into Valheim's session API." */)]
    private static bool Prefix(ref long __result)
    {
      if (!MultiPeerRuntimeRules.UsesFakePeer(
            MultiPeerConfig.Enabled,
            MultiPeerConfig.FakePeer)) return true;
      __result = ActiveSessionId;
      return false;
    }
  }
}

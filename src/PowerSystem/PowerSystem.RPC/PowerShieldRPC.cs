using System;
using System.Collections;
using System.Collections.Generic;
using PowerSystem.Components;
using PowerSystem.Compute;
using PowerSystem.Enums;
using PowerSystem.Services;
using UnityEngine;
using Zolantris.ModUtils;

namespace PowerSystem.RPC;

/// <summary>
/// Server-authoritative RPC layer for PowerSystem shields (toggling, configuration,
/// impact damage absorption, remote channel toggles, and client hit distortion VFX).
/// </summary>
public static class PowerShieldRPC
{
  private static PowerRpcEntity? ToggleShield_RPC;
  private static PowerRpcEntity? UpdateShieldSettings_RPC;
  private static PowerRpcEntity? DamageShield_RPC;
  private static PowerRpcEntity? RemoteToggleChannel_RPC;
  private static PowerRpcEntity? BroadcastShieldHitVisual_RPC;

  public static void RegisterAll()
  {
    ToggleShield_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerShield_Toggle), RPC_PowerShield_Toggle);
    UpdateShieldSettings_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerShield_UpdateSettings), RPC_PowerShield_UpdateSettings);
    DamageShield_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerShield_Damage), RPC_PowerShield_Damage);
    RemoteToggleChannel_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerShield_RemoteToggleChannel), RPC_PowerShield_RemoteToggleChannel);
    BroadcastShieldHitVisual_RPC = PowerRpcManager.RegisterRPC(nameof(RPC_PowerShield_HitVisual), RPC_PowerShield_HitVisual);
  }

  public static void Request_ToggleShield(ZDOID zdoid, bool enabled)
  {
    if (ZNet.instance == null || ZNet.instance.IsServer())
    {
      ApplyToggleOnServer(zdoid, enabled);
      return;
    }

    // Optimistic local state update for responsive UI/interaction.
    var localZdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoid) : null;
    if (localZdo != null && localZdo.IsValid() &&
        PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(localZdo, out var localData) &&
        localData != null)
    {
      localData.SetUserEnabled(enabled);
    }

    var pkg = new ZPackage();
    pkg.Write(zdoid);
    pkg.Write(enabled);
    ToggleShield_RPC?.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void Request_UpdateShieldSettings(
    ZDOID zdoid,
    float radius,
    float width,
    float height,
    PowerShieldAttackMode attackMode)
  {
    if (ZNet.instance == null || ZNet.instance.IsServer())
    {
      ApplySettingsOnServer(zdoid, radius, width, height, attackMode);
      return;
    }

    var localZdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoid) : null;
    if (localZdo != null && localZdo.IsValid() &&
        PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(localZdo, out var localData) &&
        localData != null)
    {
      localData.SetConfiguredRadius(radius);
      localData.SetPanelDimensions(width, height);
      localData.SetAttackMode(attackMode);
    }

    var pkg = new ZPackage();
    pkg.Write(zdoid);
    pkg.Write(radius);
    pkg.Write(width);
    pkg.Write(height);
    pkg.Write((int)attackMode);
    UpdateShieldSettings_RPC?.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static void Request_DamageShield(ZDOID zdoid, float damage, Vector3 hitPoint)
  {
    if (float.IsNaN(damage) || float.IsInfinity(damage) || damage <= 0f) return;

    if (ZNet.instance == null || ZNet.instance.IsServer())
    {
      ApplyDamageOnServer(zdoid, damage, hitPoint, Time.time);
      return;
    }

    var pkg = new ZPackage();
    pkg.Write(zdoid);
    pkg.Write(damage);
    pkg.Write(hitPoint);
    DamageShield_RPC?.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
  }

  public static int Request_RemoteToggleChannel(Vector3 origin, float maxRange, string channel, bool targetEnabled)
  {
    var normalized = PowerSystemComputeData.NormalizeChannel(channel);
    if (ZNet.instance == null || ZNet.instance.IsServer())
    {
      return ApplyRemoteToggleOnServer(origin, maxRange, normalized, targetEnabled);
    }

    var count = ApplyRemoteToggleLocalOptimistic(origin, maxRange, normalized, targetEnabled);
    var pkg = new ZPackage();
    pkg.Write(origin);
    pkg.Write(maxRange);
    pkg.Write(normalized);
    pkg.Write(targetEnabled);
    RemoteToggleChannel_RPC?.Send(ZRoutedRpc.instance.GetServerPeerID(), pkg);
    return count;
  }

  public static void Broadcast_ShieldHitVisual(
    ZDOID zdoid,
    Vector3 hitPoint,
    float normalizedHealth,
    bool overloaded,
    float range = 90f)
  {
    ApplyHitVisualOnClient(zdoid, hitPoint, normalizedHealth, overloaded);

    if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
    var peers = ZNet.instance.m_peers;
    if (peers == null || peers.Count == 0) return;

    var pkg = new ZPackage();
    pkg.Write(zdoid);
    pkg.Write(hitPoint);
    pkg.Write(normalizedHealth);
    pkg.Write(overloaded);

    var rangeSqr = range * range;
    for (var i = 0; i < peers.Count; i++)
    {
      var peer = peers[i];
      if (peer == null || !peer.IsReady()) continue;
      if ((hitPoint - peer.m_refPos).sqrMagnitude <= rangeSqr)
      {
        BroadcastShieldHitVisual_RPC?.Send(peer.m_uid, pkg);
      }
    }
  }

  internal static bool ApplyToggleOnServer(ZDOID zdoid, bool enabled)
  {
    var zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoid) : null;
    if (zdo == null || !zdo.IsValid()) return false;
    if (!PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(zdo, out var data) || data == null) return false;

    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    data.SetUserEnabled(enabled);
    data.Save();
    NotifyNearbyNetworkPlayers(data, zdoid);
    return true;
  }

  internal static bool ApplySettingsOnServer(
    ZDOID zdoid,
    float radius,
    float width,
    float height,
    PowerShieldAttackMode attackMode)
  {
    var zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoid) : null;
    if (zdo == null || !zdo.IsValid()) return false;
    if (!PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(zdo, out var data) || data == null) return false;

    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    data.SetConfiguredRadius(radius);
    data.SetPanelDimensions(width, height);
    data.SetAttackMode(attackMode);
    data.Save();
    NotifyNearbyNetworkPlayers(data, zdoid);
    return true;
  }

  internal static PowerShieldHitResult ApplyDamageOnServer(ZDOID zdoid, float damage, Vector3 hitPoint, float nowTime)
  {
    var zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zdoid) : null;
    if (zdo == null || !zdo.IsValid()) return default;
    if (!PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(zdo, out var data) || data == null) return default;

    var result = data.ApplyIncomingDamage(damage, hitPoint, nowTime);
    if (!result.Absorbed) return result;

    if (!zdo.IsOwner()) zdo.SetOwner(ZDOMan.GetSessionID());
    data.Save();
    Broadcast_ShieldHitVisual(zdoid, hitPoint, result.NormalizedHealth, result.TriggeredOverload);
    NotifyNearbyNetworkPlayers(data, zdoid);
    return result;
  }

  internal static int ApplyRemoteToggleOnServer(Vector3 origin, float maxRange, string normalizedChannel, bool targetEnabled)
  {
    var emitters = PowerSystemRegistry.GetAllShieldEmitters();
    var rangeSqr = maxRange > 0f ? maxRange * maxRange : 0f;
    var toggled = 0;

    for (var i = 0; i < emitters.Count; i++)
    {
      var emitter = emitters[i];
      if (emitter == null || emitter.IsOverloaded) continue;
      if (!PowerSystemComputeData.AreChannelsCompatible(emitter.Channel, normalizedChannel)) continue;

      var pos = emitter.zdo != null && emitter.zdo.IsValid() ? emitter.zdo.GetPosition() : emitter.Position;
      if (rangeSqr > 0f && (pos - origin).sqrMagnitude > rangeSqr) continue;

      if (emitter.zdo != null && emitter.zdo.IsValid() && !emitter.zdo.IsOwner())
      {
        emitter.zdo.SetOwner(ZDOMan.GetSessionID());
      }

      emitter.SetUserEnabled(targetEnabled);
      emitter.Save();
      if (emitter.zdo != null && emitter.zdo.IsValid())
      {
        NotifyNearbyNetworkPlayers(emitter, emitter.zdo.m_uid);
      }
      toggled++;
    }

    return toggled;
  }

  private static int ApplyRemoteToggleLocalOptimistic(Vector3 origin, float maxRange, string normalizedChannel, bool targetEnabled)
  {
    var emitters = PowerSystemRegistry.GetAllShieldEmitters();
    var rangeSqr = maxRange > 0f ? maxRange * maxRange : 0f;
    var toggled = 0;

    for (var i = 0; i < emitters.Count; i++)
    {
      var emitter = emitters[i];
      if (emitter == null || emitter.IsOverloaded) continue;
      if (!PowerSystemComputeData.AreChannelsCompatible(emitter.Channel, normalizedChannel)) continue;
      var pos = emitter.zdo != null && emitter.zdo.IsValid() ? emitter.zdo.GetPosition() : emitter.Position;
      if (rangeSqr > 0f && (pos - origin).sqrMagnitude > rangeSqr) continue;
      emitter.SetUserEnabled(targetEnabled);
      toggled++;
    }

    return toggled;
  }

  internal static void ApplyHitVisualOnClient(ZDOID zdoid, Vector3 hitPoint, float normalizedHealth, bool overloaded)
  {
    for (var i = 0; i < PowerShieldEmitterBridge.Instances.Count; i++)
    {
      var bridge = PowerShieldEmitterBridge.Instances[i];
      if (bridge == null) continue;
      var zdo = bridge.m_nview != null && bridge.m_nview.IsValid() ? bridge.m_nview.GetZDO() : bridge.Data.zdo;
      if (zdo == null || zdo.m_uid != zdoid) continue;
      bridge.OnShieldHitVisual(hitPoint, normalizedHealth, overloaded);
    }
  }

  private static void NotifyNearbyNetworkPlayers(PowerShieldEmitterData data, ZDOID zdoid)
  {
    if (ZNet.instance == null || string.IsNullOrEmpty(data.NetworkId)) return;
    if (PowerSystemClusterManager.TryBuildPowerNetworkSimData(data.NetworkId, out var simData) && simData != null)
    {
      PowerSystemRPC.Request_PowerZDOsChangedToNearbyPlayers(data.NetworkId, new List<ZDOID> { zdoid }, simData);
    }
  }

  private static IEnumerator RPC_PowerShield_Toggle(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var zdoid = pkg.ReadZDOID();
    var enabled = pkg.ReadBool();
    ApplyToggleOnServer(zdoid, enabled);
  }

  private static IEnumerator RPC_PowerShield_UpdateSettings(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var zdoid = pkg.ReadZDOID();
    var radius = pkg.ReadSingle();
    var width = pkg.ReadSingle();
    var height = pkg.ReadSingle();
    var rawMode = pkg.ReadInt();
    var mode = Enum.IsDefined(typeof(PowerShieldAttackMode), rawMode)
      ? (PowerShieldAttackMode)rawMode
      : PowerShieldAttackMode.BlockBothSides;
    ApplySettingsOnServer(zdoid, radius, width, height, mode);
  }

  private static IEnumerator RPC_PowerShield_Damage(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var zdoid = pkg.ReadZDOID();
    var damage = pkg.ReadSingle();
    var hitPoint = pkg.ReadVector3();
    ApplyDamageOnServer(zdoid, damage, hitPoint, Time.time);
  }

  private static IEnumerator RPC_PowerShield_RemoteToggleChannel(long sender, ZPackage pkg)
  {
    if (ZNet.instance == null || !ZNet.instance.IsServer()) yield break;
    pkg.SetPos(0);
    var origin = pkg.ReadVector3();
    var maxRange = pkg.ReadSingle();
    var channel = pkg.ReadString();
    var targetEnabled = pkg.ReadBool();
    ApplyRemoteToggleOnServer(origin, maxRange, PowerSystemComputeData.NormalizeChannel(channel), targetEnabled);
  }

  private static IEnumerator RPC_PowerShield_HitVisual(long sender, ZPackage pkg)
  {
    if (ZNet.instance != null && ZNet.instance.IsDedicated()) yield break;
    pkg.SetPos(0);
    var zdoid = pkg.ReadZDOID();
    var hitPoint = pkg.ReadVector3();
    var normalizedHealth = pkg.ReadSingle();
    var overloaded = pkg.ReadBool();
    ApplyHitVisualOnClient(zdoid, hitPoint, normalizedHealth, overloaded);
  }
}

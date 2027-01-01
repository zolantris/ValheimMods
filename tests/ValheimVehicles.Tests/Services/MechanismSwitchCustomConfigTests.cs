using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Docking;
using ValheimVehicles.SharedScripts.Interfaces;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
[NonParallelizable]
public class MechanismSwitchCustomConfigTests
{
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
  private static readonly FieldInfo ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
  private static readonly FieldInfo ZdoManClientChangeQueueField =
    typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
  private static readonly FieldInfo ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

  private sealed class ZdoEnv : IDisposable
  {
    private readonly object? _prevZdoMan;
    private readonly object? _prevZNet;
    private readonly object? _prevIsServer;
    private readonly List<ZDO> _created = new();

    public ZdoEnv(long sessionId = 313L)
    {
      _prevZdoMan = ZdoManInstanceField.GetValue(null);
      _prevZNet = ZNetInstanceField.GetValue(null);
      _prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;

      var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      ZNetInstanceField.SetValue(null, znet);
      ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, true);

      var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      ZdoManSessionIdField.SetValue(zdoMan, sessionId);
      ZdoManClientChangeQueueField.SetValue(zdoMan, new HashSet<ZDOID>());
      ZdoManObjectsByIdField.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    public ZDO CreateZdo(long userId, uint id)
    {
      var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
      zdo.m_uid = new ZDOID(userId, id);
      zdo.SetOwner(userId);
      _created.Add(zdo);
      return zdo;
    }

    public void Dispose()
    {
      for (var i = 0; i < _created.Count; i++)
      {
        ZDOExtraData.Release(_created[i], _created[i].m_uid);
      }

      ZdoManInstanceField.SetValue(null, _prevZdoMan);
      ZNetInstanceField.SetValue(null, _prevZNet);
      if (ZNetIsServerField.IsStatic && _prevIsServer != null)
      {
        ZNetIsServerField.SetValue(null, _prevIsServer);
      }
    }
  }

  [Test]
  public void SaveAndLoad_RoundTripsMultiSwivel_AndSupportsLegacySingleIdFallback()
  {
    using var env = new ZdoEnv();

    // 1. Multi-swivel round-trip with dual-write of primary ID
    var zdo = env.CreateZdo(313L, 1u);
    var cfg = new MechanismSwitchCustomConfig
    {
      SelectedAction = MechanismAction.SwivelActivateMode,
      SwivelTriggerMode = MechanismSwivelTriggerMode.CustomPerSwivel,
      SwivelSyncPhaseAtTarget = true,
      DockRole = VehicleDockRole.Parent,
      TargetStationId = "st-alpha"
    };
    cfg.SetSwivelTargets(new[]
    {
      new MechanismSwivelTargetEntry(101, MechanismSwivelTargetMode.StartToEnd),
      new MechanismSwivelTargetEntry(-202, MechanismSwivelTargetMode.EndToStart),
      new MechanismSwivelTargetEntry(303, MechanismSwivelTargetMode.ForceToEnd)
    });

    cfg.Save(zdo, cfg, null);

    Assert.Multiple(() =>
    {
      Assert.That(zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TargetId), Is.EqualTo(101));
      Assert.That(zdo.GetInt(VehicleZdoVars.Mechanism_Swivel_TriggerMode), Is.EqualTo((int)MechanismSwivelTriggerMode.CustomPerSwivel));
      Assert.That(zdo.GetString(VehicleZdoVars.Mechanism_Swivel_Targets), Is.EqualTo("101:0,-202:1,303:3"));
      Assert.That(zdo.GetBool(VehicleZdoVars.Mechanism_Swivel_SyncPhaseAtTarget), Is.True);
    });

    var loaded = cfg.Load(zdo, cfg, null);
    Assert.Multiple(() =>
    {
      Assert.That(loaded.SelectedAction, Is.EqualTo(MechanismAction.SwivelActivateMode));
      Assert.That(loaded.TargetSwivelId, Is.EqualTo(101));
      Assert.That(loaded.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
      Assert.That(loaded.SwivelSyncPhaseAtTarget, Is.True);
      Assert.That(loaded.DockRole, Is.EqualTo(VehicleDockRole.Parent));
      Assert.That(loaded.TargetStationId, Is.EqualTo("st-alpha"));
      Assert.That(loaded.SwivelTargets, Has.Count.EqualTo(3));
      Assert.That(loaded.SwivelTargets[1], Is.EqualTo(new MechanismSwivelTargetEntry(-202, MechanismSwivelTargetMode.EndToStart)));
    });

    // 2. Legacy ZDO with only Mechanism_Swivel_TargetId upgrades cleanly
    var legacyZdo = env.CreateZdo(313L, 2u);
    legacyZdo.Set(VehicleZdoVars.ToggleSwitchAction, nameof(MechanismAction.SwivelActivateMode));
    legacyZdo.Set(VehicleZdoVars.Mechanism_Swivel_TargetId, 555);
    var legacyLoaded = cfg.Load(legacyZdo, cfg, null);
    Assert.Multiple(() =>
    {
      Assert.That(legacyLoaded.TargetSwivelId, Is.EqualTo(555));
      Assert.That(legacyLoaded.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.SyncAll));
      Assert.That(legacyLoaded.SwivelTargets, Is.EqualTo(new[] { new MechanismSwivelTargetEntry(555, MechanismSwivelTargetMode.StartToEnd) }));
    });
  }

  [Test]
  public void SerializeDeserialize_RoundTripsFullPacket_AndLegacyTruncatedPackets()
  {
    var original = new MechanismSwitchCustomConfig
    {
      SelectedAction = MechanismAction.SwivelActivateMode,
      SwivelTriggerMode = MechanismSwivelTriggerMode.CustomPerSwivel,
      SwivelSyncPhaseAtTarget = true,
      DockRole = VehicleDockRole.Child,
      TargetStationId = "station-1"
    };
    original.SetSwivelTargets(new[]
    {
      new MechanismSwivelTargetEntry(11, MechanismSwivelTargetMode.EndToStart),
      new MechanismSwivelTargetEntry(22, MechanismSwivelTargetMode.ToggleCurrent)
    });

    var pkg = new ZPackage();
    original.Serialize(pkg);
    var parsed = original.Deserialize(pkg);
    Assert.Multiple(() =>
    {
      Assert.That(parsed.SelectedAction, Is.EqualTo(MechanismAction.SwivelActivateMode));
      Assert.That(parsed.TargetSwivelId, Is.EqualTo(11));
      Assert.That(parsed.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
      Assert.That(parsed.SwivelSyncPhaseAtTarget, Is.True);
      Assert.That(parsed.SwivelTargets, Is.EqualTo(original.SwivelTargets));
      Assert.That(parsed.GetStableHashCode(), Is.EqualTo(original.GetStableHashCode()));
    });

    // Legacy 2-field packet (action + targetSwivelId)
    var legacy2 = new ZPackage();
    legacy2.Write((int)MechanismAction.SwivelActivateMode);
    legacy2.Write(88);
    var parsed2 = original.Deserialize(legacy2);
    Assert.Multiple(() =>
    {
      Assert.That(parsed2.TargetSwivelId, Is.EqualTo(88));
      Assert.That(parsed2.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.SyncAll));
      Assert.That(parsed2.SwivelTargets, Is.EqualTo(new[] { new MechanismSwivelTargetEntry(88, MechanismSwivelTargetMode.StartToEnd) }));
    });

    // Legacy 4-field packet (action + targetSwivelId + dockRole + stationId)
    var legacy4 = new ZPackage();
    legacy4.Write((int)MechanismAction.VehicleDock);
    legacy4.Write(99);
    legacy4.Write(999); // invalid dock role -> defaults Child
    legacy4.Write("st-4");
    var parsed4 = original.Deserialize(legacy4);
    Assert.Multiple(() =>
    {
      Assert.That(parsed4.DockRole, Is.EqualTo(VehicleDockRole.Child));
      Assert.That(parsed4.TargetStationId, Is.EqualTo("st-4"));
      Assert.That(parsed4.TargetSwivelId, Is.EqualTo(99));
      Assert.That(parsed4.SwivelTargets, Has.Count.EqualTo(1));
    });
  }

  [Test]
  public void ApplyFrom_ApplyTo_SetSingle_AndInterfaceAccessors_WorkCleanly()
  {
    var source = new MechanismSwitchCustomConfig();
    source.SetSingleSwivelTarget(42);
    Assert.That(source.SwivelTargets, Has.Count.EqualTo(1));
    source.SetSingleSwivelTarget(0);
    Assert.That(source.SwivelTargets, Is.Empty);
    Assert.That(source.TargetSwivelId, Is.EqualTo(0));

    source.SelectedAction = MechanismAction.SwivelActivateMode;
    source.SwivelTriggerMode = MechanismSwivelTriggerMode.CustomPerSwivel;
    source.SwivelSyncPhaseAtTarget = true;
    source.SetSwivelTargets(new[]
    {
      new MechanismSwivelTargetEntry(10, MechanismSwivelTargetMode.StartToEnd),
      new MechanismSwivelTargetEntry(20, MechanismSwivelTargetMode.ForceToStart)
    });

    var dest = new MechanismSwitchCustomConfig();
    source.ApplyTo(dest);
    Assert.Multiple(() =>
    {
      Assert.That(dest.SwivelTargets, Is.EqualTo(source.SwivelTargets));
      Assert.That(dest.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.CustomPerSwivel));
      Assert.That(dest.SwivelSyncPhaseAtTarget, Is.True);
      Assert.That(dest.TargetSwivelId, Is.EqualTo(10));
    });

    IMechanismSwitchConfig iface = dest;
    iface.SwivelTriggerMode = (MechanismSwivelTriggerMode)77;
    Assert.That(iface.SwivelTriggerMode, Is.EqualTo(MechanismSwivelTriggerMode.SyncAll));
    iface.SwivelTargets = new List<MechanismSwivelTargetEntry>
    {
      new(10, MechanismSwivelTargetMode.StartToEnd),
      new(0, MechanismSwivelTargetMode.ForceToEnd)
    };
    Assert.That(iface.SwivelTargets, Has.Count.EqualTo(1));
    iface.SwivelSyncPhaseAtTarget = false;
    Assert.That(iface.SwivelSyncPhaseAtTarget, Is.False);
    iface.TargetStationId = null!;
    Assert.That(iface.TargetStationId, Is.EqualTo(string.Empty));
    iface.TargetSwivel = null;
    Assert.That(iface.TargetSwivelId, Is.EqualTo(0));

    var hashBefore = source.GetStableHashCode();
    source.SwivelSyncPhaseAtTarget = false;
    Assert.That(source.GetStableHashCode(), Is.Not.EqualTo(hashBefore));
  }
}

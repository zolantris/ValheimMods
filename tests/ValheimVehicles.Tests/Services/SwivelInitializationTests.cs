using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.UI;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelInitializationTests
{
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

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

  private static ZDO CreateZdo(long userId, uint id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(userId, id);
    ZdoPositionField.SetValue(zdo, Vector3.zero);
    return zdo;
  }

  private static (object? prevZdoMan, object? prevZNet, object? prevIsServer) InstallTestZdoEnvironment(long sessionId)
  {
    var prevZdoMan = ZdoManInstanceField.GetValue(null);
    var prevZNet = ZNetInstanceField.GetValue(null);
    var prevIsServer = ZNetIsServerField.IsStatic ? ZNetIsServerField.GetValue(null) : null;

    var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);
    ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, true);

    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    ZdoManSessionIdField.SetValue(zdoMan, sessionId);
    ZdoManClientChangeQueueField.SetValue(zdoMan, new HashSet<ZDOID>());
    ZdoManObjectsByIdField.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);
    return (prevZdoMan, prevZNet, prevIsServer);
  }

  private static void RestoreTestZdoEnvironment((object? prevZdoMan, object? prevZNet, object? prevIsServer) saved)
  {
    ZdoManInstanceField.SetValue(null, saved.prevZdoMan);
    ZNetInstanceField.SetValue(null, saved.prevZNet);
    if (ZNetIsServerField.IsStatic && saved.prevIsServer != null)
    {
      ZNetIsServerField.SetValue(null, saved.prevIsServer);
    }
  }

  [TestCase(0f)]
  [TestCase(-0f)]
  [TestCase(-10f)]
  [TestCase(float.NaN)]
  [TestCase(float.PositiveInfinity)]
  [TestCase(float.NegativeInfinity)]
  public void NormalizeInterpolationSpeed_MissingOrInvalidValueUsesDefault(float speed)
  {
    Assert.That(
      SwivelInterpolationCore.Normalize(speed),
      Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
  }

  [TestCase(0.25f, SwivelInterpolationCore.MinSpeed)]
  [TestCase(1f, SwivelInterpolationCore.MinSpeed)]
  [TestCase(25f, 25f)]
  [TestCase(100f, SwivelInterpolationCore.MaxSpeed)]
  [TestCase(150f, SwivelInterpolationCore.MaxSpeed)]
  public void NormalizeInterpolationSpeed_ValidValuesAreClamped(float speed, float expected)
  {
    Assert.That(SwivelInterpolationCore.Normalize(speed), Is.EqualTo(expected));
  }

  [TestCase(0f, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(-5f, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(float.NaN, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(float.PositiveInfinity, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(0.25f, SwivelInterpolationCore.MinSpeed)]
  [TestCase(25f, 25f)]
  [TestCase(200f, SwivelInterpolationCore.MaxSpeed)]
  public void SwivelCustomConfig_InterpolationSpeedSetter_CannotBeSetToZeroOrOutOfRange(float input, float expected)
  {
    var config = new SwivelCustomConfig { InterpolationSpeed = input };

    Assert.That(config.InterpolationSpeed, Is.EqualTo(expected));
  }

  [Test]
  public void SwivelCustomConfig_UninitializedInstance_StillReturnsDefaultSpeed()
  {
    var uninitialized = (SwivelCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(SwivelCustomConfig));

    Assert.That(uninitialized.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
  }

  [TestCase(0f, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(-3f, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(float.NaN, SwivelInterpolationCore.DefaultSpeed)]
  [TestCase(0.5f, SwivelInterpolationCore.MinSpeed)]
  [TestCase(18f, 18f)]
  [TestCase(120f, SwivelInterpolationCore.MaxSpeed)]
  public void StoredSwivelCustomConfig_InterpolationSpeed_CannotBeSetToZeroOrOutOfRange(float input, float expected)
  {
    var stored = new StoredSwivelCustomConfig { InterpolationSpeed = input };
    var uninitialized = (StoredSwivelCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(StoredSwivelCustomConfig));

    Assert.Multiple(() =>
    {
      Assert.That(stored.InterpolationSpeed, Is.EqualTo(expected));
      Assert.That(uninitialized.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
    });
  }

  [Test]
  public void SwivelConfig_AppliesDefaultInterpolationToInitializedComponent()
  {
    var target = new TestSwivelConfig();
    var config = new SwivelCustomConfig
    {
      InterpolationSpeed = 0f,
      Mode = SwivelMode.Rotate,
      HingeAxes = HingeAxis.Y,
      MaxEuler = new Vector3(1f, 2f, 3f),
      MovementOffset = new Vector3(4f, 5f, 6f),
      MinTrackingRange = 3f,
      MaxTrackingRange = 40f,
      MotionState = MotionState.AtTarget
    };

    config.ApplyTo(target);

    Assert.Multiple(() =>
    {
      Assert.That(config.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
      Assert.That(target.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
      Assert.That(target.Mode, Is.EqualTo(SwivelMode.Rotate));
      Assert.That(target.HingeAxes, Is.EqualTo(HingeAxis.Y));
      Assert.That(target.MaxEuler, Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(target.MovementOffset, Is.EqualTo(new Vector3(4f, 5f, 6f)));
      Assert.That(target.MinTrackingRange, Is.EqualTo(3f));
      Assert.That(target.MaxTrackingRange, Is.EqualTo(40f));
      Assert.That(target.MotionState, Is.EqualTo(MotionState.AtTarget));
    });
  }

  [Test]
  public void SwivelConfig_LoadsInvalidComponentInterpolationAsDefault()
  {
    var config = new SwivelCustomConfig();

    config.ApplyFrom(new TestSwivelConfig { InterpolationSpeed = float.NaN });

    Assert.That(config.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
  }

  [TestCase(MotionState.AtStart, MotionState.AtStart)]
  [TestCase(MotionState.AtTarget, MotionState.AtTarget)]
  [TestCase(MotionState.ToStart, MotionState.AtStart)]
  [TestCase(MotionState.ToTarget, MotionState.AtTarget)]
  [TestCase((MotionState)999, MotionState.AtStart)]
  public void GetCompleteMotionState_ReturnsExpectedTerminalState(MotionState current, MotionState expected)
  {
    Assert.That(SwivelCustomConfig.GetCompleteMotionState(current), Is.EqualTo(expected));
  }

  [TestCase(MotionState.AtStart, MotionState.ToTarget)]
  [TestCase(MotionState.AtTarget, MotionState.ToStart)]
  [TestCase(MotionState.ToStart, MotionState.ToTarget)]
  [TestCase(MotionState.ToTarget, MotionState.ToStart)]
  [TestCase((MotionState)999, MotionState.AtStart)]
  public void GetNextMotionState_ReturnsExpectedNextState(MotionState current, MotionState expected)
  {
    Assert.That(SwivelCustomConfig.GetNextMotionState(current), Is.EqualTo(expected));
  }

  [Test]
  public void GetStableHashCode_IsDeterministicAndChangesWithFields()
  {
    var a = new SwivelCustomConfig
    {
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 12f,
      MinTrackingRange = 5f,
      MaxTrackingRange = 50f,
      HingeAxes = HingeAxis.X | HingeAxis.Y,
      MaxEuler = new Vector3(10f, 20f, 30f),
      MovementOffset = new Vector3(1f, 2f, 3f),
      MotionState = MotionState.ToTarget
    };
    var b = new SwivelCustomConfig();
    b.ApplyFrom(a);

    Assert.That(a.GetStableHashCode(), Is.EqualTo(b.GetStableHashCode()));

    b.InterpolationSpeed = 24f;
    Assert.That(a.GetStableHashCode(), Is.Not.EqualTo(b.GetStableHashCode()));
  }

  [Test]
  public void SerializeAndDeserialize_RoundTripsAndNormalizesZeroSpeedFromPackage()
  {
    var original = new SwivelCustomConfig
    {
      SwivelName = "Main Cargo Ramp",
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 33f,
      MinTrackingRange = 4f,
      MaxTrackingRange = 60f,
      HingeAxes = HingeAxis.Y | HingeAxis.Z,
      MaxEuler = new Vector3(15f, 45f, 90f),
      MovementOffset = new Vector3(2f, -3f, 5f),
      StartPosition = new Vector3(-1f, 3f, 2f),
      StartEuler = new Vector3(10f, 90f, -20f),
      MotionState = MotionState.AtTarget,
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtStart,
      LoopMode = SwivelLoopMode.MaxLoops,
      MaxLoops = 6,
      LoopDelayMode = SwivelLoopDelayMode.Delayed,
      LoopDelaySeconds = 2.5f
    };

    var pkg = new ZPackage();
    original.Serialize(pkg);

    var roundTripped = original.Deserialize(pkg);
    Assert.Multiple(() =>
    {
      Assert.That(roundTripped.SwivelName, Is.EqualTo("Main Cargo Ramp"));
      Assert.That(roundTripped.Mode, Is.EqualTo(original.Mode));
      Assert.That(roundTripped.InterpolationSpeed, Is.EqualTo(33f));
      Assert.That(roundTripped.MinTrackingRange, Is.EqualTo(4f));
      Assert.That(roundTripped.MaxTrackingRange, Is.EqualTo(60f));
      Assert.That(roundTripped.HingeAxes, Is.EqualTo(HingeAxis.Y | HingeAxis.Z));
      Assert.That(roundTripped.MaxEuler, Is.EqualTo(new Vector3(15f, 45f, 90f)));
      Assert.That(roundTripped.MovementOffset, Is.EqualTo(new Vector3(2f, -3f, 5f)));
      Assert.That(roundTripped.StartPosition, Is.EqualTo(new Vector3(-1f, 3f, 2f)));
      Assert.That(roundTripped.StartEuler, Is.EqualTo(new Vector3(10f, 90f, -20f)));
      Assert.That(roundTripped.MotionState, Is.EqualTo(MotionState.AtTarget));
      Assert.That(roundTripped.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
      Assert.That(roundTripped.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));
      Assert.That(roundTripped.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
      Assert.That(roundTripped.MaxLoops, Is.EqualTo(6));
      Assert.That(roundTripped.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
      Assert.That(roundTripped.LoopDelaySeconds, Is.EqualTo(2.5f));
    });

    // Simulate a legacy/corrupt ZPackage containing 0f interpolation speed.
    using var ms = new MemoryStream();
    using (var writer = new BinaryWriter(ms))
    {
      writer.Write((int)SwivelMode.Move);
      writer.Write(0f);
      writer.Write(5f);
      writer.Write(50f);
      writer.Write((int)HingeAxis.X);
      writer.Write(1f);
      writer.Write(1f);
      writer.Write(1f);
      writer.Write(0f);
      writer.Write(1f);
      writer.Write(0f);
      writer.Write((int)MotionState.AtStart);
    }

    var corruptPkg = new ZPackage(ms.ToArray());
    var deserializedCorrupt = original.Deserialize(corruptPkg);
    Assert.Multiple(() =>
    {
      Assert.That(deserializedCorrupt.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
      Assert.That(deserializedCorrupt.StartPosition, Is.EqualTo(Vector3.zero));
      Assert.That(deserializedCorrupt.StartEuler, Is.EqualTo(Vector3.zero));
      Assert.That(deserializedCorrupt.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.Manual));
      Assert.That(deserializedCorrupt.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtTarget));
      Assert.That(deserializedCorrupt.LoopMode, Is.EqualTo(SwivelLoopMode.None));
      Assert.That(deserializedCorrupt.MaxLoops, Is.EqualTo(SwivelLoopCore.DefaultMaxLoops));
      Assert.That(deserializedCorrupt.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Instant));
      Assert.That(deserializedCorrupt.LoopDelaySeconds, Is.EqualTo(SwivelLoopCore.DefaultDelaySeconds));
      Assert.That(deserializedCorrupt.SwivelName, Is.EqualTo(string.Empty));
    });
  }

  [Test]
  public void SaveAndLoad_ZdoPersistence_NeverWritesOrLoadsZeroInterpolationSpeed()
  {
    var savedEnv = InstallTestZdoEnvironment(101L);
    var zdo = CreateZdo(101L, 1u);
    zdo.SetOwner(101L);
    try
    {
      var config = new SwivelCustomConfig
      {
        SwivelName = "Cargo Lift",
        Mode = SwivelMode.Rotate,
        InterpolationSpeed = 0f,
        MinTrackingRange = 6f,
        MaxTrackingRange = 42f,
        HingeAxes = HingeAxis.X | HingeAxis.Z,
        MaxEuler = new Vector3(10f, 20f, 30f),
        MovementOffset = new Vector3(7f, 8f, 9f),
        StartPosition = new Vector3(1.5f, 2.5f, -3.5f),
        StartEuler = new Vector3(15f, 90f, -45f),
        MotionState = MotionState.AtTarget,
        ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
        StationDockedState = SwivelStationDockedState.AtStart,
        LoopMode = SwivelLoopMode.MaxLoops,
        MaxLoops = 4,
        LoopDelayMode = SwivelLoopDelayMode.Delayed,
        LoopDelaySeconds = 2.5f
      };

      // Regression: SaveAll must persist non-zero StartPosition, StartEuler, and SwivelName
      // directly into a fresh ZDO (previously SetDelta<Vector3> silently dropped Vec3 keys,
      // causing CommitConfigChange -> Load() to reset StartPosition & StartEuler back to zero).
      config.Save(zdo, config, null);
      var loadedAfterSaveAll = config.LoadAll(zdo, new TestSwivelConfig());
      Assert.Multiple(() =>
      {
        Assert.That(zdo.GetFloat(SwivelCustomConfig.Key_LerpSpeed, -1f), Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
        Assert.That(zdo.GetVec3(SwivelCustomConfig.Key_StartPosition, Vector3.zero), Is.EqualTo(new Vector3(1.5f, 2.5f, -3.5f)));
        Assert.That(zdo.GetVec3(SwivelCustomConfig.Key_StartEuler, Vector3.zero), Is.EqualTo(new Vector3(15f, 90f, -45f)));
        Assert.That(zdo.GetString(SwivelCustomConfig.Key_SwivelName, string.Empty), Is.EqualTo("Cargo Lift"));
        Assert.That(loadedAfterSaveAll.StartPosition, Is.EqualTo(new Vector3(1.5f, 2.5f, -3.5f)));
        Assert.That(loadedAfterSaveAll.StartEuler, Is.EqualTo(new Vector3(15f, 90f, -45f)));
        Assert.That(loadedAfterSaveAll.SwivelName, Is.EqualTo("Cargo Lift"));
      });

      // SaveByKey with an external ISwivelConfig whose InterpolationSpeed is 0f still saves DefaultSpeed.
      var rawZeroConfig = new TestSwivelConfig
      {
        SwivelName = "Side Boarding Gate",
        Mode = SwivelMode.Move,
        InterpolationSpeed = 0f,
        MinTrackingRange = 8f,
        MaxTrackingRange = 75f,
        HingeAxes = HingeAxis.Y,
        MaxEuler = new Vector3(11f, 22f, 33f),
        MovementOffset = new Vector3(1f, 2f, 3f),
        StartPosition = new Vector3(-2f, 4f, 6f),
        StartEuler = new Vector3(15f, -45f, 90f),
        MotionState = MotionState.ToStart,
        ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
        StationDockedState = SwivelStationDockedState.AtStart,
        LoopMode = SwivelLoopMode.MaxLoops,
        MaxLoops = 5,
        LoopDelayMode = SwivelLoopDelayMode.Delayed,
        LoopDelaySeconds = 3.5f
      };

      var allKeys = new[]
      {
        SwivelCustomConfig.Key_Mode,
        SwivelCustomConfig.Key_LerpSpeed,
        SwivelCustomConfig.Key_TrackMin,
        SwivelCustomConfig.Key_TrackMax,
        SwivelCustomConfig.Key_HingeAxes,
        SwivelCustomConfig.Key_MaxX,
        SwivelCustomConfig.Key_MaxY,
        SwivelCustomConfig.Key_MaxZ,
        SwivelCustomConfig.Key_OffsetX,
        SwivelCustomConfig.Key_OffsetY,
        SwivelCustomConfig.Key_OffsetZ,
        SwivelCustomConfig.Key_StartPosition,
        SwivelCustomConfig.Key_StartEuler,
        SwivelCustomConfig.Key_MotionState,
        SwivelCustomConfig.Key_ActivationTrigger,
        SwivelCustomConfig.Key_StationDockedState,
        SwivelCustomConfig.Key_LoopMode,
        SwivelCustomConfig.Key_MaxLoops,
        SwivelCustomConfig.Key_LoopDelayMode,
        SwivelCustomConfig.Key_LoopDelaySeconds,
        SwivelCustomConfig.Key_SwivelName,
        "swivel_unknown_key"
      };

      foreach (var key in allKeys)
      {
        config.SaveByKey(zdo, rawZeroConfig, key);
      }

      Assert.That(zdo.GetFloat(SwivelCustomConfig.Key_LerpSpeed, -1f), Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));

      // Save with explicit filter keys routes through SaveByKey.
      config.InterpolationSpeed = 42f;
      config.Save(zdo, config, [SwivelCustomConfig.Key_LerpSpeed]);
      Assert.That(zdo.GetFloat(SwivelCustomConfig.Key_LerpSpeed, -1f), Is.EqualTo(42f));

      // Corrupt ZDO directly to 0f and verify LoadAll / LoadByKeys both recover DefaultSpeed.
      zdo.Set(SwivelCustomConfig.Key_LerpSpeed, 0f);
      var loadedAll = config.Load(zdo, new TestSwivelConfig { InterpolationSpeed = 0f });
      Assert.Multiple(() =>
      {
        Assert.That(loadedAll.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
        Assert.That(loadedAll.Mode, Is.EqualTo(SwivelMode.Move));
        Assert.That(loadedAll.MinTrackingRange, Is.EqualTo(8f));
        Assert.That(loadedAll.MaxTrackingRange, Is.EqualTo(75f));
        Assert.That(loadedAll.HingeAxes, Is.EqualTo(HingeAxis.Y));
        Assert.That(loadedAll.MaxEuler, Is.EqualTo(new Vector3(11f, 22f, 33f)));
        Assert.That(loadedAll.MovementOffset, Is.EqualTo(new Vector3(1f, 2f, 3f)));
        Assert.That(loadedAll.StartPosition, Is.EqualTo(new Vector3(-2f, 4f, 6f)));
        Assert.That(loadedAll.StartEuler, Is.EqualTo(new Vector3(15f, -45f, 90f)));
        Assert.That(loadedAll.MotionState, Is.EqualTo(MotionState.ToStart));
        Assert.That(loadedAll.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
        Assert.That(loadedAll.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));
        Assert.That(loadedAll.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
        Assert.That(loadedAll.MaxLoops, Is.EqualTo(5));
        Assert.That(loadedAll.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
        Assert.That(loadedAll.LoopDelaySeconds, Is.EqualTo(3.5f));
        Assert.That(loadedAll.SwivelName, Is.EqualTo("Side Boarding Gate"));
      });

      var loadedByKeys = config.Load(zdo, new TestSwivelConfig { InterpolationSpeed = 0f }, allKeys);
      Assert.Multiple(() =>
      {
        Assert.That(loadedByKeys.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
        Assert.That(loadedByKeys.MaxEuler, Is.EqualTo(new Vector3(11f, 22f, 33f)));
        Assert.That(loadedByKeys.MovementOffset, Is.EqualTo(new Vector3(1f, 2f, 3f)));
        Assert.That(loadedByKeys.StartPosition, Is.EqualTo(new Vector3(-2f, 4f, 6f)));
        Assert.That(loadedByKeys.StartEuler, Is.EqualTo(new Vector3(15f, -45f, 90f)));
        Assert.That(loadedByKeys.Mode, Is.EqualTo(SwivelMode.Move));
        Assert.That(loadedByKeys.HingeAxes, Is.EqualTo(HingeAxis.Y));
        Assert.That(loadedByKeys.MotionState, Is.EqualTo(MotionState.ToStart));
        Assert.That(loadedByKeys.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
        Assert.That(loadedByKeys.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));
        Assert.That(loadedByKeys.LoopMode, Is.EqualTo(SwivelLoopMode.MaxLoops));
        Assert.That(loadedByKeys.MaxLoops, Is.EqualTo(5));
        Assert.That(loadedByKeys.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
        Assert.That(loadedByKeys.LoopDelaySeconds, Is.EqualTo(3.5f));
        Assert.That(loadedByKeys.SwivelName, Is.EqualTo("Side Boarding Gate"));
      });
    }
    finally
    {
      ZDOExtraData.Release(zdo, zdo.m_uid);
      RestoreTestZdoEnvironment(savedEnv);
    }
  }

  [Test]
  public void LoadAll_OnBrandNewEmptyZdo_UsesNormalizedFallbackAndNeverZero()
  {
    var emptyZdo = CreateZdo(102L, 2u);
    try
    {
      var config = new SwivelCustomConfig();
      var loaded = config.LoadAll(emptyZdo, new TestSwivelConfig { InterpolationSpeed = 0f });

      Assert.That(loaded.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
    }
    finally
    {
      ZDOExtraData.Release(emptyZdo, emptyZdo.m_uid);
    }
  }

  [Test]
  public void NewSwivelCustomConfig_DefaultsMatchSwivelComponentAndProduceNonInstantDurationOnEmptyZdo()
  {
    var emptyZdo = CreateZdo(103L, 3u);
    try
    {
      var defaults = new SwivelCustomConfig();
      var loadedFromEmptyZdo = defaults.Load(emptyZdo, defaults);

      var durationToTarget = SwivelPoseCore.ComputeMotionDuration(loadedFromEmptyZdo, MotionState.ToTarget);
      var durationToStart = SwivelPoseCore.ComputeMotionDuration(loadedFromEmptyZdo, MotionState.ToStart);

      // Default Rotate mode (45 deg on X axis) at DefaultSpeed=10 (10 * 3 = 30 deg/s) => 1.5s, never instant 0.01s!
      Assert.Multiple(() =>
      {
        Assert.That(loadedFromEmptyZdo.Mode, Is.EqualTo(SwivelMode.Rotate));
        Assert.That(loadedFromEmptyZdo.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
        Assert.That(loadedFromEmptyZdo.HingeAxes, Is.EqualTo(HingeAxis.X));
        Assert.That(loadedFromEmptyZdo.MaxEuler, Is.EqualTo(SwivelCustomConfig.DefaultMaxEuler));
        Assert.That(loadedFromEmptyZdo.MinTrackingRange, Is.EqualTo(SwivelCustomConfig.DefaultMinTrackingRange));
        Assert.That(loadedFromEmptyZdo.MaxTrackingRange, Is.EqualTo(SwivelCustomConfig.DefaultMaxTrackingRange));
        Assert.That(durationToTarget, Is.EqualTo(1.5f).Within(0.01f));
        Assert.That(durationToStart, Is.EqualTo(1.5f).Within(0.01f));
      });
    }
    finally
    {
      ZDOExtraData.Release(emptyZdo, emptyZdo.m_uid);
    }
  }

  [Test]
  public void SaveAll_OnEmptyZdo_PersistsExplicitZeroValuesAndVectorStartPose()
  {
    var savedEnv = InstallTestZdoEnvironment(104L);
    var zdo = CreateZdo(104L, 4u);
    zdo.SetOwner(104L);
    try
    {
      var explicitConfig = new SwivelCustomConfig
      {
        Mode = SwivelMode.None,
        InterpolationSpeed = 12f,
        HingeAxes = HingeAxis.None,
        MaxEuler = Vector3.zero,
        MovementOffset = Vector3.zero,
        StartPosition = new Vector3(1.5f, -2f, 3.5f),
        StartEuler = new Vector3(10f, 90f, -15f)
      };

      explicitConfig.SaveAll(zdo, explicitConfig);

      // Loading with a fresh default SwivelCustomConfig fallback must preserve explicit 0 / None / StartPose values.
      var reloaded = new SwivelCustomConfig();
      reloaded = reloaded.LoadAll(zdo, reloaded);

      Assert.Multiple(() =>
      {
        Assert.That(reloaded.Mode, Is.EqualTo(SwivelMode.None));
        Assert.That(reloaded.InterpolationSpeed, Is.EqualTo(12f));
        Assert.That(reloaded.HingeAxes, Is.EqualTo(HingeAxis.None));
        Assert.That(reloaded.MaxEuler, Is.EqualTo(Vector3.zero));
        Assert.That(reloaded.StartPosition, Is.EqualTo(new Vector3(1.5f, -2f, 3.5f)));
        Assert.That(reloaded.StartEuler, Is.EqualTo(new Vector3(10f, 90f, -15f)));
      });
    }
    finally
    {
      ZDOExtraData.Release(zdo, zdo.m_uid);
      RestoreTestZdoEnvironment(savedEnv);
    }
  }

  [Test]
  public void SerializeToJson_And_DeserializeFromJson_PreserveValuesAndClampInvalidSpeed()
  {
    var config = new SwivelCustomConfig
    {
      SwivelName = "Drawbridge",
      Mode = SwivelMode.Rotate,
      InterpolationSpeed = 27.5f,
      HingeAxes = HingeAxis.X | HingeAxis.Y,
      MaxEuler = new Vector3(12f, 34f, 56f),
      MovementOffset = new Vector3(1f, 2f, 3f),
      StartPosition = new Vector3(4f, -2f, 1.5f),
      StartEuler = new Vector3(0f, 135f, 15f),
      ActivationTrigger = SwivelActivationTrigger.VehicleStationDock,
      StationDockedState = SwivelStationDockedState.AtStart,
      LoopMode = SwivelLoopMode.Infinite,
      MaxLoops = 8,
      LoopDelayMode = SwivelLoopDelayMode.Delayed,
      LoopDelaySeconds = 4f
    };

    var jsonDto = config.SerializeToJson();
    Assert.Multiple(() =>
    {
      Assert.That(jsonDto.SwivelName, Is.EqualTo("Drawbridge"));
      Assert.That(jsonDto.Mode, Is.EqualTo(SwivelMode.Rotate));
      Assert.That(jsonDto.InterpolationSpeed, Is.EqualTo(27.5f));
      Assert.That(jsonDto.HingeAxes, Is.EqualTo(HingeAxis.X | HingeAxis.Y));
      Assert.That(jsonDto.MaxEuler.ToVector3(), Is.EqualTo(new Vector3(12f, 34f, 56f)));
      Assert.That(jsonDto.MovementOffset.ToVector3(), Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(jsonDto.StartPosition.ToVector3(), Is.EqualTo(new Vector3(4f, -2f, 1.5f)));
      Assert.That(jsonDto.StartEuler.ToVector3(), Is.EqualTo(new Vector3(0f, 135f, 15f)));
      Assert.That(jsonDto.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.VehicleStationDock));
      Assert.That(jsonDto.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtStart));
      Assert.That(jsonDto.LoopMode, Is.EqualTo(SwivelLoopMode.Infinite));
      Assert.That(jsonDto.MaxLoops, Is.EqualTo(8));
      Assert.That(jsonDto.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Delayed));
      Assert.That(jsonDto.LoopDelaySeconds, Is.EqualTo(4f));
    });

    // Simulate deserializing a legacy snapshot with 0 speed / unset new fields.
    var zeroDto = (StoredSwivelCustomConfig)RuntimeHelpers.GetUninitializedObject(typeof(StoredSwivelCustomConfig));
    zeroDto.Mode = SwivelMode.Move;
    zeroDto.HingeAxes = HingeAxis.Z;
    zeroDto.MaxEuler = new SerializableVector3(5f, 10f, 15f);
    zeroDto.MovementOffset = new SerializableVector3(3f, 4f, 5f);

    config.DeserializeFromJson(zeroDto);
    Assert.Multiple(() =>
    {
      Assert.That(config.Mode, Is.EqualTo(SwivelMode.Move));
      Assert.That(config.InterpolationSpeed, Is.EqualTo(SwivelInterpolationCore.DefaultSpeed));
      Assert.That(config.HingeAxes, Is.EqualTo(HingeAxis.Z));
      Assert.That(config.MaxEuler, Is.EqualTo(new Vector3(5f, 10f, 15f)));
      Assert.That(config.MovementOffset, Is.EqualTo(new Vector3(3f, 4f, 5f)));
      Assert.That(config.StartPosition, Is.EqualTo(Vector3.zero));
      Assert.That(config.StartEuler, Is.EqualTo(Vector3.zero));
      Assert.That(config.ActivationTrigger, Is.EqualTo(SwivelActivationTrigger.Manual));
      Assert.That(config.StationDockedState, Is.EqualTo(SwivelStationDockedState.AtTarget));
      Assert.That(config.LoopMode, Is.EqualTo(SwivelLoopMode.None));
      Assert.That(config.MaxLoops, Is.EqualTo(SwivelLoopCore.DefaultMaxLoops));
      Assert.That(config.LoopDelayMode, Is.EqualTo(SwivelLoopDelayMode.Instant));
      Assert.That(config.LoopDelaySeconds, Is.EqualTo(SwivelLoopCore.DefaultDelaySeconds));
      Assert.That(config.SwivelName, Is.EqualTo(string.Empty));
    });
  }

  private sealed class TestSwivelConfig : ISwivelConfig
  {
    public string SwivelName { get; set; } = string.Empty;
    public SwivelMode Mode { get; set; }
    public float InterpolationSpeed { get; set; }
    public float MinTrackingRange { get; set; }
    public float MaxTrackingRange { get; set; }
    public HingeAxis HingeAxes { get; set; }
    public Vector3 MaxEuler { get; set; }
    public Vector3 MovementOffset { get; set; }
    public Vector3 StartPosition { get; set; }
    public Vector3 StartEuler { get; set; }
    public MotionState MotionState { get; set; }
    public SwivelActivationTrigger ActivationTrigger { get; set; }
    public SwivelStationDockedState StationDockedState { get; set; }
    public SwivelLoopMode LoopMode { get; set; }
    public int MaxLoops { get; set; }
    public SwivelLoopDelayMode LoopDelayMode { get; set; }
    public float LoopDelaySeconds { get; set; }
  }
}

using NUnit.Framework;
using ValheimVehicles.SharedScripts.Recall;

namespace VehicleTools.Tests.Recall;

[TestFixture]
public class RecallValidationCoreTests
{
  [Test]
  public void ComputeEffectiveMaxDistance_SixLevelsScaleBy500m()
  {
    Assert.That(RecallValidationCore.ComputeEffectiveMaxDistance(1, 1000f, 500f), Is.EqualTo(1000f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxDistance(2, 1000f, 500f), Is.EqualTo(1500f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxDistance(3, 1000f, 500f), Is.EqualTo(2000f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxDistance(4, 1000f, 500f), Is.EqualTo(2500f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxDistance(5, 1000f, 500f), Is.EqualTo(3000f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxDistance(6, 1000f, 500f), Is.EqualTo(3500f));
    Assert.That(float.IsPositiveInfinity(RecallValidationCore.ComputeEffectiveMaxDistance(1, 0f, 500f)), Is.True);
  }

  [Test]
  public void ComputeEffectiveMaxChargeCapacity_SixLevelsScaleBy50()
  {
    Assert.That(RecallValidationCore.ComputeEffectiveMaxChargeCapacity(1, 100f, 50f), Is.EqualTo(100f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxChargeCapacity(4, 100f, 50f), Is.EqualTo(250f));
    Assert.That(RecallValidationCore.ComputeEffectiveMaxChargeCapacity(6, 100f, 50f), Is.EqualTo(350f));
  }

  [Test]
  public void ComputeRecallEnergyCost_ScalesWithDistanceAndDiscount()
  {
    Assert.That(RecallValidationCore.ComputeRecallEnergyCost(500f, 1, 25f, 50f, 0f), Is.EqualTo(50f).Within(0.001f));
    Assert.That(RecallValidationCore.ComputeRecallEnergyCost(1000f, 1, 25f, 50f, 0f), Is.EqualTo(75f).Within(0.001f));
    Assert.That(RecallValidationCore.ComputeRecallEnergyCost(2000f, 1, 25f, 50f, 0f), Is.EqualTo(125f).Within(0.001f));
    Assert.That(RecallValidationCore.ComputeRecallEnergyCost(1000f, 3, 25f, 50f, 0.1f), Is.EqualTo(60f).Within(0.001f));
    Assert.That(RecallValidationCore.ComputeRecallEnergyCost(float.NaN, 1, 25f, 50f, 0f), Is.EqualTo(25f));
  }

  [Test]
  public void CanBypassPortalRestrictions_RespectsTierAndConfig()
  {
    Assert.That(RecallValidationCore.CanBypassPortalRestrictions(false, true, 4, 1), Is.True);
    Assert.That(RecallValidationCore.CanBypassPortalRestrictions(true, false, 4, 6), Is.False);
    Assert.That(RecallValidationCore.CanBypassPortalRestrictions(true, true, 4, 3), Is.False);
    Assert.That(RecallValidationCore.CanBypassPortalRestrictions(true, true, 4, 4), Is.True);
    Assert.That(RecallValidationCore.CanBypassPortalRestrictions(true, true, 4, 6), Is.True);
  }

  [Test]
  public void ValidateTeleportRequest_CoversAllFailureModes()
  {
    var binding = new RecallBindingState { VehiclePersistentId = 1, RecallEpoch = 2, StoredCharge = 100f };
    var status = new RecallVehicleStatus { VehiclePersistentId = 1, Exists = true, CurrentEpoch = 2, HasActiveBeacon = true };

    RecallFailureReason Run(
      RecallBindingState? b = null,
      RecallVehicleStatus? s = null,
      int q = 1,
      float dist = 500f,
      float cd = 0f,
      bool teleportable = true,
      bool requireBeacon = true)
    {
      return RecallValidationCore.ValidateTeleportRequest(
        b ?? binding,
        s ?? status,
        q,
        dist,
        cd,
        teleportable,
        requireBeacon,
        true,
        true,
        4,
        1000f,
        500f,
        25f,
        50f,
        0f,
        out _,
        out _);
    }

    Assert.That(Run(), Is.EqualTo(RecallFailureReason.None));
    Assert.That(Run(b: new RecallBindingState()), Is.EqualTo(RecallFailureReason.Unbound));
    Assert.That(Run(cd: 5f), Is.EqualTo(RecallFailureReason.CooldownActive));
    Assert.That(Run(s: new RecallVehicleStatus { Exists = false }), Is.EqualTo(RecallFailureReason.VehicleNotFound));
    Assert.That(Run(s: new RecallVehicleStatus { Exists = true, IsLockedByFabricationOrScrap = true }), Is.EqualTo(RecallFailureReason.VehicleFabricatingOrScrapping));
    Assert.That(Run(s: new RecallVehicleStatus { Exists = true, CurrentEpoch = 3, HasActiveBeacon = true }), Is.EqualTo(RecallFailureReason.BindingReset));
    Assert.That(Run(s: new RecallVehicleStatus { Exists = true, CurrentEpoch = 2, HasActiveBeacon = false }), Is.EqualTo(RecallFailureReason.NoBeaconOnVehicle));
    Assert.That(Run(teleportable: false, q: 3), Is.EqualTo(RecallFailureReason.PortalRestricted));
    Assert.That(Run(teleportable: false, q: 4), Is.EqualTo(RecallFailureReason.None));
    Assert.That(Run(dist: 1200f, q: 1), Is.EqualTo(RecallFailureReason.OutOfRange));
    Assert.That(Run(b: new RecallBindingState { VehiclePersistentId = 1, RecallEpoch = 2, StoredCharge = 10f }), Is.EqualTo(RecallFailureReason.InsufficientCharge));
  }

  [Test]
  public void ExceedsDriftTolerance_DistinguishesWaterAndLand()
  {
    Assert.That(RecallValidationCore.ExceedsDriftTolerance(1.5f, isSwimming: false, 1.0f, 2.5f), Is.True);
    Assert.That(RecallValidationCore.ExceedsDriftTolerance(1.5f, isSwimming: true, 1.0f, 2.5f), Is.False);
    Assert.That(RecallValidationCore.ExceedsDriftTolerance(3.0f, isSwimming: true, 1.0f, 2.5f), Is.True);
  }
}

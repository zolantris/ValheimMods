using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
public class RamAndShipEffectsTests
{
  private static RamDamageConfig CreateBaseConfig(RamVariantKind variant = RamVariantKind.Blade)
  {
    return new RamDamageConfig
    {
      Variant = variant,
      MinimumVelocityToTriggerHit = 0.5f,
      MaxVelocityMultiplier = 10f,
      OverallMultiplier = 1f,
      DamageIncreasePercentagePerTier = 0.5f,
      IsTier3 = false,
      HasMaxDamageCap = false,
      MaxDamageCap = 100f,
      PercentageDamageToSelf = 0.25f,
      CanDamageSelf = true,
      BaseDamage = new RamDamageBreakdown
      {
        Blunt = 10f,
        Pierce = 20f,
        Slash = 30f,
        Chop = 40f,
        Pickaxe = 50f
      }
    };
  }

  [TestCase(RamVariantKind.LandVehicle, true)]
  [TestCase(RamVariantKind.WaterVehicle, true)]
  [TestCase(RamVariantKind.Stake, false)]
  [TestCase(RamVariantKind.Blade, false)]
  public void IsVehicleRam_ClassifiesAllVariants(RamVariantKind variant, bool expected)
  {
    Assert.That(VehicleRamAoeMath.IsVehicleRam(variant), Is.EqualTo(expected));
  }

  [Test]
  public void ComputeMinimumVelocity_HalvesForStakeOnly()
  {
    Assert.That(VehicleRamAoeMath.ComputeMinimumVelocity(4f, RamVariantKind.Stake), Is.EqualTo(2f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ComputeMinimumVelocity(4f, RamVariantKind.Blade), Is.EqualTo(4f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ComputeMinimumVelocity(4f, RamVariantKind.LandVehicle), Is.EqualTo(4f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ComputeMinimumVelocity(4f, RamVariantKind.WaterVehicle), Is.EqualTo(4f).Within(1e-5f));
  }

  [Test]
  public void ComputeHitRadius_ClampsAndHalvesForStake()
  {
    Assert.That(VehicleRamAoeMath.ComputeHitRadius(0.01f, RamVariantKind.Blade), Is.EqualTo(0.1f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ComputeHitRadius(100f, RamVariantKind.Blade), Is.EqualTo(50f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ComputeHitRadius(10f, RamVariantKind.Stake), Is.EqualTo(5f).Within(1e-5f));
  }

  [Test]
  public void ClampHitInterval_ClampsToBounds()
  {
    Assert.That(VehicleRamAoeMath.ClampHitInterval(0.1f), Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ClampHitInterval(5f), Is.EqualTo(5f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ClampHitInterval(99f), Is.EqualTo(20f).Within(1e-5f));
  }

  [Test]
  public void ComputeRelativeVelocityMagnitude_HandlesWithAndWithoutVehicle()
  {
    var colliderVel = new Vector3(3f, 4f, 0f);
    var vehicleVel = new Vector3(3f, 0f, 0f);

    Assert.That(
      VehicleRamAoeMath.ComputeRelativeVelocityMagnitude(colliderVel, vehicleVel, hasVehicle: false),
      Is.EqualTo(5f).Within(1e-5f));
    Assert.That(
      VehicleRamAoeMath.ComputeRelativeVelocityMagnitude(colliderVel, vehicleVel, hasVehicle: true),
      Is.EqualTo(4f).Within(1e-5f));
  }

  [Test]
  public void ComputeTotalDamage_AndSelfAreaDamageThreshold_DoNotDoubleCountPierce()
  {
    var breakdown = new RamDamageBreakdown
    {
      Blunt = 1f,
      Pierce = 2f,
      Slash = 0.5f,
      Chop = 0.5f,
      Pickaxe = 0.5f
    };

    // Regression: previously VehicleRamAoe double-counted m_pierce (total would have been 6.5 >= 5).
    Assert.That(VehicleRamAoeMath.ComputeTotalDamage(breakdown), Is.EqualTo(4.5f).Within(1e-5f));
    Assert.That(VehicleRamAoeMath.ShouldApplySelfVehicleAreaDamage(breakdown), Is.False);

    breakdown.Blunt = 1.5f;
    Assert.That(VehicleRamAoeMath.ShouldApplySelfVehicleAreaDamage(breakdown), Is.True);
  }

  [Test]
  public void ComputeDamageFromVelocity_RejectsNaNInfinityAndBelowMinimum()
  {
    var config = CreateBaseConfig();

    Assert.That(VehicleRamAoeMath.ComputeDamageFromVelocity(float.NaN, config, default).ShouldApplyDamage, Is.False);
    Assert.That(VehicleRamAoeMath.ComputeDamageFromVelocity(float.PositiveInfinity, config, default).ShouldApplyDamage, Is.False);
    Assert.That(VehicleRamAoeMath.ComputeDamageFromVelocity(0.49f, config, default).ShouldApplyDamage, Is.False);
  }

  [Test]
  public void ComputeDamageFromVelocity_ZeroVelocityWithZeroMinimum_PromotesToPointOne()
  {
    var config = CreateBaseConfig(RamVariantKind.Stake);
    config.MinimumVelocityToTriggerHit = 0f;

    var result = VehicleRamAoeMath.ComputeDamageFromVelocity(0f, config, default);

    Assert.That(result.ShouldApplyDamage, Is.True);
    Assert.That(result.AttackForce, Is.EqualTo(0.1f).Within(1e-5f));
    // multiplier = 0.05; Stake uses blunt (10), pickaxe (50), pierce (20) => total 80 * 0.05 = 4
    Assert.That(result.Damage.Blunt, Is.EqualTo(0.5f).Within(1e-5f));
    Assert.That(result.Damage.Pickaxe, Is.EqualTo(2.5f).Within(1e-5f));
    Assert.That(result.Damage.Pierce, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(result.Damage.Slash, Is.EqualTo(0f));
    Assert.That(result.Damage.Chop, Is.EqualTo(0f));
  }

  [Test]
  public void ComputeDamageFromVelocity_AppliesVariantDamageTypes_Tier3_AndSelfDamageWithoutCap()
  {
    var bladeConfig = CreateBaseConfig(RamVariantKind.Blade);
    bladeConfig.IsTier3 = true; // clamp(1 + 0.5 * 2, 1, 4) = 2x
    bladeConfig.HasMaxDamageCap = false;

    // vel = 4 => base mult = 2 => tier3 mult = 4
    var bladeResult = VehicleRamAoeMath.ComputeDamageFromVelocity(4f, bladeConfig, default);
    Assert.That(bladeResult.ShouldApplyDamage, Is.True);
    Assert.That(bladeResult.Damage.Blunt, Is.EqualTo(40f).Within(1e-4f));
    Assert.That(bladeResult.Damage.Pickaxe, Is.EqualTo(200f).Within(1e-4f));
    Assert.That(bladeResult.Damage.Slash, Is.EqualTo(120f).Within(1e-4f));
    Assert.That(bladeResult.Damage.Chop, Is.EqualTo(160f).Within(1e-4f));
    Assert.That(bladeResult.Damage.Pierce, Is.EqualTo(0f));
    // Regression: DamageSelfScalar was previously 0 when HasMaxDamageCap == false.
    Assert.That(bladeResult.DamageSelfScalar, Is.EqualTo(520f * 0.25f).Within(1e-4f));
    Assert.That(bladeResult.SelfDamage.Total, Is.EqualTo(520f * 0.25f).Within(1e-4f));
  }

  [Test]
  public void ComputeDamageFromVelocity_VehicleRam_PreservesPierceUnderMaxCap_AndZeroesDamageSelfScalar()
  {
    var vehicleConfig = CreateBaseConfig(RamVariantKind.LandVehicle);
    vehicleConfig.HasMaxDamageCap = true;
    vehicleConfig.MaxDamageCap = 75f;

    // vel = 4 => mult = 2 => raw sum = (10+20+30+40+50)*2 = 300 > 75
    var result = VehicleRamAoeMath.ComputeDamageFromVelocity(4f, vehicleConfig, default);

    Assert.That(result.ShouldApplyDamage, Is.True);
    // Regression: pierceDamageRatio was previously never initialized, zeroing pierce damage under cap.
    Assert.That(result.UpdatedRatios.Pierce, Is.EqualTo(40f / 300f).Within(1e-5f));
    Assert.That(result.Damage.Pierce, Is.EqualTo(75f * (40f / 300f)).Within(1e-4f));
    Assert.That(result.Damage.Total, Is.EqualTo(75f).Within(1e-4f));
    Assert.That(result.DamageSelfScalar, Is.EqualTo(0f));

    // Re-running with already-cached ratios reuses them cleanly
    var second = VehicleRamAoeMath.ComputeDamageFromVelocity(6f, vehicleConfig, result.UpdatedRatios);
    Assert.That(second.ShouldApplyDamage, Is.True);
    Assert.That(second.Damage.Total, Is.EqualTo(75f).Within(1e-4f));
  }

  [Test]
  public void ComputeDamageFromVelocity_ZeroMultiplierOrSubOneTotalDamage_ReturnsFalse()
  {
    var zeroMultConfig = CreateBaseConfig(RamVariantKind.Blade);
    zeroMultConfig.OverallMultiplier = 0f;

    var zeroResult = VehicleRamAoeMath.ComputeDamageFromVelocity(5f, zeroMultConfig, default);
    Assert.That(zeroResult.ShouldApplyDamage, Is.False);
    Assert.That(zeroResult.Damage.Total, Is.EqualTo(0f));

    var negativeCapConfig = CreateBaseConfig(RamVariantKind.Blade);
    negativeCapConfig.OverallMultiplier = 0f;
    negativeCapConfig.HasMaxDamageCap = true;
    negativeCapConfig.MaxDamageCap = -1f;
    var negativeCapResult = VehicleRamAoeMath.ComputeDamageFromVelocity(5f, negativeCapConfig, default);
    Assert.That(negativeCapResult.ShouldApplyDamage, Is.False);
  }

  [Test]
  public void ComputeDamageFromVelocity_CanDamageSelfFalse_ZeroesDamageSelfScalar()
  {
    var config = CreateBaseConfig(RamVariantKind.Blade);
    config.CanDamageSelf = false;

    var result = VehicleRamAoeMath.ComputeDamageFromVelocity(2f, config, default);
    Assert.That(result.ShouldApplyDamage, Is.True);
    Assert.That(result.DamageSelfScalar, Is.EqualTo(0f));
  }

  [Test]
  public void EvaluateReadiness_CoversAllGatesAndRebuildTimerExpiry()
  {
    var baseState = new RamReadinessState
    {
      CanDamage = true,
      IsReadyForCollisions = true,
      IsRebuildingCollisions = false,
      DisableUntilTime = 0f,
      CurrentFixedTime = 10f,
      IsVehicleRam = true,
      HasVehicle = true,
      IsVehicleCreative = false,
      CanHitWhileHauling = false,
      IsPlayerHaulingVehicle = false,
      HasOnboardController = true,
      IsOnboardReadyForCollisions = true,
      IsOnboardRebuildingCollisions = false
    };

    Assert.That(VehicleRamAoeMath.EvaluateReadiness(baseState, out var reb, out var dis), Is.True);
    Assert.That(reb, Is.False);
    Assert.That(dis, Is.EqualTo(0f));

    var noDamage = baseState;
    noDamage.CanDamage = false;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(noDamage, out _, out _), Is.False);

    var notReady = baseState;
    notReady.IsReadyForCollisions = false;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(notReady, out _, out _), Is.False);

    var rebuildingActive = baseState;
    rebuildingActive.IsRebuildingCollisions = true;
    rebuildingActive.DisableUntilTime = 12f;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(rebuildingActive, out reb, out dis), Is.False);
    Assert.That(reb, Is.True);
    Assert.That(dis, Is.EqualTo(12f));

    var rebuildingExpired = baseState;
    rebuildingExpired.IsRebuildingCollisions = true;
    rebuildingExpired.DisableUntilTime = 10f;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(rebuildingExpired, out reb, out dis), Is.True);
    Assert.That(reb, Is.False);
    Assert.That(dis, Is.EqualTo(0f));

    var creative = baseState;
    creative.IsVehicleCreative = true;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(creative, out _, out _), Is.False);

    var haulingBlocked = baseState;
    haulingBlocked.IsPlayerHaulingVehicle = true;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(haulingBlocked, out _, out _), Is.False);

    var onboardNotReady = baseState;
    onboardNotReady.IsOnboardReadyForCollisions = false;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(onboardNotReady, out _, out _), Is.False);

    var onboardRebuilding = baseState;
    onboardRebuilding.IsOnboardRebuildingCollisions = true;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(onboardRebuilding, out _, out _), Is.False);

    var nonVehicle = baseState;
    nonVehicle.IsVehicleRam = false;
    nonVehicle.HasVehicle = false;
    Assert.That(VehicleRamAoeMath.EvaluateReadiness(nonVehicle, out _, out _), Is.True);
  }

  [Test]
  public void ShipEffects_EvaluateFrame_CoversUninitializedDrySurfaceSubmergedAndFlying()
  {
    var uninitialized = VehicleShipEffectsCore.EvaluateFrame(new ShipEffectsInput { IsInitialized = false });
    Assert.That(uninitialized.ShouldUpdate, Is.False);

    var outOfWater = VehicleShipEffectsCore.EvaluateFrame(new ShipEffectsInput
    {
      IsInitialized = true,
      IsUnderWater = false
    });
    Assert.That(outOfWater.ShouldUpdate, Is.True);
    Assert.That(outOfWater.ShadowActive, Is.False);
    Assert.That(outOfWater.InWaterSoundsEnabled, Is.False);
    Assert.That(outOfWater.WakeEnabled, Is.False);

    var sailing = VehicleShipEffectsCore.EvaluateFrame(new ShipEffectsInput
    {
      IsInitialized = true,
      IsUnderWater = true,
      BodyVelocity = new Vector3(6f, 0f, 0f),
      MinimumWakeVelocity = 5f,
      HasMovementController = true,
      IsSubmerged = false,
      IsFlying = false,
      AverageWaterHeight = 30.5f,
      IsSailUp = true,
      SailBaseVolume = 0.8f,
      HasPlayersOnboard = true
    });
    Assert.That(sailing.ShouldUpdate, Is.True);
    Assert.That(sailing.ShadowActive, Is.True);
    Assert.That(sailing.InWaterSoundsEnabled, Is.True);
    Assert.That(sailing.SpeedWakeRootActive, Is.True);
    Assert.That(sailing.WakeEnabled, Is.True);
    Assert.That(sailing.ShouldUpdateWakePositionY, Is.True);
    Assert.That(sailing.WakePositionY, Is.EqualTo(30.5f).Within(1e-5f));
    Assert.That(sailing.SailTargetVolume, Is.EqualTo(0.8f).Within(1e-5f));
    Assert.That(sailing.SplashEffectsActive, Is.True);

    var submerged = VehicleShipEffectsCore.EvaluateFrame(new ShipEffectsInput
    {
      IsInitialized = true,
      IsUnderWater = true,
      BodyVelocity = new Vector3(10f, 0f, 0f),
      MinimumWakeVelocity = 5f,
      HasMovementController = true,
      IsSubmerged = true,
      IsFlying = false,
      IsSailUp = false,
      SailBaseVolume = 0.8f,
      HasPlayersOnboard = false
    });
    Assert.That(submerged.SpeedWakeRootActive, Is.False);
    Assert.That(submerged.WakeEnabled, Is.False);
    Assert.That(submerged.ShouldUpdateWakePositionY, Is.False);
    Assert.That(submerged.SailTargetVolume, Is.EqualTo(0f));
    Assert.That(submerged.SplashEffectsActive, Is.False);

    var flying = VehicleShipEffectsCore.EvaluateFrame(new ShipEffectsInput
    {
      IsInitialized = true,
      IsUnderWater = true,
      BodyVelocity = new Vector3(10f, 0f, 0f),
      MinimumWakeVelocity = 5f,
      HasMovementController = true,
      IsSubmerged = false,
      IsFlying = true
    });
    Assert.That(flying.SpeedWakeRootActive, Is.False);
    Assert.That(flying.WakeEnabled, Is.False);
  }

  [Test]
  public void ShipEffects_StepAudioFade_HandlesFadeInFadeOutStopIdleAndZeroDuration()
  {
    // Fade in from stopped
    var fadeIn = VehicleShipEffectsCore.StepAudioFade(0f, isPlaying: false, targetVolume: 1f, fadeDuration: 2f, deltaTime: 0.5f);
    Assert.That(fadeIn.ShouldPlay, Is.True);
    Assert.That(fadeIn.ShouldStop, Is.False);
    Assert.That(fadeIn.Volume, Is.EqualTo(0.25f).Within(1e-5f));

    // Already playing, fade in with zero duration snaps safely (regression for divide-by-zero)
    var instantIn = VehicleShipEffectsCore.StepAudioFade(0.2f, isPlaying: true, targetVolume: 0.9f, fadeDuration: 0f, deltaTime: 0.016f);
    Assert.That(instantIn.ShouldPlay, Is.False);
    Assert.That(instantIn.Volume, Is.EqualTo(0.9f).Within(1e-5f));

    // Stopped and target <= 0 is a no-op
    var idle = VehicleShipEffectsCore.StepAudioFade(0f, isPlaying: false, targetVolume: 0f, fadeDuration: 2f, deltaTime: 0.5f);
    Assert.That(idle.ShouldPlay, Is.False);
    Assert.That(idle.ShouldStop, Is.False);
    Assert.That(idle.Volume, Is.EqualTo(0f));

    // Playing and fading out mid-way
    var fadeOutMid = VehicleShipEffectsCore.StepAudioFade(0.5f, isPlaying: true, targetVolume: 0f, fadeDuration: 2f, deltaTime: 0.5f);
    Assert.That(fadeOutMid.ShouldStop, Is.False);
    Assert.That(fadeOutMid.Volume, Is.EqualTo(0.25f).Within(1e-5f));

    // Playing and fading out to zero triggers stop
    var fadeOutStop = VehicleShipEffectsCore.StepAudioFade(0.1f, isPlaying: true, targetVolume: 0f, fadeDuration: 2f, deltaTime: 0.5f);
    Assert.That(fadeOutStop.ShouldStop, Is.True);
    Assert.That(fadeOutStop.Volume, Is.EqualTo(0f));

    // Playing and zero fadeDuration stops immediately without NaN
    var instantOut = VehicleShipEffectsCore.StepAudioFade(0.5f, isPlaying: true, targetVolume: 0f, fadeDuration: 0f, deltaTime: 0f);
    Assert.That(instantOut.ShouldStop, Is.True);
    Assert.That(instantOut.Volume, Is.EqualTo(0f));
  }
}

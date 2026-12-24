using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests;

[TestFixture]
public class CannonAudioVolumeTests
{
  private float _now;

  [SetUp]
  public void SetUp()
  {
    _now = 10f;
    CannonAudioVolume.ResetDefaults();
    CannonAudioVolume.GetEffectsVolume = () => 1f;
    CannonAudioVolume.GetMasterVolume = () => 1f;
    CannonAudioVolume.GetTime = () => _now;
  }

  [TearDown]
  public void TearDown()
  {
    CannonAudioVolume.ResetDefaults();
  }

  [Test]
  public void GetEffectiveVolume_MultipliesBaseCannonEffectsAndMaster()
  {
    CannonAudioVolume.CannonVolume = 0.8f;
    CannonAudioVolume.GetEffectsVolume = () => 0.5f;
    CannonAudioVolume.GetMasterVolume = () => 0.5f;

    var result = CannonAudioVolume.GetEffectiveVolume(0.5f);

    Assert.That(result, Is.EqualTo(0.1f).Within(1e-5f));
  }

  [Test]
  public void GetEffectiveVolume_DefaultBaseVolume_UsesCannonTimesEffectsTimesMaster()
  {
    CannonAudioVolume.CannonVolume = 0.6f;
    CannonAudioVolume.GetEffectsVolume = () => 0.5f;
    CannonAudioVolume.GetMasterVolume = () => 0.5f;

    var result = CannonAudioVolume.GetEffectiveVolume();

    Assert.That(result, Is.EqualTo(0.15f).Within(1e-5f));
  }

  [Test]
  public void GetEffectiveVolume_TracksLiveChangesToEffectsAndMasterVolume()
  {
    var effects = 1f;
    var master = 1f;
    CannonAudioVolume.CannonVolume = 0.5f;
    CannonAudioVolume.GetEffectsVolume = () => effects;
    CannonAudioVolume.GetMasterVolume = () => master;

    Assert.That(CannonAudioVolume.GetEffectiveVolume(1f), Is.EqualTo(0.5f).Within(1e-5f));

    effects = 0.25f;
    Assert.That(CannonAudioVolume.GetEffectiveVolume(1f), Is.EqualTo(0.125f).Within(1e-5f));

    master = 0f;
    Assert.That(CannonAudioVolume.GetEffectiveVolume(1f), Is.EqualTo(0f).Within(1e-5f));
  }

  [TestCase(0f, 1f, 1f, 1f, 0f)]
  [TestCase(1f, 0f, 1f, 1f, 0f)]
  [TestCase(1f, 1f, 0f, 1f, 0f)]
  [TestCase(1f, 1f, 1f, 0f, 0f)]
  public void GetEffectiveVolume_ReturnsZero_WhenAnyFactorIsZero(
    float baseVol,
    float cannonVol,
    float effectsVol,
    float masterVol,
    float expected)
  {
    CannonAudioVolume.CannonVolume = cannonVol;
    CannonAudioVolume.GetEffectsVolume = () => effectsVol;
    CannonAudioVolume.GetMasterVolume = () => masterVol;

    Assert.That(CannonAudioVolume.GetEffectiveVolume(baseVol), Is.EqualTo(expected).Within(1e-5f));
  }

  [Test]
  public void GetEffectiveVolume_ClampsOutOfRangeAndNonFiniteValues()
  {
    CannonAudioVolume.CannonVolume = 2.5f;
    CannonAudioVolume.GetEffectsVolume = () => 1.5f;
    CannonAudioVolume.GetMasterVolume = () => 2f;

    Assert.That(CannonAudioVolume.GetEffectiveVolume(3f), Is.EqualTo(1f).Within(1e-5f));

    Assert.That(CannonAudioVolume.ClampVolume(-0.5f), Is.EqualTo(0f));
    Assert.That(CannonAudioVolume.ClampVolume(float.NaN), Is.EqualTo(0f));
    Assert.That(CannonAudioVolume.ClampVolume(float.PositiveInfinity), Is.EqualTo(0f));
    Assert.That(CannonAudioVolume.ClampVolume(float.NegativeInfinity), Is.EqualTo(0f));
  }

  [Test]
  public void GetEffectiveVolume_NullVolumeProviders_FallbackToOne()
  {
    CannonAudioVolume.CannonVolume = 0.5f;
    CannonAudioVolume.GetEffectsVolume = null!;
    CannonAudioVolume.GetMasterVolume = null!;

    Assert.That(CannonAudioVolume.GetEffectiveVolume(0.4f), Is.EqualTo(0.2f).Within(1e-5f));
  }

  [Test]
  public void ResetDefaults_RestoresCannonVolumeAndProviders()
  {
    CannonAudioVolume.CannonVolume = 0.2f;
    CannonAudioVolume.GetEffectsVolume = null!;
    CannonAudioVolume.GetMasterVolume = null!;
    CannonAudioVolume.GetTime = null!;

    CannonAudioVolume.ResetDefaults();

    Assert.That(CannonAudioVolume.CannonVolume, Is.EqualTo(1f));
    Assert.That(CannonAudioVolume.GetEffectsVolume, Is.Not.Null);
    Assert.That(CannonAudioVolume.GetMasterVolume, Is.Not.Null);
    Assert.That(CannonAudioVolume.GetTime, Is.Not.Null);
  }

  [Test]
  public void TryAcquirePlaySlot_ThrottlesSameFrameBurst()
  {
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var firstVol), Is.True);
    Assert.That(firstVol, Is.EqualTo(1f).Within(1e-5f));

    // Immediate second shot within min interval is dropped.
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var secondVol), Is.False);
    Assert.That(secondVol, Is.EqualTo(0f));
  }

  [Test]
  public void TryAcquirePlaySlot_CapsConcurrentVoicesAndAppliesEqualPowerAttenuation()
  {
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var v1), Is.True);
    Assert.That(v1, Is.EqualTo(1f).Within(1e-5f));

    _now += 0.05f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var v2), Is.True);
    Assert.That(v2, Is.EqualTo(1f / Mathf.Sqrt(2f)).Within(1e-5f));

    _now += 0.05f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var v3), Is.True);
    Assert.That(v3, Is.EqualTo(1f / Mathf.Sqrt(3f)).Within(1e-5f));

    _now += 0.05f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var v4), Is.True);
    Assert.That(v4, Is.EqualTo(0.5f).Within(1e-5f));

    // 5th concurrent shot is rejected until an earlier voice expires.
    _now += 0.05f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var v5), Is.False);
    Assert.That(v5, Is.EqualTo(0f));

    // Advance past the first voice's 0.8s window -> slot frees up.
    _now += 0.7f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var v6), Is.True);
    Assert.That(v6, Is.GreaterThan(0f));
  }

  [Test]
  public void TryAcquirePlaySlot_CategoriesAreIndependent()
  {
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out _), Is.True);
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Explosion, 1f, out var expVol), Is.True);
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Wind, 0.5f, out var windVol), Is.True);

    Assert.That(expVol, Is.EqualTo(1f).Within(1e-5f));
    Assert.That(windVol, Is.EqualTo(0.5f).Within(1e-5f));
  }

  [Test]
  public void TryAcquirePlaySlot_SilentVolumeReturnsFalseWithoutConsumingSlot()
  {
    CannonAudioVolume.CannonVolume = 0f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var silentVol), Is.False);
    Assert.That(silentVol, Is.EqualTo(0f));

    CannonAudioVolume.CannonVolume = 1f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot(CannonAudioCategory.Fire, 1f, out var activeVol), Is.True);
    Assert.That(activeVol, Is.EqualTo(1f).Within(1e-5f));
  }

  [Test]
  public void TryAcquirePlaySlot_UnknownCategoryFallsBackToEffectiveVolume()
  {
    CannonAudioVolume.CannonVolume = 0.5f;
    Assert.That(CannonAudioVolume.TryAcquirePlaySlot((CannonAudioCategory)99, 0.8f, out var vol), Is.True);
    Assert.That(vol, Is.EqualTo(0.4f).Within(1e-5f));
  }
}

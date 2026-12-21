using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using DirectWorld;
using MultiPeer;
using NUnit.Framework;

namespace ValheimVehicles.Tests.DirectWorld;

[TestFixture]
public class MultiPeerRuntimeRulesTests
{
  [Test]
  public void MultiPeerPlugin_DeclaresDirectWorldAsSoftDependency()
  {
    var dependencies = typeof(MultiPeerPlugin)
      .GetCustomAttributes(typeof(BepInDependency), false)
      .Cast<BepInDependency>()
      .ToArray();
    var directWorldDep = dependencies.FirstOrDefault(d => d.DependencyGUID == DirectWorldPlugin.BepInGuid);

    Assert.Multiple(() =>
    {
      Assert.That(MultiPeerPlugin.BepInGuid, Is.EqualTo("zolantris.MultiPeer"));
      Assert.That(MultiPeerPlugin.HarmonyGuid, Is.EqualTo(MultiPeerPlugin.BepInGuid));
      Assert.That(MultiPeerPlugin.Log, Is.Null);
      Assert.That(directWorldDep, Is.Not.Null);
      Assert.That(directWorldDep!.Flags, Is.EqualTo(BepInDependency.DependencyFlags.SoftDependency));
    });
  }

  [Test]
  public void NormalizeLocationIds_RemovesInvalidDuplicatesAndSorts()
  {
    var result = LocationIdCompatibility.Normalize(
      new[] { "Zulu", null, "Alpha", "Alpha", " " });

    Assert.That(result, Is.EqualTo(new[] { "Alpha", "Zulu" }));
  }

  [Test]
  public void TryGetPermission_DistinguishesCharactersSharingPlatformId()
  {
    var policies = new Dictionary<string, bool>
    {
      [MultiPeerAdminRules.Key("76561198038557038", "Zol")] = true,
      [MultiPeerAdminRules.Key("76561198038557038", "MP-A")] = false,
    };

    Assert.Multiple(() =>
    {
      Assert.That(
        MultiPeerAdminRules.TryGetPermission(
          policies,
          "76561198038557038",
          "Zol",
          out var zolAdmin),
        Is.True);
      Assert.That(zolAdmin, Is.True);
      Assert.That(
        MultiPeerAdminRules.TryGetPermission(
          policies,
          "76561198038557038",
          "mp-a",
          out var peerAdmin),
        Is.True);
      Assert.That(peerAdmin, Is.False);
    });
  }

  [Test]
  public void Defaults_AreSafeBeforePluginInitialization()
  {
    Assert.Multiple(() =>
    {
      Assert.That(MultiPeerConfig.Enabled, Is.False);
      Assert.That(MultiPeerConfig.FakePeer, Is.False);
      Assert.That(MultiPeerConfig.FakePeerId, Is.Zero);
      Assert.That(MultiPeerConfig.TimeoutSeconds, Is.EqualTo(90));
      Assert.That(MultiPeerConfig.IsAdmin, Is.False);
      Assert.That(MultiPeerConfig.ServerPeerPolicyEnabled, Is.False);
      Assert.That(MultiPeerConfig.TryGetServerPermission(null!, out var isAdmin), Is.False);
      Assert.That(isAdmin, Is.False);
      Assert.That(DirectWorldPlugin.Log, Is.Null);
      Assert.That(DirectWorldPlugin.HarmonyGuid, Is.EqualTo(DirectWorldPlugin.BepInGuid));
    });
  }

  [TestCase(false, false, false)]
  [TestCase(true, false, false)]
  [TestCase(false, true, false)]
  [TestCase(true, true, true)]
  public void UsesFakePeer_RequiresBothFlags(bool enabled, bool fakePeer, bool expected)
  {
    Assert.That(MultiPeerRuntimeRules.UsesFakePeer(enabled, fakePeer), Is.EqualTo(expected));
  }

  [Test]
  public void ValidateFakePeerId_RejectsZeroInFakeMode()
  {
    Assert.Throws<ArgumentException>(
      () => MultiPeerRuntimeRules.ValidateFakePeerId(true, true, 0));
  }

  [TestCase(false, true, 0)]
  [TestCase(true, false, 0)]
  [TestCase(true, true, -42)]
  [TestCase(true, true, 42)]
  public void ValidateFakePeerId_AllowsConfiguredValueWhenValid(
    bool enabled,
    bool fakePeer,
    long peerId)
  {
    Assert.That(
      MultiPeerRuntimeRules.ValidateFakePeerId(enabled, fakePeer, peerId),
      Is.EqualTo(peerId));
  }

  [TestCase(5)]
  [TestCase(90)]
  [TestCase(600)]
  public void ValidateTimeout_AcceptsSupportedRange(int timeout)
  {
    Assert.That(MultiPeerRuntimeRules.ValidateTimeout(timeout), Is.EqualTo(timeout));
  }

  [TestCase(4)]
  [TestCase(601)]
  public void ValidateTimeout_RejectsValuesOutsideSupportedRange(int timeout)
  {
    Assert.Throws<ArgumentOutOfRangeException>(
      () => MultiPeerRuntimeRules.ValidateTimeout(timeout));
  }

  [TestCase(null, true, true)]
  [TestCase("", false, false)]
  [TestCase("1", false, true)]
  [TestCase("TRUE", false, true)]
  [TestCase("yes", false, true)]
  [TestCase("0", true, false)]
  public void ParseBoolean_HandlesEnvironmentValues(
    string? raw,
    bool fallback,
    bool expected)
  {
    Assert.That(MultiPeerRuntimeRules.ParseBoolean(raw, fallback), Is.EqualTo(expected));
  }

  [TestCase(null, 12L, 12L)]
  [TestCase("42", 12L, 42L)]
  [TestCase("invalid", 12L, 12L)]
  public void ParseLong_HandlesEnvironmentValues(string? raw, long fallback, long expected)
  {
    Assert.That(MultiPeerRuntimeRules.ParseLong(raw, fallback), Is.EqualTo(expected));
  }

  [TestCase(null, 90, 90)]
  [TestCase("120", 90, 120)]
  [TestCase("invalid", 90, 90)]
  public void ParseInt_HandlesEnvironmentValues(string? raw, int fallback, int expected)
  {
    Assert.That(MultiPeerRuntimeRules.ParseInt(raw, fallback), Is.EqualTo(expected));
  }

  [Test]
  public void ComputeSessionId_RejectsZeroBasePeerId()
  {
    Assert.Throws<ArgumentException>(() => MultiPeerRuntimeRules.ComputeSessionId(0, 1));
  }

  [Test]
  public void ComputeSessionId_ReturnsBaseOnFirstConnect_AndDistinctNonZeroIdsOnReconnect()
  {
    const long basePeerId = 3829158803248055657L;
    var gen1 = MultiPeerRuntimeRules.ComputeSessionId(basePeerId, 1);
    var gen2 = MultiPeerRuntimeRules.ComputeSessionId(basePeerId, 2);
    var gen3 = MultiPeerRuntimeRules.ComputeSessionId(basePeerId, 3);

    Assert.Multiple(() =>
    {
      Assert.That(gen1, Is.EqualTo(basePeerId));
      Assert.That(gen2, Is.Not.Zero);
      Assert.That(gen3, Is.Not.Zero);
      Assert.That(gen2, Is.Not.EqualTo(gen1));
      Assert.That(gen3, Is.Not.EqualTo(gen1));
      Assert.That(gen3, Is.Not.EqualTo(gen2));
      Assert.That(MultiPeerRuntimeRules.ComputeSessionId(basePeerId, 2), Is.EqualTo(gen2));
    });
  }
}

using NUnit.Framework;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.SharedScripts.Logistics;

namespace ValheimVehicles.Tests.Logistics;

[TestFixture]
public class LogisticsCrateComponentAndManagerTests
{
  [Test]
  public void TryGetRoleFromHash_ResolvesAllFourLogisticsCrateRoles()
  {
    Assert.That(
      LogisticsManager.TryGetRoleFromHash(LogisticsManager.SupplyHash, out var supplyRole),
      Is.True);
    Assert.That(supplyRole, Is.EqualTo(LogisticsCrateRole.Supply));

    Assert.That(
      LogisticsManager.TryGetRoleFromHash(LogisticsManager.DemandHash, out var demandRole),
      Is.True);
    Assert.That(demandRole, Is.EqualTo(LogisticsCrateRole.Demand));

    Assert.That(
      LogisticsManager.TryGetRoleFromHash(LogisticsManager.BufferHash, out var bufferRole),
      Is.True);
    Assert.That(bufferRole, Is.EqualTo(LogisticsCrateRole.Buffer));

    Assert.That(
      LogisticsManager.TryGetRoleFromHash(LogisticsManager.CollectorHash, out var collectorRole),
      Is.True);
    Assert.That(collectorRole, Is.EqualTo(LogisticsCrateRole.Collector));

    Assert.That(
      LogisticsManager.TryGetRoleFromHash(123456789, out var unknownRole),
      Is.False);
    Assert.That(unknownRole, Is.EqualTo(LogisticsCrateRole.Supply));
  }

  [Test]
  public void FormatStatusLabel_CoversAllStatesAndRoles()
  {
    var defaults = new LogisticsGlobalDefaults();
    var enabledSettings = new LogisticsCrateSettings { Enabled = true };
    var disabledSettings = new LogisticsCrateSettings { Enabled = false };
    var dockedSettings = new LogisticsCrateSettings { Enabled = true, RequireDockedAtStation = true };
    var noLoop = default(LogisticsLoopStatus);
    var loop = new LogisticsLoopStatus(true, "Loop", "Wood", 4);

    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, disabledSettings, defaults, noLoop, false, false, false, false),
      Does.Contain("Disabled"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, enabledSettings, defaults, loop, false, false, false, false),
      Does.Contain("LOOP DETECTED"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, enabledSettings, defaults, noLoop, true, false, false, false),
      Does.Contain("No Eitr Power"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, enabledSettings, defaults, noLoop, false, true, false, false),
      Does.Contain("Paused (Chest Open)"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, dockedSettings, defaults, noLoop, false, false, false, false),
      Does.Contain("Docked-Only"));

    // Demand with no rules -> prompts to configure
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Demand, enabledSettings, defaults, noLoop, false, false, true, false),
      Does.Contain("No Demand Rules"));

    // Demand with rules
    var demandWithRules = new LogisticsCrateSettings { Enabled = true };
    demandWithRules.ItemRules.Add(new LogisticsItemRule("Wood", 50));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Demand, demandWithRules, defaults, noLoop, false, false, true, false),
      Does.Contain("Demanding (Supply Connected)"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Demand, demandWithRules, defaults, noLoop, false, false, false, false),
      Does.Contain("Idle (No Supply in Range)"));

    // Supply
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, enabledSettings, defaults, noLoop, false, false, false, true),
      Does.Contain("Supplying (Demand Connected)"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Supply, enabledSettings, defaults, noLoop, false, false, false, false),
      Does.Contain("Idle (No Demand in Range)"));

    // Buffer
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Buffer, enabledSettings, defaults, noLoop, false, false, true, true),
      Does.Contain("Supply & Demand Connected"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Buffer, enabledSettings, defaults, noLoop, false, false, true, false),
      Does.Contain("Receiving (Supply Connected)"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Buffer, enabledSettings, defaults, noLoop, false, false, false, true),
      Does.Contain("Supplying (Demand Connected)"));
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Buffer, enabledSettings, defaults, noLoop, false, false, false, false),
      Does.Contain("Idle (No Links in Range)"));

    // Collector / fallback
    Assert.That(
      LogisticsCrateComponent.FormatStatusLabel(LogisticsCrateRole.Collector, enabledSettings, defaults, noLoop, false, false, false, false),
      Does.Contain("Active"));
  }

  [Test]
  public void LogisticsUIEvents_NullCrateDoesNotInvoke()
  {
    LogisticsCrateComponent? received = null;
    void Handler(LogisticsCrateComponent crate) => received = crate;

    LogisticsUIEvents.OpenCrateRequested += Handler;
    try
    {
      LogisticsUIEvents.RequestOpenCrate(null!);
      Assert.That(received, Is.Null);
    }
    finally
    {
      LogisticsUIEvents.OpenCrateRequested -= Handler;
    }
  }

  [Test]
  public void TryResolveInventoryPackageBytes_PrefersNativeByteArrayAndFallsBackToLegacyBase64()
  {
    var nativeBytes = new byte[] { 1, 2, 3, 4 };
    var legacyBase64 = System.Convert.ToBase64String(new byte[] { 9, 8, 7 });

    // Native byte[] preferred over legacy Base64
    Assert.That(
      LogisticsZdoInventoryHelper.TryResolveInventoryPackageBytes(nativeBytes, legacyBase64, out var resolved),
      Is.True);
    Assert.That(resolved, Is.EqualTo(nativeBytes));

    // Falls back to legacy Base64 when byte[] is null or empty
    Assert.That(
      LogisticsZdoInventoryHelper.TryResolveInventoryPackageBytes(null, legacyBase64, out var fromNull),
      Is.True);
    Assert.That(fromNull, Is.EqualTo(new byte[] { 9, 8, 7 }));

    Assert.That(
      LogisticsZdoInventoryHelper.TryResolveInventoryPackageBytes(System.Array.Empty<byte>(), $"  {legacyBase64}  ", out var fromEmpty),
      Is.True);
    Assert.That(fromEmpty, Is.EqualTo(new byte[] { 9, 8, 7 }));

    // Invalid Base64 returns false
    Assert.That(
      LogisticsZdoInventoryHelper.TryResolveInventoryPackageBytes(null, "!!!not-valid-base64!!!", out var invalid),
      Is.False);
    Assert.That(invalid, Is.Empty);

    // Empty / whitespace returns false
    Assert.That(
      LogisticsZdoInventoryHelper.TryResolveInventoryPackageBytes(null, "   ", out var empty),
      Is.False);
    Assert.That(empty, Is.Empty);

    // Empty decoded Base64 returns false
    Assert.That(
      LogisticsZdoInventoryHelper.TryResolveInventoryPackageBytes(null, System.Convert.ToBase64String(System.Array.Empty<byte>()), out var emptyDecoded),
      Is.False);
    Assert.That(emptyDecoded, Is.Empty);
  }
}

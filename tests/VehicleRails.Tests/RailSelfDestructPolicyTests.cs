using NUnit.Framework;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
public class RailSelfDestructPolicyTests
{
  [Test]
  public void Evaluate_NonRailVehicle_ReturnsNotARailVehicle()
  {
    var result = RailSelfDestructPolicy.Evaluate(isRailVehicle: false, pieceCount: 0, isAdmin: true);
    Assert.That(result, Is.EqualTo(RailSelfDestructCheckResult.NotARailVehicle));
  }

  [Test]
  public void Evaluate_RailVehicleAtOrBelowThreshold_AllowedForNonAdmin()
  {
    Assert.That(
      RailSelfDestructPolicy.Evaluate(isRailVehicle: true, pieceCount: 0, isAdmin: false, maxPlayerPieces: 5),
      Is.EqualTo(RailSelfDestructCheckResult.Allowed));

    Assert.That(
      RailSelfDestructPolicy.Evaluate(isRailVehicle: true, pieceCount: 5, isAdmin: false, maxPlayerPieces: 5),
      Is.EqualTo(RailSelfDestructCheckResult.Allowed));
  }

  [Test]
  public void Evaluate_RailVehicleAboveThreshold_RequiresAdmin()
  {
    Assert.That(
      RailSelfDestructPolicy.Evaluate(isRailVehicle: true, pieceCount: 6, isAdmin: false, maxPlayerPieces: 5),
      Is.EqualTo(RailSelfDestructCheckResult.AdminRequiredForManyPieces));

    Assert.That(
      RailSelfDestructPolicy.Evaluate(isRailVehicle: true, pieceCount: 6, isAdmin: true, maxPlayerPieces: 5),
      Is.EqualTo(RailSelfDestructCheckResult.Allowed));
  }

  [Test]
  public void CanZeroPieceShiftDelete_OnlyTrueForRailVehicleWithZeroPieces()
  {
    Assert.That(RailSelfDestructPolicy.CanZeroPieceShiftDelete(true, 0), Is.True);
    Assert.That(RailSelfDestructPolicy.CanZeroPieceShiftDelete(true, -1), Is.True);
    Assert.That(RailSelfDestructPolicy.CanZeroPieceShiftDelete(true, 1), Is.False);
    Assert.That(RailSelfDestructPolicy.CanZeroPieceShiftDelete(false, 0), Is.False);
  }

  [Test]
  public void ShouldShowManyPiecesWarning_TrueOnlyAboveThreshold()
  {
    Assert.That(RailSelfDestructPolicy.ShouldShowManyPiecesWarning(5, 5), Is.False);
    Assert.That(RailSelfDestructPolicy.ShouldShowManyPiecesWarning(6, 5), Is.True);
  }

  [Test]
  public void FormatWarningMessage_IncludesPieceCountAndConfirmationInstruction()
  {
    var msg = RailSelfDestructPolicy.FormatWarningMessage(42);
    Assert.That(msg, Does.Contain("42"));
    Assert.That(msg, Does.Contain("WARNING"));
  }
}

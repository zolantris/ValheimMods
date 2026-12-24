using NUnit.Framework;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;
using ValheimVehicles.SharedScripts.UI;

namespace ValheimVehicles.Tests;

[TestFixture]
public class EnumDisplayTests
{
  [Test]
  public void GetSwivelModeNames_ReturnsExpectedOrderedNames()
  {
    var names = EnumDisplay.GetSwivelModeNames();

    var expected = new[]
    {
      SwivelUIPanelStrings.SwivelMode_None,
      SwivelUIPanelStrings.SwivelMode_Rotate,
      SwivelUIPanelStrings.SwivelMode_Move,
      SwivelUIPanelStrings.SwivelMode_TargetWind,
      SwivelUIPanelStrings.SwivelMode_RotateAndMove,
#if DEBUG
      SwivelUIPanelStrings.SwivelMode_TargetEnemy
#endif
    };

    Assert.That(names, Is.EqualTo(expected));
  }

  [Test]
  public void GetMotionStateNames_ReturnsExpectedOrderedNames()
  {
    var names = EnumDisplay.GetMotionStateNames();

    var expected = new[]
    {
      ModTranslations.Mechanism_Swivel_MotionState_AtStart ?? "At Start",
      ModTranslations.Mechanism_Swivel_MotionState_ToStart ?? "To Start",
      ModTranslations.Mechanism_Swivel_MotionState_AtTarget ?? "At Target",
      ModTranslations.Mechanism_Swivel_MotionState_ToTarget ?? "To Target"
    };

    Assert.That(names, Is.EqualTo(expected));
  }

  [Test]
  public void GetSwivelModeReverseLookup_MapsAllNamesCaseInsensitively()
  {
    var names = EnumDisplay.GetSwivelModeNames();
    var lookup = EnumDisplay.GetSwivelModeReverseLookup();

    Assert.That(lookup.Count, Is.EqualTo(names.Length));

    for (var i = 0; i < names.Length; i++)
    {
      var expectedMode = (SwivelMode)i;
      Assert.That(lookup.TryGetValue(names[i], out var actualMode), Is.True, $"Missing key '{names[i]}'");
      Assert.That(actualMode, Is.EqualTo(expectedMode));

      Assert.That(lookup.TryGetValue(names[i].ToUpperInvariant(), out var upperMode), Is.True);
      Assert.That(upperMode, Is.EqualTo(expectedMode));

      Assert.That(lookup.TryGetValue(names[i].ToLowerInvariant(), out var lowerMode), Is.True);
      Assert.That(lowerMode, Is.EqualTo(expectedMode));
    }
  }

  [Test]
  public void GetMotionStateReverseLookup_MapsAllNamesCaseInsensitively()
  {
    var names = EnumDisplay.GetMotionStateNames();
    var lookup = EnumDisplay.GetMotionStateReverseLookup();

    Assert.That(lookup.Count, Is.EqualTo(names.Length));

    for (var i = 0; i < names.Length; i++)
    {
      var expectedState = (MotionState)i;
      Assert.That(lookup.TryGetValue(names[i], out var actualState), Is.True, $"Missing key '{names[i]}'");
      Assert.That(actualState, Is.EqualTo(expectedState));

      Assert.That(lookup.TryGetValue(names[i].ToUpperInvariant(), out var upperState), Is.True);
      Assert.That(upperState, Is.EqualTo(expectedState));

      Assert.That(lookup.TryGetValue(names[i].ToLowerInvariant(), out var lowerState), Is.True);
      Assert.That(lowerState, Is.EqualTo(expectedState));
    }
  }
}

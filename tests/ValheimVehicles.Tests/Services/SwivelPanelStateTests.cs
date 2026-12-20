using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.UI;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class SwivelPanelStateTests
{
  [Test]
  public void Open_ResetsTabAndUnsavedState()
  {
    var state = new SwivelPanelState();
    state.MarkConnectionEdited();
    state.MarkConfigEdited();

    state.Open(SwivelPanelTab.Config);

    Assert.Multiple(() =>
    {
      Assert.That(state.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));
      Assert.That(state.HasUnsavedConnectionChanges, Is.False);
      Assert.That(state.HasUnsavedConfigChanges, Is.False);
    });
  }

  [Test]
  public void SelectingTabs_PreservesIndependentDirtyState()
  {
    var state = new SwivelPanelState();

    state.MarkConnectionEdited();
    state.SelectTab(SwivelPanelTab.Config);
    state.MarkConfigEdited();
    state.MarkConnectionSaved();

    Assert.Multiple(() =>
    {
      Assert.That(state.ActiveTab, Is.EqualTo(SwivelPanelTab.Config));
      Assert.That(state.HasUnsavedConnectionChanges, Is.False);
      Assert.That(state.HasUnsavedConfigChanges, Is.True);
      state.MarkConfigSaved();
      Assert.That(state.HasUnsavedConfigChanges, Is.False);
    });
  }

  [TestCase(false, 0, false, SwivelConfigUnavailableReason.NoMechanismContext)]
  [TestCase(true, 0, false, SwivelConfigUnavailableReason.NoSwivelSelected)]
  [TestCase(true, 42, false, SwivelConfigUnavailableReason.SwivelUnavailable)]
  [TestCase(false, 42, false, SwivelConfigUnavailableReason.SwivelUnavailable)]
  [TestCase(true, 42, true, SwivelConfigUnavailableReason.None)]
  [TestCase(false, 0, true, SwivelConfigUnavailableReason.None)]
  public void GetConfigUnavailableReason_ExplainsConnectionState(
    bool hasMechanismContext,
    int selectedSwivelId,
    bool hasResolvedSwivel,
    SwivelConfigUnavailableReason expected)
  {
    Assert.That(
      SwivelPanelState.GetConfigUnavailableReason(hasMechanismContext, selectedSwivelId, hasResolvedSwivel),
      Is.EqualTo(expected));
  }

  [TestCase(0, 1f)]
  [TestCase(1, 2f)]
  [TestCase(2, 3f)]
  [TestCase(10, 3f)]
  public void AxisValue_ReadsAndUpdatesTheSelectedComponent(int axis, float expected)
  {
    var value = new Vector3(1f, 2f, 3f);

    Assert.That(SwivelPanelState.GetAxisValue(value, axis), Is.EqualTo(expected));
    Assert.That(SwivelPanelState.GetAxisValue(
      SwivelPanelState.SetAxisValue(value, axis, 9f), axis),
      Is.EqualTo(9f));
  }
}

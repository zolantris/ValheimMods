namespace ValheimVehicles.SharedScripts.UI
{
  public static class PanelInputBlockPolicy
  {
    public static bool ShouldBlockInput(bool hasOpenPanel, bool blockGameInputWhenPanelsOpen)
    {
      return hasOpenPanel && blockGameInputWhenPanelsOpen;
    }

    public static bool ShouldBlockInput(
      bool hasOpenPanel,
      bool blockGameInputWhenPanelsOpen,
      bool isControllerActive,
      bool blockGameInputForController)
    {
      return hasOpenPanel &&
        (blockGameInputWhenPanelsOpen || isControllerActive && blockGameInputForController);
    }

    public static bool ShouldAllowBlockInputRequest(
      bool requestedState,
      bool blockGameInputWhenPanelsOpen,
      bool isControllerActive,
      bool blockGameInputForController)
    {
      if (!requestedState)
      {
        return true;
      }

      return ShouldBlockInput(
        hasOpenPanel: true,
        blockGameInputWhenPanelsOpen: blockGameInputWhenPanelsOpen,
        isControllerActive: isControllerActive,
        blockGameInputForController: blockGameInputForController);
    }
  }
}
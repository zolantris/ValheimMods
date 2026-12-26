using PowerSystem.Enums;
using PowerSystem.SharedScripts;
namespace PowerSystem.Integrations;

public class PowerConduitDrainPlate : PowerConduitPlateComponent
{
  protected override void Awake()
  {
    base.Awake();
    // required for some reason due to serialization not respecting other approaches.
    mode = PowerConduitMode.Drain;
  }
}
using ValheimVehicles.UI;
using Zolantris.ModUtils.Interfaces;

namespace SwivelMechanisms.Services;

/// <summary>
/// Engine-agnostic <see cref="ISwivelService"/> implementation registered by <see cref="SwivelMechanismsPlugin"/>.
/// </summary>
public sealed class SwivelService : ISwivelService
{
  public static SwivelService Instance { get; } = new();

  public bool IsSwivelModuleActive => true;

  public bool IsSwivelPanelOpen =>
    SwivelUIPanelComponentIntegration.Instance != null &&
    SwivelUIPanelComponentIntegration.Instance.IsOpen;
}

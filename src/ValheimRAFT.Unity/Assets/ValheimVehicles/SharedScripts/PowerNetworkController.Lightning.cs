// PowerNetworkController.Lightning
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Diagnostics.CodeAnalysis;

namespace ValheimVehicles.SharedScripts.PowerSystem
{
  public partial class PowerNetworkController
  {
    /// <summary>
    /// Legacy lightning burst logic has been removed; power pylon transfer arcs
    /// are now rendered via <c>EitrTransferBeam</c> in <c>PowerTransferVisualPool</c>.
    /// </summary>
    [ExcludeFromCodeCoverage]
    protected virtual void Update()
    {
    }
  }
}
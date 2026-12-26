// PowerNetworkController.Lightning
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle


namespace PowerSystem.SharedScripts
{
  public partial class PowerNetworkController
  {
    /// <summary>
    /// Legacy lightning burst logic has been removed; power pylon transfer arcs
    /// are now rendered via <c>EitrTransferBeam</c> in <c>PowerTransferVisualPool</c>.
    /// </summary>
    protected virtual void Update()
    {
    }
  }
}
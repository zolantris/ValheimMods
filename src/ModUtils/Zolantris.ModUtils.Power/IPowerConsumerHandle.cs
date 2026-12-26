// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Opaque cross-mod handle for a power consumer node so vehicle/swivel consumers
  /// do not depend on concrete <c>PowerConsumerData</c> types.
  /// </summary>
  public interface IPowerConsumerHandle
  {
    bool IsDemanding { get; }
    bool IsPowerDenied { get; }
    string NetworkId { get; }
    void SetDemandState(bool demanding);
    void SetPowerIntensity(int intensityLevel);
    void Load();
    void Save();
  }
}

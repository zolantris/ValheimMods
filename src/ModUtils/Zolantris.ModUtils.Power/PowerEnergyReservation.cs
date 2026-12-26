// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Opaque token representing reserved Eitr/power energy that can be refunded if an
  /// asynchronous operation (such as a logistics transfer) is cancelled or times out.
  /// </summary>
  public sealed class PowerEnergyReservation
  {
    private readonly Action? _refundAction;

    public string NetworkId { get; }
    public float RequestedAmount { get; }
    public float ReservedAmount { get; }
    public bool IsFreeEnergy { get; }
    public bool IsRefunded { get; private set; }

    public PowerEnergyReservation(
      string networkId,
      float requestedAmount,
      float reservedAmount,
      bool isFreeEnergy,
      Action? refundAction = null)
    {
      NetworkId = networkId ?? string.Empty;
      RequestedAmount = requestedAmount;
      ReservedAmount = reservedAmount;
      IsFreeEnergy = isFreeEnergy;
      _refundAction = refundAction;
    }

    public static PowerEnergyReservation CreateFreeEnergy(string networkId, float requestedAmount)
    {
      var clamped = float.IsNaN(requestedAmount) || float.IsInfinity(requestedAmount) || requestedAmount < 0f
        ? 0f
        : requestedAmount;
      return new PowerEnergyReservation(networkId, clamped, clamped, true);
    }

    /// <summary>
    /// Marks this reservation as refunded and executes its refund callback once.
    /// Returns true if the refund was applied, or false if already refunded.
    /// </summary>
    public bool Refund()
    {
      if (IsRefunded) return false;
      IsRefunded = true;
      _refundAction?.Invoke();
      return true;
    }
  }
}

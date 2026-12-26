namespace ValheimVehicles.Services;

/// <summary>
/// Requires gameplay to stay "ready" for a short, continuous window before a popup may show,
/// so nothing opens during the loading screen, teleports, or the load-in fade.
/// </summary>
public sealed class ModMessageReadinessGate
{
  public const float DefaultSettleSeconds = 3f;

  private float? _readySince;

  public bool Update(bool isReady, float nowSeconds, float settleSeconds = DefaultSettleSeconds)
  {
    if (!isReady)
    {
      _readySince = null;
      return false;
    }

    _readySince ??= nowSeconds;
    return nowSeconds - _readySince.Value >= settleSeconds;
  }
}

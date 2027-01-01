// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Canonical prefab names owned by the standalone PowerSystem package.
  /// Preserves the <c>ValheimVehicles_</c> prefix for 100% v6 save compatibility.
  /// </summary>
  public static class PowerPrefabNames
  {
    public const string Mechanism_Power_Pylon = "ValheimVehicles_Power_Pylon";
    public const string Mechanism_Power_Source_Coal = "ValheimVehicles_Power_Source_Coal";
    public const string Mechanism_Power_Source_Eitr = "ValheimVehicles_Power_Source_Eitr";
    public const string Mechanism_Power_Conduit_Charge_Plate = "ValheimVehicles_Power_Conduit_Charge_Plate";
    public const string Mechanism_Power_Conduit_Drain_Plate = "ValheimVehicles_Power_Conduit_Drain_Plate";
    public const string Mechanism_Power_Storage_Eitr = "ValheimVehicles_Power_Storage_Eitr";
    public const string Mechanism_Power_Shield_Generator = "ValheimVehicles_Power_Shield_Generator";
    public const string Mechanism_Power_Shield_Emitter_Dome = "ValheimVehicles_Power_Shield_Emitter_Dome";
    public const string Mechanism_Power_Shield_Emitter_4x4 = "ValheimVehicles_Power_Shield_Emitter_4x4";
    public const string Mechanism_Power_Shield_Emitter_8x8 = "ValheimVehicles_Power_Shield_Emitter_8x8";
    public const string Mechanism_Power_Shield_Emitter_Custom = "ValheimVehicles_Power_Shield_Emitter_Custom";
    public const string Item_Power_Shield_Remote = "ValheimVehicles_Power_Shield_Remote";

    public static readonly string[] AllCorePowerPrefabs =
    {
      Mechanism_Power_Pylon,
      Mechanism_Power_Source_Coal,
      Mechanism_Power_Source_Eitr,
      Mechanism_Power_Conduit_Charge_Plate,
      Mechanism_Power_Conduit_Drain_Plate,
      Mechanism_Power_Storage_Eitr
    };

    public static readonly string[] AllShieldPrefabs =
    {
      Mechanism_Power_Shield_Generator,
      Mechanism_Power_Shield_Emitter_Dome,
      Mechanism_Power_Shield_Emitter_4x4,
      Mechanism_Power_Shield_Emitter_8x8,
      Mechanism_Power_Shield_Emitter_Custom,
      Item_Power_Shield_Remote
    };

    /// <summary>
    /// Deterministic hash matching Valheim's <c>StringExtensionMethods.GetStableHashCode</c>
    /// so shared and standalone PowerSystem code compute identical prefab hashes without referencing Valheim assemblies.
    /// </summary>
    public static int GetStableHashCode(string? str)
    {
      if (string.IsNullOrEmpty(str)) return 0;
      var num1 = 5381;
      var num2 = num1;
      for (var i = 0; i < str!.Length && str[i] != '\0'; i += 2)
      {
        num1 = ((num1 << 5) + num1) ^ str[i];
        if (i == str.Length - 1 || str[i + 1] == '\0') break;
        num2 = ((num2 << 5) + num2) ^ str[i + 1];
      }
      return num1 + num2 * 1566083941;
    }
  }
}

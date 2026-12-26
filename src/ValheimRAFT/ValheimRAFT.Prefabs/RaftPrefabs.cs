// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.ValheimVehicles.Prefabs.ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;

namespace ValheimRAFT.Prefabs
{
  /// <summary>
  /// Registers all ValheimRAFT lite water-vehicle prefabs (sails, masts, rudders, hulls,
  /// anchors, boarding ramps) behind <see cref="IPrefabModule"/>.
  /// </summary>
  public sealed class RaftPrefabs : IPrefabModule
  {
    public const string Id = "ValheimRAFT";
    public string ModuleId => Id;
    public string ModGuid => ValheimRaftPlugin.ModGuid;
    public int LoadOrder => 101;

    public static RaftPrefabs Instance { get; } = new RaftPrefabs();

    public void RegisterPrefabs()
    {
      var bundle = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-raft");
      if (bundle == null)
      {
        bundle = LoadValheimVehicleAssets._bundle;
      }

      if (bundle != null)
      {
        LoadValheimRaftAssets.Instance.Init(bundle);
      }

      ShipRudderPrefabs.Register();
      ShipHullPrefabRegistry.Register();
      CustomVehicleMastRegistry.Register();
      SailPrefabs.Register();
      AnchorPrefabs.Register();
      RampPrefabRegistry.Register();
    }
  }
}

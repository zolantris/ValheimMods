using UnityEngine;

namespace ValheimVehicles.Prefabs;

public class LoadValheimRaftAssets : ILoadAssets
{
  public static readonly LoadValheimRaftAssets Instance = new();

  public static GameObject boardingRampAsset = null!;
  public static GameObject ropeLadder = null!;
  public static GameObject dirtFloor = null!;
  public static Material sailMat = null!;
  public static Texture sailTextureNormal = null!;
  public static Texture sailTexture = null!;
  public static Texture? patternChecker;
  public static Texture? patternDot;
  public static Texture? patternDot2;
  public static Texture? patternStripe;
  public static Texture? logoPirateSkull;
  public static Texture? logoStag;
  public static GameObject editPanel = null!;
  public static GameObject editTexturePanel = null!;

  public static GameObject? anchor_rope;

  private static T? LoadWithFallback<T>(AssetBundle primary, AssetBundle fallback, string assetName)
    where T : Object
  {
    var asset = primary.LoadAsset<T>(assetName);
    if (asset != null)
    {
      return asset;
    }

    return fallback.LoadAsset<T>(assetName);
  }

  public void Init(AssetBundle assetBundle)
  {
    if (assetBundle == null)
    {
      return;
    }

    var resolvedCore = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-core");
    var coreBundle = resolvedCore != null ? resolvedCore : assetBundle;

    var resolvedTools = AssetBundleRegistry.ResolveBundleOrFallback("valheim-vehicles-tools");
    var toolsBundle = resolvedTools != null ? resolvedTools : assetBundle;

    editPanel = assetBundle.LoadAsset<GameObject>("edit_sail_panel");
    editTexturePanel = assetBundle.LoadAsset<GameObject>("edit_texture_panel");
    sailTextureNormal = assetBundle.LoadAsset<Texture>("sail_normal.png");
    sailTexture = assetBundle.LoadAsset<Texture>("sail.png");
    patternChecker = assetBundle.LoadAsset<Texture>("pattern_checker.png");
    patternDot = assetBundle.LoadAsset<Texture>("pattern_dot.png");
    patternDot2 = assetBundle.LoadAsset<Texture>("pattern_dot2.png");
    patternStripe = assetBundle.LoadAsset<Texture>("pattern_stripe.png");
    logoPirateSkull = LoadWithFallback<Texture>(coreBundle, assetBundle, "pirate_skull_uncompressed.png");
    logoStag = LoadWithFallback<Texture>(coreBundle, assetBundle, "stag.png");
    anchor_rope = LoadWithFallback<GameObject>(toolsBundle, assetBundle, "anchor_rope.prefab");
    boardingRampAsset = LoadWithFallback<GameObject>(toolsBundle, assetBundle, "boarding_ramp.prefab")!;
    ropeLadder = LoadWithFallback<GameObject>(toolsBundle, assetBundle, "rope_ladder.prefab")!;
    sailMat = assetBundle.LoadAsset<Material>("SailMat.mat");
    dirtFloor = LoadWithFallback<GameObject>(coreBundle, assetBundle, "dirt_floor.prefab")!;
  }
}
using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace ValheimVehicles.Prefabs;

[ExcludeFromCodeCoverage]
public class LoadValheimRaftAssets : ILoadAssets
{
  public static readonly LoadValheimRaftAssets Instance = new();

  public static GameObject boardingRampAsset;
  public static GameObject ropeLadder;
  public static GameObject dirtFloor;
  public static Material sailMat;
  public static Texture sailTextureNormal;
  public static Texture sailTexture;
  public static Texture? patternChecker;
  public static Texture? patternDot;
  public static Texture? patternDot2;
  public static Texture? patternStripe;
  public static Texture? logoPirateSkull;
  public static Texture? logoStag;
  public static GameObject editPanel;
  public static GameObject editTexturePanel;

  public static GameObject? anchor_rope;

  public void Init(AssetBundle assetBundle)
  {
    editPanel = assetBundle.LoadAsset<GameObject>("edit_sail_panel");
    editTexturePanel = assetBundle.LoadAsset<GameObject>("edit_texture_panel");
    sailTextureNormal = assetBundle.LoadAsset<Texture>("sail_normal.png");
    sailTexture = assetBundle.LoadAsset<Texture>("sail.png");
    patternChecker = assetBundle.LoadAsset<Texture>("pattern_checker.png");
    patternDot = assetBundle.LoadAsset<Texture>("pattern_dot.png");
    patternDot2 = assetBundle.LoadAsset<Texture>("pattern_dot2.png");
    patternStripe = assetBundle.LoadAsset<Texture>("pattern_stripe.png");
    logoPirateSkull = assetBundle.LoadAsset<Texture>("pirate_skull_uncompressed.png");
    logoStag = assetBundle.LoadAsset<Texture>("stag.png");
    anchor_rope =
      assetBundle.LoadAsset<GameObject>("anchor_rope.prefab");
    boardingRampAsset =
      assetBundle.LoadAsset<GameObject>("boarding_ramp.prefab");
    ropeLadder =
      assetBundle.LoadAsset<GameObject>("rope_ladder.prefab");
    sailMat = assetBundle.LoadAsset<Material>("SailMat.mat");
    dirtFloor = assetBundle.LoadAsset<GameObject>("dirt_floor.prefab");
  }
}
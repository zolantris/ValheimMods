using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Simulation seam for standalone Unity demo/test rail power harnesses so
  /// <c>RailSystem.Demo</c> can run the real production power simulation without
  /// holding a compile-time reference to <c>PowerSystem</c>.
  /// </summary>
  public interface IRailPowerHarnessSimulation
  {
    bool HasStorage { get; }
    float AvailableEnergy { get; }
    void BindSceneObjects(string networkId, float sourceOutputPerSecond, float storageCapacity, float storageEnergy);
    float Step(float deltaTime, float sourceOutputPerSecond, float storageCapacity);
    float Consume(float amount);
  }

  /// <summary>
  /// Cross-assembly host hooks between <c>PowerSystem</c> and <c>VehicleCore</c>
  /// (pure C# + Unity types only — zero Valheim/Jötunn dependency).
  /// When <c>VehicleCore</c> is absent, <c>PowerSystem</c> falls back cleanly to standalone defaults.
  /// </summary>
  public static class PowerRuntimeHost
  {
    private static readonly List<Action> PendingPrefabCallbacks = new();
    private static Action<Action>? _registerPrefabCallbackHandler;

    public static Func<Material?>? BeamMaterialProvider { get; set; }
    public static Func<Material?>? WireMaterialProvider { get; set; }
    public static Func<Material?>? ShieldMaterialProvider { get; set; }
    public static Func<GameObject, List<Vector3>?>? VehicleHullPointsProvider { get; set; }
    public static Func<bool>? ShouldBlockGameInputProvider { get; set; }

    public static Func<string, GameObject?>? PrefabAssetProvider { get; set; }
    public static Func<string, Sprite?>? SpriteAssetProvider { get; set; }
    public static Func<string>? PieceTableNameProvider { get; set; }
    public static Func<string>? PowerCategoryNameProvider { get; set; }
    public static Func<string, bool>? IsRecipeEnabledProvider { get; set; }
    public static Func<string, object?>? RecipeRequirementsProvider { get; set; }

    public static Action<Action<string, bool>>? SubscribeRecipeChanged { get; set; }
    public static Action<Action<string, bool>>? UnsubscribeRecipeChanged { get; set; }

    public static Action<GameObject>? HoistSnapPointsHandler { get; set; }
    public static Action<string, GameObject, string, string, Sprite?>? PreparePiecePrefabHandler { get; set; }
    public static Action<object, bool>? AddCustomPieceHandler { get; set; }
    public static Action<RectTransform, Vector2, Vector2>? AttachResizeHandleHandler { get; set; }

    public static Func<IRailPowerHarnessSimulation>? RailPowerHarnessFactory { get; set; }

    public static Action<Action>? RegisterPrefabCallbackHandler
    {
      get => _registerPrefabCallbackHandler;
      set => SetPrefabCallbackRegistrar(value);
    }

    public static bool HasPrefabCallbackRegistrar => _registerPrefabCallbackHandler != null;

    public static void RegisterPrefabCallback(Action callback)
    {
      if (callback == null) return;
      if (_registerPrefabCallbackHandler != null)
      {
        _registerPrefabCallbackHandler(callback);
        return;
      }

      if (!PendingPrefabCallbacks.Contains(callback))
      {
        PendingPrefabCallbacks.Add(callback);
      }
    }

    public static void SetPrefabCallbackRegistrar(Action<Action>? registrar)
    {
      _registerPrefabCallbackHandler = registrar;
      if (registrar == null || PendingPrefabCallbacks.Count == 0) return;

      var pending = PendingPrefabCallbacks.ToArray();
      PendingPrefabCallbacks.Clear();
      for (var i = 0; i < pending.Length; i++)
      {
        registrar(pending[i]);
      }
    }

    public static void Reset()
    {
      PendingPrefabCallbacks.Clear();
      _registerPrefabCallbackHandler = null;
      BeamMaterialProvider = null;
      WireMaterialProvider = null;
      ShieldMaterialProvider = null;
      VehicleHullPointsProvider = null;
      ShouldBlockGameInputProvider = null;
      PrefabAssetProvider = null;
      SpriteAssetProvider = null;
      PieceTableNameProvider = null;
      PowerCategoryNameProvider = null;
      IsRecipeEnabledProvider = null;
      RecipeRequirementsProvider = null;
      SubscribeRecipeChanged = null;
      UnsubscribeRecipeChanged = null;
      HoistSnapPointsHandler = null;
      PreparePiecePrefabHandler = null;
      AddCustomPieceHandler = null;
      AttachResizeHandleHandler = null;
      RailPowerHarnessFactory = null;
    }
  }
}

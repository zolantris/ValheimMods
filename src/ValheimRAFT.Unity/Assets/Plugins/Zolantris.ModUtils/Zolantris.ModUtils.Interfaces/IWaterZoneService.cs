// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;

namespace Zolantris.ModUtils.Interfaces
{
  /// <summary>
  /// Render parameters for the underwater hull shell shader exposed across the
  /// <see cref="IWaterZoneService"/> seam so <c>ConvexHullComponent</c> stays decoupled
  /// from <c>VehicleUnderwater</c>.
  /// </summary>
  public readonly struct UnderwaterShellSettings
  {
    public float Density { get; }
    public float DeepStartDistance { get; }
    public float Distortion { get; }
    public float Blur { get; }
    public float MotionSpeed { get; }
    public int RenderQueue { get; }
    public bool HasShallowColor { get; }
    public Color ShallowColor { get; }
    public bool HasDeepColor { get; }
    public Color DeepColor { get; }
    public bool HasFresnelColor { get; }
    public Color FresnelColor { get; }

    public static UnderwaterShellSettings Default => new UnderwaterShellSettings(
      0.065f, 18f, 0.001f, 1.5f, 0.374f, 3001,
      false, Color.clear, false, Color.clear, false, Color.clear);

    public UnderwaterShellSettings(
      float density,
      float deepStartDistance,
      float distortion,
      float blur,
      float motionSpeed,
      int renderQueue,
      bool hasShallowColor,
      Color shallowColor,
      bool hasDeepColor,
      Color deepColor,
      bool hasFresnelColor,
      Color fresnelColor)
    {
      Density = density;
      DeepStartDistance = deepStartDistance;
      Distortion = distortion;
      Blur = blur;
      MotionSpeed = motionSpeed;
      RenderQueue = renderQueue;
      HasShallowColor = hasShallowColor;
      ShallowColor = shallowColor;
      HasDeepColor = hasDeepColor;
      DeepColor = deepColor;
      HasFresnelColor = hasFresnelColor;
      FresnelColor = fresnelColor;
    }
  }

  /// <summary>
  /// Cross-mod soft-dependency service allowing VehicleCore components to query underwater
  /// zone, ballast, shell shader, and water-mask editing state cleanly when VehicleUnderwater
  /// is not installed.
  /// </summary>
  public interface IWaterZoneService
  {
    bool IsUnderwaterModuleActive { get; }
    bool IsUnderwaterAccessEnabled { get; }
    bool IsBallastEnabled { get; }
    float AboveSurfaceBallastMaxShipSizeAboveWater { get; }
    bool AboveSurfaceBallastUsesShipMass { get; }
    bool HasUnderwaterHullBubbleEffect { get; }
    Color UnderwaterBubbleEffectColor { get; }
    bool HasActiveWaterMaskPoints { get; }

    UnderwaterShellSettings GetUnderwaterShellSettings();
    bool IsPositionInDryWaterZone(Vector3 worldPosition);
    bool IsCharacterUnderwater(int characterInstanceId);
    bool IsAllowedUnderwater(object? character);
    bool ShouldEnforceNoInWater(bool pieceNoInWater, Vector3 piecePos, Vector3 playerPos, bool isPlayerOnboard);
    void OnCharacterEnterVehicle(object character);
    void OnCharacterExitVehicle(object character);
    void OnPlayerCameraOnboardChanged(object player, bool isOnboard);
    void SetEditMode(bool enabled);
    bool TryEraseWaterMasksInBounds(Transform vehicleRoot, Bounds eraserBounds, Action<GameObject> destroyPiece);
    string? GetWaterMaskReticleText(object player, bool isHoldingHammer, bool inPlaceMode, string? selectedPieceName);
    void HandleWaterMaskHammerInput(object player, bool inPlaceMode, string? selectedPieceName, bool isRemoveRequested, bool isUiBlocking);
  }

  /// <summary>
  /// Default no-op <see cref="IWaterZoneService"/> when VehicleUnderwater is not installed.
  /// </summary>
  public sealed class NoOpWaterZoneService : IWaterZoneService
  {
    public static NoOpWaterZoneService Instance { get; } = new NoOpWaterZoneService();

    public bool IsUnderwaterModuleActive => false;
    public bool IsUnderwaterAccessEnabled => false;
    public bool IsBallastEnabled => false;
    public float AboveSurfaceBallastMaxShipSizeAboveWater => 0f;
    public bool AboveSurfaceBallastUsesShipMass => false;
    public bool HasUnderwaterHullBubbleEffect => false;
    public Color UnderwaterBubbleEffectColor => Color.clear;
    public bool HasActiveWaterMaskPoints => false;

    public UnderwaterShellSettings GetUnderwaterShellSettings() => UnderwaterShellSettings.Default;
    public bool IsPositionInDryWaterZone(Vector3 worldPosition) => false;
    public bool IsCharacterUnderwater(int characterInstanceId) => false;
    public bool IsAllowedUnderwater(object? character) => false;
    public bool ShouldEnforceNoInWater(bool pieceNoInWater, Vector3 piecePos, Vector3 playerPos, bool isPlayerOnboard) => pieceNoInWater;
    public void OnCharacterEnterVehicle(object character) { }
    public void OnCharacterExitVehicle(object character) { }
    public void OnPlayerCameraOnboardChanged(object player, bool isOnboard) { }
    public void SetEditMode(bool enabled) { }
    public bool TryEraseWaterMasksInBounds(Transform vehicleRoot, Bounds eraserBounds, Action<GameObject> destroyPiece) => false;
    public string? GetWaterMaskReticleText(object player, bool isHoldingHammer, bool inPlaceMode, string? selectedPieceName) => null;
    public void HandleWaterMaskHammerInput(object player, bool inPlaceMode, string? selectedPieceName, bool isRemoveRequested, bool isUiBlocking) { }
  }

  /// <summary>
  /// Static service locator for <see cref="IWaterZoneService"/>.
  /// </summary>
  public static class WaterZoneServiceRegistry
  {
    private static readonly object SyncRoot = new object();
    private static IWaterZoneService _current = NoOpWaterZoneService.Instance;

    public static IWaterZoneService Current
    {
      get
      {
        lock (SyncRoot)
        {
          return _current;
        }
      }
    }

    public static bool IsUnderwaterModuleActive => Current.IsUnderwaterModuleActive;

    public static event Action<IWaterZoneService>? OnServiceChanged;

    public static void Register(IWaterZoneService service)
    {
      if (service == null) throw new ArgumentNullException(nameof(service));

      lock (SyncRoot)
      {
        _current = service;
      }

      OnServiceChanged?.Invoke(service);
    }

    public static void Unregister(IWaterZoneService service)
    {
      if (service == null) return;

      bool changed;
      lock (SyncRoot)
      {
        changed = ReferenceEquals(_current, service);
        if (changed)
        {
          _current = NoOpWaterZoneService.Instance;
        }
      }

      if (changed)
      {
        OnServiceChanged?.Invoke(NoOpWaterZoneService.Instance);
      }
    }

    public static void Reset()
    {
      lock (SyncRoot)
      {
        _current = NoOpWaterZoneService.Instance;
        OnServiceChanged = null;
      }
    }
  }
}

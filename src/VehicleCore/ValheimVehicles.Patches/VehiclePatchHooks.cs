// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace ValheimVehicles.Patches
{
  /// <summary>
  /// Lightweight static hook events exposed by VehicleCore's multi-domain Harmony patches
  /// (Phase 0.4) so extracted satellite packages can subscribe without duplicating patches.
  /// </summary>
  public static class VehiclePatchHooks
  {
    public static event Action<Player>? OnPlayerUpdate;
    public static event Action<Character>? OnCharacterUpdate;
    public static event Action<WearNTear, HitData?>? OnWearNTearDamaged;
    public static event Action<object>? OnMinimapStart;
    public static event Action<ZNetScene>? OnZNetSceneAwake;

    public static void RaisePlayerUpdate(Player player)
    {
      if (player == null) return;
      OnPlayerUpdate?.Invoke(player);
    }

    public static void RaiseCharacterUpdate(Character character)
    {
      if (character == null) return;
      OnCharacterUpdate?.Invoke(character);
    }

    public static void RaiseWearNTearDamaged(WearNTear target, HitData? hitData)
    {
      if (target == null) return;
      OnWearNTearDamaged?.Invoke(target, hitData);
    }

    public static void RaiseMinimapStart(object minimap)
    {
      if (minimap == null) return;
      OnMinimapStart?.Invoke(minimap);
    }

    public static void RaiseZNetSceneAwake(ZNetScene scene)
    {
      if (scene == null) return;
      OnZNetSceneAwake?.Invoke(scene);
    }

    public static void Reset()
    {
      OnPlayerUpdate = null;
      OnCharacterUpdate = null;
      OnWearNTearDamaged = null;
      OnMinimapStart = null;
      OnZNetSceneAwake = null;
    }
  }
}

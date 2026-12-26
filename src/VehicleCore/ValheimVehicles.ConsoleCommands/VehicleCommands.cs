using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using Jotunn;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Assertions.Must;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Helpers;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.RPC;
using ValheimVehicles.UI;
using ValheimVehicles.UI.State;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Debug;
using Logger = Jotunn.Logger;
using Object = UnityEngine.Object;

namespace ValheimVehicles.ConsoleCommands;

#if DEBUG
public class VehicleDebugCommands : VehicleCommands
{
  public override string Name => "v";
}
#endif

public class VehicleCommands : ConsoleCommand
{
  private static class VehicleCommandArgs
  {
    // public const string locate = "locate";
    // public const string rotate = "rotate";
    public const string destroy = "destroy";
    public const string reportInfo = "report-info";
    public const string debug = "debug";
    public const string debugShort = "d";
    public const string config = "config";
    public const string creative = "creative";
    public const string colliderEditMode = "colliderEditMode";
    public const string help = "help";
    public const string recover = "recover";
    public const string rotate = "rotate";
    public const string moveUp = "moveUp";
    public const string move = "move";
    public const string toggleOceanSway = "toggleOceanSway";
    public const string resetVehicleOwner = "resetLocalOwnership";
    public const string clearBoundaryChunkData = "clearBoundaryChunkData";
    public const string recenter = "recenter";
    public const string debugJitter = "debug-jitter";
    public const string fixAllVehiclePositions = "fixAllVehiclePositions";
    public const string fixNearbyVehiclePositions = "fixNearbyVehiclePositions";
    public const string deduplicatePortals = "deduplicatePortals";
    public const string setFakeAdmin = "setFakeAdmin";
  }

  public readonly struct VehicleCommandInfo
  {
    public readonly string CommandName;
    public readonly string CommandDescription;
    public readonly bool IsAdmin;
    public readonly bool IsDebugOnly;
    public readonly string ArgumentHint;

    public VehicleCommandInfo(
      string commandName,
      string commandDescription,
      bool isAdmin = false,
      bool isDebugOnly = false,
      string argumentHint = "")
    {
      CommandName = commandName;
      CommandDescription = commandDescription;
      IsAdmin = isAdmin;
      IsDebugOnly = isDebugOnly;
      ArgumentHint = argumentHint;
    }
  }

  private static readonly List<VehicleCommandInfo> VehicleCommandDefinitions = BuildVehicleCommandDefinitions();

  private static List<VehicleCommandInfo> BuildVehicleCommandDefinitions()
  {
    var commands = new List<VehicleCommandInfo>();

#if DEBUG
    // Debug-only commands appear first and are omitted from production builds.
    commands.Add(new VehicleCommandInfo(
      VehicleCommandArgs.debugShort,
      "Shortcut for debug command",
      true,
      true));

    commands.Add(new VehicleCommandInfo(
      VehicleCommandArgs.config,
      "Will show a config menu related to the current vehicle you are on. You can customize values specifically for your current vehicle. This menu must be reopened via command or via the power lever whenever the user changes vehicles.",
      isDebugOnly: true));

    commands.Add(new VehicleCommandInfo(
      VehicleCommandArgs.recenter,
      "Manually re-centers the vehicle's ZDO origin to the geometric hull center. This prevents piece ZDOs from drifting into foreign zone sectors."));

    commands.Add(new VehicleCommandInfo(
      VehicleCommandArgs.debugJitter,
      "Starts or stops vehicle position and Rigidbody jitter recording. Arguments: start | stop",
      true,
      true,
      "<start|stop>"));

#endif

    commands.Add(new VehicleCommandInfo(
      VehicleCommandArgs.setFakeAdmin,
      "Overrides only the local GUI admin display for testing. It does not grant real admin permissions or allow admin commands.",
      argumentHint: "<true|false|reset>",
      isDebugOnly: false));

    commands.AddRange(new[]
    {
      new VehicleCommandInfo(
        VehicleCommandArgs.debug,
        "Will show a menu with options like rotating or debugging vehicle colliders",
        true),

      new VehicleCommandInfo(
        VehicleCommandArgs.destroy,
        "Will DELETE the current raft and BREAK all pieces. This is a destructive command. You have been warned!",
        true),

      new VehicleCommandInfo(
        VehicleCommandArgs.recover,
        "Will recover any vehicles within range of 1000"),

      new VehicleCommandInfo(
        VehicleCommandArgs.rotate,
        "Defaults to zeroing x and z tilt. Can also provide 3 args: x y z",
        true,
        argumentHint: "<x y z>"),

      new VehicleCommandInfo(
        VehicleCommandArgs.move,
        "Must provide 3 args: x y z, the movement is relative to those points",
        true,
        argumentHint: "<x y z>"),

      new VehicleCommandInfo(
        VehicleCommandArgs.moveUp,
        "Moves the vehicle within 50 units upwards by the value provided. Capped at 30 units to be safe. And Capped at 10 units lowest world position.",
        true,
        argumentHint: "<offset>"),

      new VehicleCommandInfo(
        VehicleCommandArgs.toggleOceanSway,
        "Stops the vehicle from swaying in the water. It will stay at 0 degrees (x and z) tilt and only allow rotating on y axis"),

      new VehicleCommandInfo(
        VehicleCommandArgs.reportInfo,
        "Outputs information related to the vehicle the player is on or near. This is meant for error reports"),

      new VehicleCommandInfo(
        VehicleCommandArgs.colliderEditMode,
        "Lets the player toggle collider edit mode for all vehicles allowing editing water displacement masks and other hidden items"),

      new VehicleCommandInfo(
        VehicleCommandArgs.creative,
        "Toggles creative mode for vehicle building. This will lock the player so the vehicle does not kill them while it moves into creative mode. This is not meant to be used while on a moving vehicle or in combat. Use with caution."),

      new VehicleCommandInfo(
        VehicleCommandArgs.resetVehicleOwner,
        "Resets the vehicle ownership to the local player"),

      new VehicleCommandInfo(
        VehicleCommandArgs.clearBoundaryChunkData,
        "Clears the boundary chunk data for the nearest vehicle. This will force a rebuild of the convex hull boundary constraint. Boundary chunk data is use to limit the extent the vehicle can grow to."),

      new VehicleCommandInfo(
        VehicleCommandArgs.fixAllVehiclePositions,
        "Fixes the position of vehicle and all prefabs that are part of the vehicle. Applies to the entire world. Use `fixNearbyVehiclePositions` if you are not an admin or want to fix a vehicle in your area.\nOptional args: <minHeight> <maxHeight>. When provided, the vehicle Y position is clamped to [minHeight, maxHeight] before syncing pieces. Useful if vehicles have fallen through the ground or launched into the sky.\nExample: vehicle fixAllVehiclePositions -100 500\nWarning this will potentially kill players if they are mid-flight or on a vehicle that this command runs on.",
        true,
        argumentHint: "[minHeight] [maxHeight]"),

      new VehicleCommandInfo(
        VehicleCommandArgs.fixNearbyVehiclePositions,
        "Fixes the position of vehicle and all prefabs that are part of the vehicle. Applies only to vehicles in a radius around the player.\nOptional args: radiusX radiusZ minHeight maxHeight. Defaults to 250 250 for the radius. Example: vehicle fixNearbyVehiclePositions 250 250 -100 500",
        argumentHint: "[radiusX] [radiusZ] [minHeight] [maxHeight]"),

      new VehicleCommandInfo(
        VehicleCommandArgs.deduplicatePortals,
        "Deduplicates overlapping portal ZDOs on vehicles and cleans stale/duplicate entries in ZDOMan.m_portalObjects."),

      new VehicleCommandInfo(
        VehicleCommandArgs.help,
        "Shows this help message")
    });

    return commands;
  }

  public override string Help => OnHelp();

  public static string OnHelp()
  {
    var helpText = "Runs vehicle commands, each command will require parameters to run use help to see the input values.";

    foreach (var cmd in VehicleCommandDefinitions)
    {
      var prefix = cmd.IsAdmin ? "[Admin-only]: " : "";
      helpText += $"\n<{cmd.CommandName}>: {prefix}{cmd.CommandDescription}";
    }

    return helpText;
  }

  public static IReadOnlyList<VehicleCommandInfo> GetCommandDefinitions(bool includeDebugOnly = false)
  {
    return includeDebugOnly
      ? VehicleCommandDefinitions
      : VehicleCommandDefinitions.Where(x => !x.IsDebugOnly).ToList();
  }

  public static IReadOnlyList<VehicleCommandInfo> FilterAndSortCommandDefinitions(
    string? searchQuery,
    bool ascending = true)
  {
    var query = searchQuery?.Trim() ?? string.Empty;
    var filtered = new List<VehicleCommandInfo>();
#if DEBUG
    var commands = GetCommandDefinitions(includeDebugOnly: true);
#else
    var commands = GetCommandDefinitions(includeDebugOnly: false);
#endif
    foreach (var command in commands)
    {
      if (!string.IsNullOrEmpty(query) &&
          command.CommandName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
          command.CommandDescription.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
          command.ArgumentHint.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
      {
        continue;
      }

      filtered.Add(command);
    }

    filtered.Sort((left, right) =>
    {
      var comparison = string.Compare(
        left.CommandName,
        right.CommandName,
        StringComparison.OrdinalIgnoreCase);
      return ascending ? comparison : -comparison;
    });
    return filtered;
  }

  public static string FormatGuiCommandDescription(
    string description,
    bool expanded,
    int collapsedLength = 150)
  {
    if (string.IsNullOrEmpty(description) || expanded ||
        (description.Length <= collapsedLength && !description.Contains('\n')))
    {
      return description ?? string.Empty;
    }

    var limit = Math.Min(collapsedLength, description.Length);
    return description.Substring(0, limit).TrimEnd() + "...";
  }

  public static bool GuiCommandDescriptionNeedsExpansion(
    string description,
    int collapsedLength = 150)
  {
    return !string.IsNullOrEmpty(description) &&
           (description.Length > collapsedLength || description.Contains('\n'));
  }

  public readonly struct VehicleCommandGuiResult
  {
    public bool Success { get; }
    public string Message { get; }

    public VehicleCommandGuiResult(bool success, string message)
    {
      Success = success;
      Message = message;
    }
  }

  public static VehicleCommandGuiResult TryRunFromGui(string[] args)
  {
    if (args == null || args.Length == 0)
    {
      return new VehicleCommandGuiResult(false, "A vehicle command is required.");
    }

    var commandInfo = VehicleCommandDefinitions.FirstOrDefault(
      x => x.CommandName.Equals(args[0], StringComparison.OrdinalIgnoreCase));
    if (string.IsNullOrEmpty(commandInfo.CommandName))
    {
      return new VehicleCommandGuiResult(false, $"Unknown vehicle command '{args[0]}'.");
    }

    if (commandInfo.IsAdmin && !CanRunCheatCommand())
    {
      return new VehicleCommandGuiResult(false,
        "Player is not permitted to run this admin-only command.");
    }

    var command = new VehicleCommands();
    command.Run(args);
    return new VehicleCommandGuiResult(true, $"Ran vehicle {commandInfo.CommandName}");
  }

  public override void Run(string[] args)
  {
    ParseFirstArg(args);
  }

  public static void SetFakeAdmin(string[] args)
  {
    if (args.Length != 1)
    {
      Logger.LogMessage("Usage: vehicle setFakeAdmin <true|false|reset>");
      return;
    }

    if (string.Equals(args[0], "reset", StringComparison.OrdinalIgnoreCase))
    {
      LocalAdminPermission.SetFakeAdmin(null);
      Logger.LogMessage("Fake admin override cleared.");
      return;
    }

    if (!bool.TryParse(args[0], out var isAdmin))
    {
      Logger.LogMessage("Usage: vehicle setFakeAdmin <true|false|reset>");
      return;
    }

    LocalAdminPermission.SetFakeAdmin(isAdmin);
    Logger.LogMessage($"Fake admin GUI status set to {(isAdmin ? "admin" : "non-admin")}. Real permissions are unchanged.");
  }

  private void ParseFirstArg(string[] args)
  {
    if (args.Length < 1)
    {
      Logger.LogMessage(
        "Must provide a argument for `vehicle` command, type vehicle help to see all commands");
      return;
    }

    var firstArg = args.First();
    if (firstArg == null)
    {
      Logger.LogMessage("Must provide a argument for `vehicle` command");
      return;
    }

    var commandInfo = VehicleCommandDefinitions.FirstOrDefault(x => x.CommandName == firstArg);
    if (string.IsNullOrEmpty(commandInfo.CommandName))
    {
      Logger.LogMessage($"Unknown vehicle command '{firstArg}'. Run 'vehicle {VehicleCommandArgs.help}' for options.");
      return;
    }

    if (commandInfo.IsAdmin && !CanRunCheatCommand()) return;

    var nextArgs = args.Skip(1).ToArray();

    switch (firstArg)
    {
      case VehicleCommandArgs.move:
        VehicleMove(nextArgs);
        break;
      case VehicleCommandArgs.toggleOceanSway:
        VehicleToggleOceanSway();
        break;
      case VehicleCommandArgs.rotate:
        VehicleRotate(args);
        break;
      case VehicleCommandArgs.recover:
        global::Zolantris.ModUtils.Interfaces.RaftServiceRegistry.Current.RecoverRaftWithoutDryRun(
          $"{Name} {VehicleCommandArgs.recover}");
        break;
      case VehicleCommandArgs.creative:
        ToggleCreativeMode();
        break;
#if DEBUG
      case VehicleCommandArgs.debugShort:
        ToggleVehicleCommandsHud(UI.State.VehicleGuiTab.Debugger);
        break;
#endif
      case VehicleCommandArgs.debug:
        ToggleVehicleCommandsHud(UI.State.VehicleGuiTab.Debugger);
        break;
      case VehicleCommandArgs.destroy:
        DestroyCurrentVehicle();
        break;
      // config is not ready - only debug for now.
      case VehicleCommandArgs.config:
        ToggleVehicleGuiConfig();
        break;
      case VehicleCommandArgs.reportInfo:
        OnReportInfo();
        break;
      case VehicleCommandArgs.colliderEditMode:
        ToggleColliderEditMode();
        break;
      case VehicleCommandArgs.moveUp:
        VehicleMoveVertically(nextArgs);
        break;
      case VehicleCommandArgs.resetVehicleOwner:
        VehicleOwnerReset();
        break;
      case VehicleCommandArgs.help:
        Logger.LogMessage(OnHelp());
        break;
      case VehicleCommandArgs.setFakeAdmin:
        SetFakeAdmin(nextArgs);
        break;
      case VehicleCommandArgs.clearBoundaryChunkData:
        ClearAllVehicleBoundaryChunks();
        break;
      case VehicleCommandArgs.recenter:
        VehicleRecenter();
        break;
      case VehicleCommandArgs.debugJitter:
#if DEBUG
        if (nextArgs.Length > 0 &&
            nextArgs[0].Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
          VehiclePiecesController.StopVehicleJitterRecording();
          Logger.LogMessage("Vehicle jitter recording stopped.");
        }
        else
        {
          var currentVehicle = GetNearestVehicleManager(notifyIfNotFound: false);
          VehiclePiecesController.StartVehicleJitterRecording(
            currentVehicle?.PersistentZdoId ?? 0);
          Logger.LogMessage("Vehicle jitter recording started. Use 'vehicle debug-jitter stop'.");
        }
#else
        Logger.LogMessage("Vehicle jitter recording is only available in DEBUG builds.");
#endif
        break;
      case VehicleCommandArgs.fixAllVehiclePositions:
        RepairAllVehiclePositions(nextArgs);
        break;
      case VehicleCommandArgs.fixNearbyVehiclePositions:
        FixNearbyVehiclePositions(nextArgs);
        break;
      case VehicleCommandArgs.deduplicatePortals:
        var (removedPortals, cleanedPortalMap) = VehiclePiecesController.DeduplicateAllPortalZdos();
        Logger.LogMessage($"Deduplicated {removedPortals} duplicate vehicle portal(s); ZDOMan portal map cleaned: {cleanedPortalMap}.");
        break;
    }
  }

  public void VehicleOwnerReset()
  {
    var currentVehicle =
      GetNearestVehicleManager();
    if (currentVehicle?.MovementController == null)
    {
      Logger.LogMessage("No vehicle nearby");
      return;
    }

    if (!VehicleOnboardController.IsCharacterOnboard(Player.m_localPlayer))
    {
      Logger.LogMessage(
        "You player is not onboard any vehicle. You must be onboard the vehicle to safely take control of it.");
      return;
    }

    currentVehicle.MovementController.ForceTakeoverControls(Player.m_localPlayer
      .GetPlayerID());
  }

  public static void FloatArgErrorMessage(string arg)
  {
    var message =
      $"The arg provided {arg} was not a float. Example -10, 0, 15.5, 30.1 are all accepted. (positive/negative). Values above 50.0 locked at 50. Values that would put the vehicle below the map are prevented if you want to do that, use Unity Explorer.";
    Logger.LogMessage(arg);
  }

  /// <summary>
  /// Handles vertical movement for vehicles. Can be merged with VehicleMove for shared functionality.
  /// </summary>
  /// <param name="args">Command arguments.</param>
  public static void VehicleMoveVertically(string[]? args)
  {
    if (!CanRunCheatCommand()) return;
    if (args == null || args.Length < 1)
    {
      FloatArgErrorMessage("No args provided");
      return;
    }

    if (!float.TryParse(args[0], out var offset))
    {
      FloatArgErrorMessage(args[0]);
      return;
    }

    var vehicleInstance =
      GetNearestVehicleManager();

    if (vehicleInstance?.MovementController == null)
    {
      Logger.LogMessage("No vehicle found near the player");
      return;
    }

    Game.instance.StartCoroutine(MoveVehicle(vehicleInstance,
      Vector3.up * Mathf.Clamp(offset, -100f, 100f)));
  }

  public struct SafeMoveCharacterData
  {
    public Vector3 lastLocalOffset;
    public Character character;
    public bool isDebugFlying;
  }

  public struct SafeMoveData
  {
    public List<SafeMoveCharacterData> charactersOnShip;
    public bool IsLocalPlayerDebugFlying;
    public VehicleOnboardController OnboardController;
  }

  public static SafeMoveData? SafeMovePlayerBefore(
    VehicleOnboardController? vehicleOnboardController,
    bool shouldMoveLocalPlayer = true)
  {
    if (vehicleOnboardController == null) return null;
    if (vehicleOnboardController.PiecesController == null) return null;

    var charactersOnShip = vehicleOnboardController.GetCharactersOnShip();
    var characterData = new List<SafeMoveCharacterData>();

    if (Player.m_localPlayer && Player.m_localPlayer.transform.parent != null)
    {
      Player.m_localPlayer.transform.SetParent(null);
    }

    if (shouldMoveLocalPlayer && !charactersOnShip.Contains(Player.m_localPlayer))
    {
      charactersOnShip.Add(Player.m_localPlayer);
    }

    // excludes current player to avoid double toggling.
    if (charactersOnShip.Count > 0)
      foreach (var character in charactersOnShip)
      {
        var isDebugFlying = character.IsDebugFlying();
        if (character.transform.parent)
        {
          character.transform.SetParent(null);
        }

        var lastLocalOffset = vehicleOnboardController.PiecesController.transform.InverseTransformPoint(character.transform.position);

        // bail on transporting the player if too far away from expected vehicle center of mass.
        if (vehicleOnboardController.MovementController != null && Vector3.Distance(vehicleOnboardController.MovementController.m_body.centerOfMass, lastLocalOffset) > 200f)
        {
          continue;
        }

        characterData.Add(new SafeMoveCharacterData
        {
          character = character,
          isDebugFlying = isDebugFlying,
          lastLocalOffset = lastLocalOffset
        });
      }

    var wasDebugFlying = false;

    if (Player.m_localPlayer)
    {
      wasDebugFlying = Player.m_localPlayer.IsDebugFlying();
    }

    return new SafeMoveData
    {
      charactersOnShip = characterData,
      IsLocalPlayerDebugFlying = wasDebugFlying,
      OnboardController = vehicleOnboardController
    };
  }

  /// <summary>
  /// Protects the player so they do not die mid-transit if the ship needs to fix itself.
  /// Allows for passing a ShipUpdateCallback which is the part that can kill a player when the ship moves it's physics rapidly. 
  /// </summary>
  /// <param name="onboardController"></param>
  /// <param name="shouldMoveLocalPlayerOffship">Meant for commands if the player is outside the range they can still follow the vehicle</param>
  /// <param name="GetPositionAfterMoveCallback">The final position</param>
  /// <param name="coroutineFunc">A method that may need to be called before running complete</param>
  /// <param name="shouldProtectAgainstFallDamage"></param>
  /// <returns></returns>
  public static IEnumerator SafeMovePlayer(
    VehicleOnboardController onboardController,
    bool shouldMoveLocalPlayerOffship,
    Func<Vector3> GetPositionAfterMoveCallback, IEnumerator? coroutineFunc, bool shouldProtectAgainstFallDamage = true)
  {
    var safeMoveData =
      SafeMovePlayerBefore(onboardController, shouldMoveLocalPlayerOffship);

    if (coroutineFunc != null) yield return coroutineFunc;
    yield return new WaitForFixedUpdate();

    var nextPosition = GetPositionAfterMoveCallback();
    yield return SafeMoveCharacterAfter(safeMoveData, nextPosition, shouldProtectAgainstFallDamage);
    yield return new WaitForFixedUpdate();
  }

  public static void ResetPlayerVelocities(Character player)
  {
    if (player.m_body.isKinematic) player.m_body.isKinematic = false;

    player.m_body.angularVelocity = Vector3.zero;
    player.m_body.linearVelocity = Vector3.zero;
    player.m_fallTimer = 0f;
    player.m_maxAirAltitude = -10000f;
  }

  public static void TeleportImmediately(Character character, Vector3 toPosition)
  {
    var player = character.GetComponent<Player>();
    if (player == null)
    {
      // Non-player character — move body + ZDO directly.
      character.m_body.position = toPosition;
      character.m_nview.m_zdo.SetPosition(toPosition);
      character.m_nview.m_zdo.SetRotation(character.transform.rotation);
      return;
    }

    if (Player.m_localPlayer == player)
    {
      // For the local player we must update ALL of: reference position, transform,
      // rigidbody, and ZDO. Updating only SetReferencePosition leaves the ZDO in
      // the old zone — the server culls it and the player gets deleted.
      ZNet.instance.SetReferencePosition(toPosition);

      // Move the physics body (authoritative position for physics).
      if (player.m_body.isKinematic)
        player.m_body.isKinematic = false;
      player.m_body.position = toPosition;
      player.m_body.linearVelocity = Vector3.zero;
      player.m_body.angularVelocity = Vector3.zero;

      // Move the transform so it matches immediately before the next frame.
      player.transform.position = toPosition;

      // Stamp the ZDO to the new position and sector so the server keeps the
      // player alive in the new zone rather than culling them from the old one.
      var playerZdo = player.m_nview?.GetZDO();
      if (playerZdo != null)
      {
        playerZdo.SetPosition(toPosition);
      }
    }
    else
    {
      // Remote player — use the standard teleport path.
      player.m_teleporting = false;
      player.m_teleportTimer = 999f;
      player.TeleportTo(toPosition, character.transform.rotation, false);
    }
  }

  /// <summary>
  /// Moves player back to non debug mode.
  /// - todo move players to original position.
  /// </summary>
  /// <param name="data"></param>
  /// <param name="nextPosition"></param>
  public static IEnumerator SafeMoveCharacterAfter(SafeMoveData? data,
    Vector3 nextPosition, bool shouldProtectAgainstFallDamage = true)
  {
    if (data == null) yield break;
    if (data.Value.charactersOnShip.Count <= 0) yield break;

    var piecesController = data.Value.OnboardController?.PiecesController?.transform;
    var zdo = data.Value.OnboardController?.Manager?.m_nview?.GetZDO();

    if (zdo == null) yield break;
    // piecesController transform may be null if the vehicle was unloaded during
    // the far-zone teleport — all access below is guarded against this.

    foreach (var safeMoveCharacterData in data.Value.charactersOnShip)
    {
      var targetLocation = nextPosition + safeMoveCharacterData.lastLocalOffset;

      // Only do the delta-distance correction if the transform is still alive.
      if (piecesController != null && piecesController)
      {
        var safeMoveCharacterPos = safeMoveCharacterData.character.transform.position;
        var piecesControllerPos = piecesController.position;

        var deltaX = safeMoveCharacterPos.x - piecesControllerPos.x;
        var deltaY = safeMoveCharacterPos.y - piecesControllerPos.y;
        var deltaZ = safeMoveCharacterPos.z - piecesControllerPos.z;

        if (Mathf.Abs(deltaX) > 50f || Mathf.Abs(deltaY) > 50f || Mathf.Abs(deltaZ) > 50f)
          targetLocation = zdo.GetPosition() + safeMoveCharacterData.lastLocalOffset;
      }
      else
      {
        // Vehicle transform destroyed — use ZDO position as the origin.
        targetLocation = zdo.GetPosition() + safeMoveCharacterData.lastLocalOffset;
      }

      TeleportImmediately(safeMoveCharacterData.character, targetLocation);

      if (Player.m_localPlayer == safeMoveCharacterData.character)
        ZNet.instance.SetReferencePosition(targetLocation);
    }

    yield return new WaitForFixedUpdate();

    var timer = Stopwatch.StartNew();
    var complete = false;
    while (timer.ElapsedMilliseconds < 5000 && !complete)
    {
      var isSuccess = true;
      foreach (var playerData in data.Value.charactersOnShip)
      {
        if (!playerData.character) continue;

        if (playerData.character.IsTeleporting())
        {
          isSuccess = false;
          break;
        }

        // Only re-parent onto the vehicle if it's still alive.
        if (piecesController != null && piecesController)
        {
          if (!playerData.isDebugFlying)
          {
            playerData.character.transform.SetParent(piecesController);
            playerData.character.transform.localPosition = playerData.lastLocalOffset;
          }
          else
          {
            playerData.character.transform.position =
              piecesController.position + playerData.lastLocalOffset;
          }
        }

        ResetPlayerVelocities(playerData.character);
      }

      yield return new WaitForFixedUpdate();
      complete = isSuccess;
    }

    if (!complete)
      foreach (var playerData in data.Value.charactersOnShip)
      {
        if (!playerData.character) continue;
        ResetPlayerVelocities(playerData.character);
      }

    if (shouldProtectAgainstFallDamage)
    {
      while (timer.ElapsedMilliseconds < 5000)
      {
        foreach (var playerData in data.Value.charactersOnShip)
        {
          if (!playerData.character) continue;
          playerData.character.m_fallTimer = 0f;
          playerData.character.m_maxAirAltitude = -10000f;
        }
        yield return new WaitForFixedUpdate();
      }
    }

    timer.Restart();
    yield return null;
  }

  private static IEnumerator MoveVehicleIntoFarZone(VehicleManager vehicleInstance,
    Vector3 offset, Action<Vector3> onPositionReady)
  {
    if (vehicleInstance == null || vehicleInstance.PiecesController == null) yield break;

    var newLocation = VectorUtils.MergeVectors(vehicleInstance.transform.position, offset);
    var zoneToMoveTo = ZoneSystem.GetZone(newLocation);

    // -----------------------------------------------------------------------
    // Step 1: Broadcast IsTeleporting = true to ALL clients via RPC + ZDO.
    // GuardedFixedUpdate on every client will keep the body kinematic and
    // block ownership claims for the entire duration of the move.
    // Also freeze the local body directly so there is zero physics gap between
    // now and the first time GuardedFixedUpdate reads the ZDO value.
    // -----------------------------------------------------------------------
    var movementController = vehicleInstance.MovementController;
    movementController?.SetIsTeleporting(true);

    var wasKinematic = false;
    // Use vehicle ZDO position as the authoritative reference (source of truth in multiplayer).
    // NEVER use transform.position as it may be out of sync on non-owner clients.
    var vehicleCurrentPos = vehicleInstance.m_nview.m_zdo.GetPosition();
    if (movementController != null && movementController.m_body != null)
    {
      wasKinematic = movementController.m_body.isKinematic;
      movementController.m_body.isKinematic = true;
      movementController.m_body.linearVelocity = Vector3.zero;
      movementController.m_body.angularVelocity = Vector3.zero;
    }

    // Capture destinations outside the try so the post-yield steps can access it.
    Dictionary<ZNetView, Vector3> characterDestinations;

    try
    {
      // -----------------------------------------------------------------------
      // Step 2: Snapshot offsets and stamp all ZDOs (pieces + dynamic objects +
      // players) BEFORE the zone-load wait.
      // -----------------------------------------------------------------------
      var persistentId = vehicleInstance.PersistentZdoId;
      var liveTempPieces = vehicleInstance.PiecesController.m_tempPieces;

      // Root vehicle ZDO first — anchors the vehicle in the new sector.
      vehicleInstance.m_nview.m_zdo.SetPosition(newLocation);

      characterDestinations = VehiclePiecesController.StampAllVehicleZdosToPosition(
        persistentId, newLocation, vehicleCurrentPos, liveTempPieces);

      // Only update reference position if local player is actually onboard (in characterDestinations).
      // StampAllVehicleZdosToPosition handles all onboard characters via temp pieces and dynamic objects.
      // If the player is not in that list, they are NOT onboard and should NOT be teleported.
      var localPlayer = Player.m_localPlayer;
      if (localPlayer != null && localPlayer.m_nview != null)
      {
        if (characterDestinations.ContainsKey(localPlayer.m_nview))
        {
          // Player is onboard and will be teleported — update reference position for zone streaming.
          ZNet.instance.SetReferencePosition(newLocation);
        }
      }
    }
    catch (Exception e)
    {
      LoggerProvider.LogError($"MoveVehicleIntoFarZone: exception during ZDO stamping — aborting teleport. {e}");
      movementController?.SetIsTeleporting(false);
      yield break;
    }

    // -----------------------------------------------------------------------
    // Step 3: Kick off zone generation at the destination.
    // -----------------------------------------------------------------------
    if (!ZoneSystem.instance.PokeLocalZone(zoneToMoveTo))
      if (!ZoneSystem.instance.SpawnZone(zoneToMoveTo, ZoneSystem.SpawnMode.Full, out _))
        ZoneSystem.instance.CreateLocalZones(newLocation);

    var timer = Stopwatch.StartNew();
    yield return new WaitUntil(() =>
      ZoneSystem.instance.IsZoneGenerated(zoneToMoveTo) ||
      timer.ElapsedMilliseconds > 15000);

    timer.Restart();
    yield return new WaitUntil(() =>
      ZoneSystem.instance.IsZoneLoaded(newLocation) ||
      timer.ElapsedMilliseconds > 5000);

    // -----------------------------------------------------------------------
    // Step 4: Zone is loaded. Validate vehicle ref, then move body.
    // -----------------------------------------------------------------------
    if (vehicleInstance == null ||
        vehicleInstance.m_nview == null ||
        vehicleInstance.m_nview.m_zdo == null)
    {
      // Clear teleport flag so no client stays permanently frozen.
      movementController?.SetIsTeleporting(false);
      foreach (var kvp in characterDestinations)
        if (kvp.Key && kvp.Key.GetComponent<Character>() is {} c)
          c.m_body.isKinematic = false;
      yield break;
    }

    // Move vehicle body while still kinematic — no physics pop.
    if (movementController != null && movementController.m_body != null)
    {
      movementController.m_body.position = newLocation;
      movementController.m_body.rotation = Quaternion.Euler(
        0f, movementController.m_body.rotation.eulerAngles.y, 0f);
    }

    if (vehicleInstance) vehicleInstance.transform.position = newLocation;

    // -----------------------------------------------------------------------
    // Step 5: Move every onboard character to its correct relative position.
    // -----------------------------------------------------------------------
    foreach (var kvp in characterDestinations)
    {
      var nv = kvp.Key;
      var destPos = kvp.Value;
      if (!nv) continue;

      var character = nv.GetComponent<Character>();
      if (character == null) continue;

      character.transform.position = destPos;
      if (character.m_body != null)
      {
        character.m_body.position = destPos;
        character.m_body.isKinematic = false;
        character.m_body.linearVelocity = Vector3.zero;
        character.m_body.angularVelocity = Vector3.zero;
      }

      character.m_fallTimer = 0f;
      character.m_maxAirAltitude = -10000f;
    }

    // -----------------------------------------------------------------------
    // Step 6: Restore vehicle physics and clear the teleporting flag.
    // Clearing LAST ensures GuardedFixedUpdate won't re-enable physics until
    // the body is already at the correct position.
    // -----------------------------------------------------------------------
    if (movementController != null && movementController.m_body != null && !wasKinematic)
    {
      movementController.m_body.isKinematic = false;
      movementController.m_body.linearVelocity = Vector3.zero;
      movementController.m_body.angularVelocity = Vector3.zero;
    }

    // Broadcast to all clients that the teleport is complete — physics resumes.
    movementController?.SetIsTeleporting(false);

    onPositionReady(newLocation);
  }

  /// <summary>
  /// Moves the vehicle based on the provided offset vector.
  /// - Must be only called via commands. This is meant to move the player even if they are not attached to the vehicle.
  /// - MoveVehicleIntoFarZone handles all character teleportation internally, so we don't use SafeMovePlayer here.
  /// </summary>
  /// <param name="vehicleInstance">The vehicle instance to move.</param>
  /// <param name="offset">The offset vector to apply.</param>
  private static IEnumerator MoveVehicle(VehicleManager? vehicleInstance,
    Vector3 offset)
  {
    if (vehicleInstance?.OnboardController == null)
      yield break;

    vehicleInstance.SetCreativeMode(true);
    yield return new WaitForFixedUpdate();

    // MoveVehicleIntoFarZone handles ALL character teleportation via StampAllVehicleZdosToPosition,
    // including players who may be far from the vehicle. No SafeMovePlayer wrapper needed.
    yield return MoveVehicleIntoFarZone(vehicleInstance, offset, _ => {});

    if (vehicleInstance != null) vehicleInstance.SetCreativeMode(false);
  }

  public Vector3 ClampFromPermissions(Vector3 position)
  {
    if (!SynchronizationManagerAdminProvider.Instance.IsLocalPlayerAdmin())
    {
      Logger.LogMessage(
        "Clamping to 50 units in any direction for any point if not admin");
      return VectorUtils.ClampVector(position, -50, 50f);
    }

    Logger.LogMessage("Clamping to -5000f and 5000f units for all vectors");

    return VectorUtils.ClampVector(position, -5000f, 5000f);
  }

  public static bool CanRunCheatCommand()
  {
    try
    {
      var allowNonAdmins = VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Value;
      var hasLocalPlayer = Player.m_localPlayer != null;
      var hasZNet = ZNet.instance != null;
      var isServerOrHost = hasZNet && ZNet.instance.IsServer();
      var isSyncedAdmin = SynchronizationManagerAdminProvider.Instance.IsLocalPlayerAdmin();

      if (!UI.State.VehicleAdminGate.CanRunPrivilegedCommand(
            allowNonAdmins,
            hasLocalPlayer,
            hasZNet,
            isServerOrHost,
            isSyncedAdmin))
      {
        if (hasLocalPlayer && hasZNet)
        {
          Logger.LogMessage($"Player is not an admin. They cannot run this cheat command without setting configKeySection <{VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Definition.Section}> ConfigKey: <{VehicleGuiMenuConfig.AllowDebugCommandsForNonAdmins.Definition.Key}> to true in the raft config or being an Admin.");
        }
        return false;
      }

      return true;
    }
    catch (Exception)
    {
      return false;
    }
  }

  public static bool CanRunEditCommand()
  {
    var allowNonAdmins = VehicleGuiMenuConfig.AllowEditCommandsForNonAdmins.Value;
    var hasLocalPlayer = Player.m_localPlayer != null;
    var hasZNet = ZNet.instance != null;
    var isServerOrHost = hasZNet && ZNet.instance.IsServer();
    var isSyncedAdmin = SynchronizationManagerAdminProvider.Instance.IsLocalPlayerAdmin();

    if (!UI.State.VehicleAdminGate.CanRunPrivilegedCommand(
          allowNonAdmins,
          hasLocalPlayer,
          hasZNet,
          isServerOrHost,
          isSyncedAdmin))
    {
      if (hasLocalPlayer && hasZNet)
      {
        Logger.LogMessage($"Player is not an admin. They cannot run this edit command without setting configKeySection <{VehicleGuiMenuConfig.AllowEditCommandsForNonAdmins.Definition.Section}> ConfigKey: <{VehicleGuiMenuConfig.AllowEditCommandsForNonAdmins.Definition.Key}> to true in the raft config or being an Admin.");
      }
      return false;
    }

    return true;
  }

  /// <summary>
  /// Moves the vehicle based on the provided x, y, z parameters.
  /// </summary>
  /// <param name="args">Command arguments.</param>
  public void VehicleMove(string[] args)
  {
    var shipInstance =
      GetNearestVehicleManager();
    if (shipInstance == null)
    {
      Logger.LogMessage("No VehicleController Detected");
      return;
    }

    if (args.Length == 3 &&
        float.TryParse(args[0], out var x) &&
        float.TryParse(args[1], out var y) &&
        float.TryParse(args[2], out var z))
    {
      var offsetVector = ClampFromPermissions(new Vector3(x, y, z));


      Game.instance.StartCoroutine(MoveVehicle(shipInstance,
        offsetVector));
    }
    else
    {
      Logger.LogMessage(
        "Must provide x y z parameters, e.g., vehicle move 0.5 0 10");
    }
  }


  /// <summary>
  /// Freezes the Vehicle rotation permenantly until the boat is unloaded similar to raftcreative 
  /// </summary>
  public static void VehicleToggleOceanSway()
  {
    var vehicleController = GetNearestVehicleManager();
    if (vehicleController == null)
    {
      Logger.LogMessage("No VehicleController Detected");
      return;
    }

    vehicleController.MovementController?
      .SendToggleOceanSway();
  }

  private static void VehicleRotate(string[] args)
  {
    var vehicleController = GetNearestVehicleManager();
    if (vehicleController == null || vehicleController.MovementController == null)
    {
      Logger.LogMessage("No VehicleController Detected");
      return;
    }

    if (args.Length == 1)
      Game.instance.StartCoroutine(vehicleController.MovementController.FixShipRotation());

    if (args.Length == 4)
    {
      float.TryParse(args[1], out var x);
      float.TryParse(args[2], out var y);
      float.TryParse(args[3], out var z);
      vehicleController.MovementController.m_body
        .MoveRotation(
          Quaternion.Euler(
            Mathf.Approximately(0f, x) ? 0 : x,
            Mathf.Approximately(0f, y) ? 0 : y,
            Mathf.Approximately(0f, z) ? 0 : z));
    }
    else
    {
      Logger.LogMessage(
        "Must provide x y z parameters, IE: vehicle rotate 0.5 0 10");
    }
  }

  private static void ToggleVehicleGuiConfig()
  {
    if (VehicleUIPanel.Instance.State.IsOpen &&
        VehicleUIPanel.Instance.State.ActiveTab == UI.State.VehicleGuiTab.LocalSettings)
    {
      VehicleUIPanel.Instance.ClosePanel();
      return;
    }

    VehicleUIPanel.Instance.OpenPanel(UI.State.VehicleGuiTab.LocalSettings);
  }

  public static void ToggleVehicleCommandsHud(UI.State.VehicleGuiTab? targetTab = null)
  {
    if (Player.m_localPlayer == null) return;

    var isOpen = VehicleUIPanel.Instance.State.IsOpen;
    if (isOpen && (!targetTab.HasValue || VehicleUIPanel.Instance.State.ActiveTab == targetTab.Value))
    {
      VehicleUIPanel.Instance.ClosePanel();
    }
    else
    {
      VehicleUIPanel.Instance.OpenPanel(targetTab);
    }

    var closestVehicle = GetNearestVehicleManager(notifyIfNotFound: false);

    if (closestVehicle != null)
    {
      closestVehicle.Instance.HasVehicleDebugger = VehicleUIPanel.Instance.State.IsOpen;
      closestVehicle.AddOrRemoveVehicleDebugger();
    }
  }

  public static void VehicleNotDetectedMessage()
  {
    if (Player.m_localPlayer == null) return;
    var vehicleNotFoundMsg = ModTranslations.VehicleCommand_Message_VehicleNotFound;
    Player.m_localPlayer.Message(MessageHud.MessageType.Center, vehicleNotFoundMsg);
    // global:: disambiguates Valheim's own Console class from System.Console,
    // which is also in scope here. Echoes into the F5 console output itself,
    // not just the on-screen HUD message and the BepInEx log file - useful
    // when running a command like `vehicle report-info` directly from console
    // and wanting the failure reason visible right there in the same window.
    Console.instance?.AddString(vehicleNotFoundMsg);
    LoggerProvider.LogWarning(
      $"{vehicleNotFoundMsg} \nMust be within <50f> (game meters). The player must be closer to the boat.");
  }
  public static RaycastHit[] AllocatedRaycast = new RaycastHit[20];

  public static bool TryGetVehicleManager(Collider collider, [NotNullWhen(true)] out VehicleManager? vehicleManager)
  {
    vehicleManager = null;
    var vpc = collider.GetComponentInParent<VehiclePiecesController>();
    if (vpc)
    {
      vehicleManager = vpc.Manager;
    }

    var vm = collider.GetComponentInParent<VehicleManager>();
    if (vm)
    {
      vehicleManager = vm;
    }

    return vehicleManager;
  }

  /// <summary>
  /// Do a downwards raycast always so the cast position should be a value above where it's expected
  /// </summary>
  /// todo figure out why CustomVehicleMask never collides with raycast.
  /// <returns></returns>
  public static VehicleManager? GetNearestVehicleManagerInRay(Vector3 castPositionRay, float maxDistanceRay, VehicleManager? excludedManager)
  {
    var hits = Physics.RaycastNonAlloc(castPositionRay, Vector3.down, AllocatedRaycast, maxDistanceRay, LayerHelpers.PieceAndCustomVehicleMask);
    VehicleManager? vehicleManager = null;

    if (hits != 0)
    {
      for (var index = 0; index < hits; index++)
      {
        var raycastHit = AllocatedRaycast[index];
        if (TryGetVehicleManager(raycastHit.collider, out vehicleManager))
        {
          if (excludedManager != null && excludedManager == vehicleManager)
          {
            vehicleManager = null;
          }
          else
          {
            break;
          }
        }
      }
    }
    return vehicleManager;
  }

  public static VehicleManager? GetNearestVehicleManagerInBox(Vector3 castPositionRay, float maxDistance, Bounds bounds, VehicleManager? excludedManager)
  {
    var halfExtents = bounds.extents;
    halfExtents.y = 0.1f; // do not use a full 3d box otherwise it will be much larger cast.

    var hits = Physics.BoxCastNonAlloc(castPositionRay, halfExtents, Vector3.up, AllocatedRaycast, Quaternion.identity, maxDistance, LayerHelpers.PieceAndCustomVehicleMask);
    VehicleManager? vehicleManager = null;

    if (hits != 0)
    {
      for (var index = 0; index < hits; index++)
      {
        var raycastHit = AllocatedRaycast[index];
        if (TryGetVehicleManager(raycastHit.collider, out vehicleManager))
        {
          if (excludedManager != null && excludedManager == vehicleManager)
          {
            vehicleManager = null;
          }
          else
          {
            break;
          }
        }
      }
    }
    return vehicleManager;
  }

  public static VehicleManager? GetNearestVehicleManagerInRayOrSphere(Vector3 castPositionRay, Vector3 castPositionSphere, float maxDistanceRay, float maxSphereRadius, VehicleManager? excludedManager)
  {
    if (!GameCamera.instance || !GameCamera.instance) return null;
    if (!Player.m_localPlayer) return null;

    var vehicleManager = GetNearestVehicleManagerInRay(castPositionRay, maxDistanceRay, excludedManager);

    if (!vehicleManager)
    {
      vehicleManager = GetNearestVehicleManagerInSphere(castPositionSphere, maxSphereRadius, excludedManager);
    }

    if (!vehicleManager)
    {
      VehicleNotDetectedMessage();
      return null;
    }

    return vehicleManager;
  }

  /// <summary>
  /// Distance based on player relative to camera looking direction intersection.
  /// </summary>
  /// <returns></returns>
  public static VehicleManager? GetNearestVehicleManagerInSphere(Vector3 castPosition, float maxDistance, VehicleManager? excludedManager)
  {
    if (!GameCamera.instance || !Player.m_localPlayer) return null;

    VehicleManager? nearestManager = null;

    // Efficient static radius check — no false hits like SphereCastAll(…, 0f)
    var colliders = Physics.OverlapSphere(castPosition, maxDistance, LayerHelpers.PieceAndCustomVehicleMask);

    if (colliders.Length == 0)
      return null;

    for (var i = 0; i < colliders.Length; i++)
    {
      var collider = colliders[i];

      if (excludedManager != null &&
          excludedManager.PiecesController != null &&
          collider.transform.root == excludedManager.PiecesController.transform)
      {
        continue; // skip excluded vehicle
      }

      if (TryGetVehicleManager(collider, out var manager))
      {
        if (excludedManager != null && excludedManager == manager)
          continue;

        nearestManager = manager;
        break;
      }
    }

    return nearestManager;
  }

  /// <summary>
  /// Distance based on player relative to camera looking direction intersection.
  /// </summary>
  /// <returns></returns>
  public static VehicleManager? GetNearestVehicleManager(bool notifyIfNotFound = true)
  {
    if (!GameCamera.instance || GameCamera.instance.m_camera == null) return null;
    if (!Player.m_localPlayer) return null;

    var playerDistanceToCamera = Mathf.Abs(Vector3.Distance(Player.m_localPlayer.transform.position, GameCamera.instance.transform.position));
    var maxDistance = Mathf.Min(50f + playerDistanceToCamera, 200f);
    var cameraTransform = GameCamera.instance.m_camera.transform;
    var cameraPos = cameraTransform.position;
    var cameraDir = cameraTransform.forward;

    var localCast = Physics.Raycast(
      cameraPos,
      cameraDir,
      out var hitinfo, maxDistance,
      LayerHelpers.PieceAndCustomVehicleMask);
    VehicleManager? vehicleManager = null;

    if (localCast && TryGetVehicleManager(hitinfo.collider, out vehicleManager))
    {
      return vehicleManager;
    }

    // continue with heavier check if failed.
    var hits = Physics.RaycastNonAlloc(cameraPos, cameraDir, AllocatedRaycast, maxDistance, LayerHelpers.PieceAndCustomVehicleMask);
    if (hits == 0)
    {
      if (notifyIfNotFound) VehicleNotDetectedMessage();
      return null;
    }

    for (var index = 0; index < hits; index++)
    {
      var raycastHit = AllocatedRaycast[index];
      if (TryGetVehicleManager(raycastHit.collider, out vehicleManager)) break;
    }

    if (!vehicleManager)
    {
      if (notifyIfNotFound) VehicleNotDetectedMessage();
      return null;
    }

    return vehicleManager;
  }

  public static string GetPlayerPathInfo()
  {
    try
    {
      var playerFolderLocation =
        SaveSystem.GetCharacterFolderPath(Game.instance.m_playerProfile
          .m_fileSource);
      var hostedWorld = ZNet.GetWorldIfIsHost();
      var worldFolderLocation = hostedWorld != null
        ? SaveSystem.GetWorldsSaveRootPath(hostedWorld.m_fileSource)
        : "N/A (remote world)";
      var logFile = Application.consoleLogPath;

      return string.Join("\n",
        $"PlayerProfile location: {playerFolderLocation}",
        $"Player.log location: {logFile}",
        $"WorldFolder location(may be N/A): {worldFolderLocation}");
    }
    catch
    {
      return "";
    }
  }

  private static void OnReportInfo()
  {
    var shipInstance =
      GetNearestVehicleManager();
    if (shipInstance == null)
    {
      Logger.LogMessage(
        "No ship found, please run this command near the ship that needs to be reported.");
      return;
    }

    var pieceController = shipInstance.PiecesController;
    if (pieceController == null) return;

    var vehiclePendingPieces =
      pieceController?.GetCurrentPendingPieces();
    var vehiclePendingPiecesCount = vehiclePendingPieces?.Count ?? -1;
    var currentPendingState = pieceController!.PendingPiecesState;
    var pendingPiecesString =
      string.Join(",", vehiclePendingPieces?.Select(x => x.name) ?? []);
    if (pendingPiecesString == string.Empty) pendingPiecesString = "None";

    var piecesCount = pieceController.m_pieces.Count;
    var piecesString = string.Join(",",
      pieceController.m_pieces?.Select(x => x.name) ?? []);

    // todo swap all m_players to OnboardController.characterData check instead.
    var playersOnVehicle =
      string.Join(",", shipInstance?.OnboardController?.m_localPlayers.Select(
        (x) =>
          x?.GetPlayerName() ?? "Null Player") ?? []);

    var separatorDecorator = "================";
    var logSeparatorStart =
      $"{separatorDecorator} ValheimRaft/Vehicles report-info START {separatorDecorator}";
    var logSeparatorEnd =
      $"{separatorDecorator} ValheimRaft/Vehicles report-info END {separatorDecorator}";

    var charactersOnShip = shipInstance?.OnboardController?.GetCharactersOnShip() ?? [];

    Logger.LogMessage(string.Join("\n",
      logSeparatorStart,
      $"vehiclePieces, {piecesString}",
      $"vehiclePiecesCount, {piecesCount}",
      $"PendingPiecesState {currentPendingState}",
      $"vehiclePendingPieces: {pendingPiecesString}",
      $"vehiclePendingPiecesCount, {vehiclePendingPiecesCount}",
      $"playerPosition: {Player.m_localPlayer.transform.position}",
      $"PlayersOnVehicle: {playersOnVehicle}",
      $"vehiclePosition {shipInstance?.transform.position}",
      $"charactersOnboard: {charactersOnShip}",
      $"charactersOnboardCount: {charactersOnShip.Count}",
      GetPlayerPathInfo(),
      logSeparatorEnd
    ));
  }
  public static Stopwatch _creativeModeTimer = new();
  public static Coroutine? _creativeModeCoroutineInstance = null;

  public static void ToggleCreativeMode()
  {
    if (!CanRunEditCommand()) return;
    if (Game.instance == null)
    {
      _creativeModeCoroutineInstance = null;
      return;
    }

    if (_creativeModeCoroutineInstance != null && _creativeModeTimer.ElapsedMilliseconds < 5000f)
    {
      LoggerProvider.LogMessage("A creative-mode coroutine is already running. Please wait a second");
      return;
    }
    if (_creativeModeCoroutineInstance != null)
    {
      Game.instance.StopCoroutine(nameof(CreativeModeCoroutine));
      _creativeModeCoroutineInstance = null;
    }
    _creativeModeTimer.Restart();
    _creativeModeCoroutineInstance = Game.instance.StartCoroutine(CreativeModeCoroutine());
  }


  private static IEnumerator CreativeModeCoroutine()
  {
    var player = Player.m_localPlayer;
    if (!player)
    {
      Logger.LogWarning(
        $"Player does not exist, this command {VehicleCommandArgs.creative} cannot be run");
      _creativeModeCoroutineInstance = null;
      yield break;
    }

    var vehicleInstance = GetNearestVehicleManager();

    if (vehicleInstance == null || vehicleInstance.OnboardController == null || vehicleInstance.MovementController == null)
    {
      _creativeModeCoroutineInstance = null;
      _creativeModeTimer.Reset();
      yield break;
    }

    var nextCreativeMode = !vehicleInstance.isCreative;
    vehicleInstance.SetCreativeMode(nextCreativeMode);

    var isKinematic = vehicleInstance.isCreative;

    // creative mode is always kinematic and non-creative mode is not kinematic.
    // technically not needed as the FixedUpdate will auto set this. But since we are directly updating position, it's good to force set it in case fixedUpdate does not fire before some other physics is called.
    vehicleInstance.MovementController.rigidbody.isKinematic = isKinematic;

    if (nextCreativeMode == false)
    {
      _creativeModeCoroutineInstance = null;
      _creativeModeTimer.Reset();
      yield break;
    }


    var safeMoveData = SafeMovePlayerBefore(vehicleInstance.OnboardController);
    yield return MoveVehicleToCreativeTarget(vehicleInstance, GetCreativeModeTargetPosition(vehicleInstance), safeMoveData);

    // yield return SafeMovePlayer(vehicleInstance.OnboardController, true,
    //   () =>
    //   {
    //     var newPosition = GetCreativeModeTargetPosition(vehicleInstance);
    //     if (vehicleInstance.MovementController.m_body.isKinematic)
    //     {
    //       vehicleInstance.MovementController.m_body.MovePosition(newPosition);
    //     }
    //     else
    //     {
    //       vehicleInstance.MovementController.m_body.position = newPosition;
    //       vehicleInstance.MovementController.m_body.linearVelocity = Vector3.zero;
    //     }
    //     return newPosition;
    //   }, null, true);

    _creativeModeCoroutineInstance = null;
    _creativeModeTimer.Reset();
    LoggerProvider.LogMessage("Completed creative mode commands.");
  }
  public static float rotationLerp = 1f;
  public static float positionLerp = 1f;

  private static void SafeSyncSafeMovePlayerData(VehicleManager vehicleManager, SafeMoveData? safeMoveData)
  {
    if (!safeMoveData.HasValue) return;
    var MovementController = vehicleManager.MovementController;
    var PiecesController = vehicleManager.PiecesController;
    if (MovementController == null || PiecesController == null) return;
    foreach (var safeMoveCharacterData in safeMoveData.Value.charactersOnShip)
    {
      if (!safeMoveCharacterData.character) continue;
      if (!safeMoveCharacterData.character.m_nview.IsValid()) continue;

      var rb = safeMoveCharacterData.character.m_body;
      var localPosition = MovementController.m_body.position + safeMoveCharacterData.lastLocalOffset;
      if (rb.isKinematic)
      {
        rb.isKinematic = false;
      }
      else
      {
        rb.position = localPosition;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
      }

      rb.linearVelocity = Vector3.zero;
      rb.angularVelocity = Vector3.zero;
      safeMoveCharacterData.character.m_nview.GetZDO()?.SetPosition(localPosition);
      safeMoveCharacterData.character.SyncVelocity();

      var colliders = safeMoveCharacterData.character.GetComponentsInChildren<Collider>();
      foreach (var collider in colliders)
      foreach (var collider1 in PiecesController.vehicleCollidersToIgnore)
      {
        if (!collider || !collider1) continue;
        Physics.IgnoreCollision(collider, collider1, true);
      }
    }
  }

  /// <summary>
  /// Safer way to move vehicle. This will keep players in vehicle as it animates to the position.
  /// </summary>
  private static IEnumerator MoveVehicleToCreativeTarget(VehicleManager vehicleInstance, Vector3 newPosition, SafeMoveData? safeMoveData)
  {
    var movementController = vehicleInstance.MovementController;
    if (movementController == null || vehicleInstance.PiecesController == null) yield break;

    var isNearby = false;

    var timer = 0f;

    while (!isNearby && timer < 5f)
    {
      timer += Time.deltaTime;
      var currentDistance = Vector3.Distance(movementController.m_body.position, newPosition);
      var isQuaternionNear = IsQuaternionNear(movementController.m_body.rotation, Quaternion.identity, 3f);

      isNearby = currentDistance < 0.1f && isQuaternionNear;

      LoggerProvider.LogDebugDebounced($"Distance: {currentDistance} isQuaternionNear {isQuaternionNear} isNearby {isNearby}");

      if (!isNearby)
      {
        SafeSyncSafeMovePlayerData(vehicleInstance, safeMoveData);
        var lerpTimePos = currentDistance < 0.5f ? 0.15f : Time.deltaTime * positionLerp;
        var lerpTimeRot = IsQuaternionNear(movementController.m_body.rotation, Quaternion.identity, 5f) ? 0.15f : Time.deltaTime * rotationLerp;

        var lerpPosition = Vector3.Lerp(movementController.m_body.position, newPosition, lerpTimePos);
        var lerpRotation = Quaternion.Lerp(movementController.m_body.rotation, Quaternion.identity, lerpTimeRot);

        movementController.m_body.Move(lerpPosition, lerpRotation);
        movementController.zsyncTransform.SyncNow();
        yield return null;
      }
    }

    // final movement.
    if (movementController.m_body.isKinematic)
    {
      movementController.m_body.Move(newPosition, Quaternion.identity);
    }
    else
    {
      movementController.m_body.position = newPosition;
      movementController.m_body.linearVelocity = Vector3.zero;
    }

    yield return null;
    SafeSyncSafeMovePlayerData(vehicleInstance, safeMoveData);

    yield return null;
  }

  public static bool IsQuaternionNear(Quaternion a, Quaternion b, float maxAngleDegrees = 1f)
  {
    // Calculates the angle in degrees between two rotations
    var angle = Quaternion.Angle(a, b);
    return angle < maxAngleDegrees;
  }

  private static Vector3 GetCreativeModeTargetPosition(VehicleManager vehicleInstance)
  {
    if (vehicleInstance == null || vehicleInstance.MovementController == null) return Vector3.zero;

    var position = vehicleInstance.MovementController.m_body.position;
    var creativeHeightOffset = VehicleGuiMenuConfig.VehicleCreativeHeight.Value;

    return new Vector3(position.x, position.y + creativeHeightOffset, position.z);
  }

  public static void SetColliderEditMode(bool enabled, bool isManual = true)
  {
    if (isManual)
    {
      CreativeModeColliderComponent.IsManualEditMode = enabled;
    }

    if (CreativeModeColliderComponent.IsEditMode == enabled) return;
    CreativeModeColliderComponent.SetEditMode(enabled);
    Zolantris.ModUtils.Interfaces.WaterZoneServiceRegistry.Current.SetEditMode(CreativeModeColliderComponent.IsEditMode);
  }

  public static void ToggleColliderEditMode()
  {
    SetColliderEditMode(!CreativeModeColliderComponent.IsEditMode, isManual: true);
  }

  public static void DestroyCurrentVehicle()
  {
    DestroyVehicle(GetNearestVehicleManager());
  }

  public static bool DestroyVehicle(VehicleManager? targetVehicle)
  {
    if (!CanRunCheatCommand()) return false;
    if (!Player.m_localPlayer) return false;
    var vehicleToDestroy = targetVehicle != null ? targetVehicle : GetNearestVehicleManager();
    if (vehicleToDestroy == null) return false;

    if (!VehicleDeletionRPC.RequestForceDestroyVehicle(vehicleToDestroy))
    {
      LoggerProvider.LogWarning("Failed to destroy vehicle.");
      return false;
    }

    LoggerProvider.LogMessage("Completed destroy vehicle command.");
    return true;
  }

  private static int _pendingSelfDestructVehicleId;
  private static float _pendingSelfDestructExpiresAt;

  /// <summary>
  /// GUI-only self-destruct action for Rail Vehicles.
  /// Any player may self-destruct a rail vehicle at or below the configured piece
  /// threshold; above that threshold it is admin-only and requires a 2-step warning confirmation.
  /// </summary>
  public static void SelfDestructCurrentVehicle()
  {
    if (!Player.m_localPlayer) return;
    var closestVehicle = GetNearestVehicleManager();
    if (closestVehicle == null || closestVehicle.PiecesController == null)
    {
      Player.m_localPlayer.Message(MessageHud.MessageType.Center, "No nearby Rail Vehicle found.");
      return;
    }

    var pieceCount = closestVehicle.PiecesController.GetPieceCount();
    var maxPlayerPieces = Zolantris.ModUtils.Interfaces.RailServiceRegistry.Current.MaxSelfDestructPlayerPieces;
    var isAdmin = SynchronizationManagerAdminProvider.Instance.IsLocalPlayerAdmin() ||
                  (ZNet.instance != null && ZNet.instance.IsServer());

    var check = SharedScripts.RailSystem.RailSelfDestructPolicy.Evaluate(
      closestVehicle.IsRailVehicle,
      pieceCount,
      isAdmin,
      maxPlayerPieces);

    if (check == SharedScripts.RailSystem.RailSelfDestructCheckResult.NotARailVehicle)
    {
      Player.m_localPlayer.Message(
        MessageHud.MessageType.Center,
        "Self-Destruct is only available for Rail Vehicles.");
      return;
    }

    if (check == SharedScripts.RailSystem.RailSelfDestructCheckResult.AdminRequiredForManyPieces)
    {
      Player.m_localPlayer.Message(
        MessageHud.MessageType.Center,
        $"Admin required to self-destruct a Rail Vehicle with more than {maxPlayerPieces} pieces ({pieceCount} pieces).");
      return;
    }

    if (SharedScripts.RailSystem.RailSelfDestructPolicy.ShouldShowManyPiecesWarning(pieceCount, maxPlayerPieces))
    {
      var vehicleId = closestVehicle.PersistentZdoId;
      if (_pendingSelfDestructVehicleId != vehicleId || Time.unscaledTime > _pendingSelfDestructExpiresAt)
      {
        _pendingSelfDestructVehicleId = vehicleId;
        _pendingSelfDestructExpiresAt = Time.unscaledTime + 10f;
        Player.m_localPlayer.Message(
          MessageHud.MessageType.Center,
          SharedScripts.RailSystem.RailSelfDestructPolicy.FormatWarningMessage(pieceCount));
        return;
      }

      _pendingSelfDestructVehicleId = 0;
      _pendingSelfDestructExpiresAt = 0f;
    }

    VehicleSelfDestructController.StartSelfDestruct(closestVehicle);
  }

  public static void ClearAllVehicleBoundaryChunks()
  {
    if (!Player.m_localPlayer) return;
    var closestVehicle = GetNearestVehicleManager();
    if (closestVehicle == null || closestVehicle.PiecesController == null) return;
    closestVehicle.PiecesController.ClearAllBoundaryChunkData();
  }

  /// <summary>
  /// Clamps the Y position of a vehicle's ZDO to [minHeight, maxHeight].
  /// </summary>
  /// <returns>True if the position was changed, false if already within range or the ZDO was invalid.</returns>
  public static bool ClampVehicleZdoToSafeHeight(ZDO vehicleZdo, ZNetView? activeNetView, float minHeight, float maxHeight)
  {
    if (!vehicleZdo.IsValid()) return false;
    var currentPos = vehicleZdo.GetPosition();

    var groundLevel = ZoneSystem.instance.GetGroundHeight(currentPos);
    var waterLevel = ZoneSystem.instance.m_waterLevel;

    var minGroundOrWaterHeight = Mathf.Max(groundLevel, waterLevel);

    var minGroundOrWaterOrClampedHeight = Mathf.Max(minGroundOrWaterHeight, minHeight);
    var maxGroundOrWaterOrClampedHeight = Mathf.Max(minGroundOrWaterHeight, maxHeight);

    Logger.LogDebug($"Clamping vehicle ZDO Y position. groundHeight {groundLevel}; waterLevel {waterLevel}; minHeight {minHeight}; maxHeight {maxHeight}. Got (min): minGroundOrWaterOrClampedHeight {minGroundOrWaterOrClampedHeight} (max): maxGroundOrWaterOrClampedHeight {maxGroundOrWaterOrClampedHeight}");

    var clampedY = Mathf.Clamp(currentPos.y, minGroundOrWaterOrClampedHeight, maxGroundOrWaterOrClampedHeight);
    if (Mathf.Approximately(clampedY, currentPos.y)) return false;

    var newCoordinates = new Vector3(currentPos.x, clampedY, currentPos.z);

    // EG player is rendering it currently
    if (activeNetView != null)
    {
      activeNetView.ClaimOwnership();
      activeNetView.transform.position = newCoordinates;
      if (activeNetView.m_body)
      {
        activeNetView.m_body.position = newCoordinates;
      }
    }

    vehicleZdo.SetPosition(newCoordinates);
    Logger.LogInfo(
      $"[{VehicleCommandArgs.fixAllVehiclePositions}] Vehicle ZDO {vehicleZdo.m_uid}: clamped Y from {currentPos.y:F2} to {clampedY:F2}.");
    return true;
  }

  /// <summary>
  /// Repairs a single vehicle: optionally clamps its ZDO Y position then force-syncs all its pieces.
  /// </summary>
  /// <returns>True if the vehicle height was clamped, false otherwise.</returns>
  public static bool FixVehiclePosition(int persistentZdoId, float? minHeight, float? maxHeight)
  {
    VehiclePiecesController.ActiveInstances.TryGetValue(persistentZdoId, out var activeController);

    var vehicleZdo = ZdoWatcher.ZdoWatchController.Instance.GetZdo(persistentZdoId);

    var activeNv = ZNetScene.instance.FindInstance(vehicleZdo);

    var wasClamped = false;
    if (minHeight.HasValue && maxHeight.HasValue && vehicleZdo != null)
      wasClamped = ClampVehicleZdoToSafeHeight(vehicleZdo, activeNv, minHeight.Value, maxHeight.Value);

    var vehicleZNetView = ZNetScene.instance.FindInstance(vehicleZdo);

    if (vehicleZdo != null && vehicleZNetView != null && VehiclePiecesController.m_allPieces.TryGetValue(persistentZdoId, out var zdoPieces))
    {
      VehiclePiecesController.SyncAllPrefabsToVehiclePosition(vehicleZNetView, persistentZdoId, zdoPieces);
    }

    return wasClamped;
  }

  /// <summary>
  /// Iterates all tracked vehicles and fixs each one via <see cref="FixVehiclePosition"/>.
  /// <para>
  /// Optional args: [minHeight] [maxHeight]
  /// When both are provided the vehicle ZDO Y position is clamped to [minHeight, maxHeight] before
  /// syncing its pieces. If only one or neither value is supplied the height constraint is skipped.
  /// </para>
  /// </summary>
  public static void RepairAllVehiclePositions(string[]? args)
  {
    if (!SynchronizationManagerAdminProvider.Instance.IsLocalPlayerAdmin())
    {
      Logger.LogMessage(
        "User must be an admin to run this command.");
      return;
    }

    var minHeight = 30f;
    var maxHeight = 3000f;


    if (args != null && args.Length >= 2)
    {
      try
      {
        if (float.TryParse(args[0], out var parsedMin) && float.TryParse(args[1], out var parsedMax))
        {
          minHeight = parsedMin;
          maxHeight = parsedMax;
        }
        else
        {
          Logger.LogMessage(
            $"[{VehicleCommandArgs.fixAllVehiclePositions}] Using default minHeight {minHeight} and maxHeight {maxHeight}. As no args were provided. Please use <command> <minHeight> <maxHeight> if you need to spawn the vehicle higher than these defaults on top of automatic ground/water checks.");
        }
      }
      catch (Exception e)
      {
        LoggerProvider.LogError(e.Message);
      }
    }

    var allPieces = VehiclePiecesController.m_allPieces;
    if (allPieces == null || allPieces.Count == 0)
    {
      Logger.LogMessage($"[{VehicleCommandArgs.fixAllVehiclePositions}] No vehicles found in m_allPieces.");
      return;
    }

    var fixedCount = 0;
    var clampedCount = 0;

    foreach (var kvp in allPieces)
    {
      if (FixVehiclePosition(kvp.Key, minHeight, maxHeight))
        clampedCount++;
      fixedCount++;
    }

    Logger.LogMessage(
      $"[{VehicleCommandArgs.fixAllVehiclePositions}] Repaired {fixedCount} vehicle(s). " +
      $"Height clamped [{minHeight:F2}, {maxHeight:F2}]: {clampedCount} vehicle(s) adjusted.");
  }

  /// <summary>
  /// Repairs all vehicles within a horizontal radius around the player.
  /// Uses X/Z distance only (height is ignored).
  /// <para>
  /// Optional args: [radiusX] [radiusZ] [minHeight] [maxHeight]
  /// Defaults to radiusX=250, radiusZ=250 if not provided.
  /// When minHeight and maxHeight are provided, the vehicle ZDO Y position is clamped
  /// before syncing its pieces.
  /// </para>
  /// </summary>
  public static void FixNearbyVehiclePositions(string[]? args)
  {
    if (Player.m_localPlayer == null)
    {
      Logger.LogMessage("No player found. Cannot determine nearby vehicles.");
      return;
    }

    var playerPos = Player.m_localPlayer.transform.position;
    var radiusX = 250f;
    var radiusZ = 250f;
    float? minHeight = null;
    float? maxHeight = null;

    if (args != null && args.Length > 0)
    {
      // Parse radiusX
      if (float.TryParse(args[0], out var parsedRadiusX))
        radiusX = Mathf.Clamp(parsedRadiusX, 15f, 250f);

      // Parse radiusZ
      if (args.Length > 1 && float.TryParse(args[1], out var parsedRadiusZ))
        radiusZ = Mathf.Clamp(parsedRadiusZ, 15f, 250f);

      // Parse minHeight and maxHeight
      if (args.Length > 2 && float.TryParse(args[2], out var parsedMin))
        minHeight = parsedMin;

      if (args.Length > 3 && float.TryParse(args[3], out var parsedMax))
        maxHeight = parsedMax;
    }

    var allPieces = VehiclePiecesController.m_allPieces;
    if (allPieces == null || allPieces.Count == 0)
    {
      Logger.LogMessage($"[{VehicleCommandArgs.fixNearbyVehiclePositions}] No vehicles found in m_allPieces.");
      return;
    }

    var fixedCount = 0;
    var clampedCount = 0;

    foreach (var kvp in allPieces)
    {
      var vehicleZdo = ZdoWatcher.ZdoWatchController.Instance.GetZdo(kvp.Key);
      if (vehicleZdo == null) continue;

      var vehiclePos = vehicleZdo.GetPosition();
      var dx = playerPos.x - vehiclePos.x;
      var dz = playerPos.z - vehiclePos.z;

      // Check if within horizontal radius (X/Z only, ignore Y)
      if (dx * dx <= radiusX * radiusX && dz * dz <= radiusZ * radiusZ)
      {
        FixVehiclePosition(kvp.Key, minHeight, maxHeight);
        if (minHeight.HasValue && maxHeight.HasValue)
        {
          clampedCount++;
        }
        fixedCount++;
      }
    }

    Logger.LogMessage(
      $"[{VehicleCommandArgs.fixNearbyVehiclePositions}] Repaired {fixedCount} vehicle(s) within radius X:{radiusX:F1}, Z:{radiusZ:F1}. " +
      $"Height clamped: {clampedCount} vehicle(s)." +
      (fixedCount == 0 ? " To fix ALL vehicles on the map, use: vehicle fixAllVehiclePositions" : ""));
  }

  public static void VehicleRecenter()
  {
    if (!Player.m_localPlayer)
    {
      Logger.LogWarning("Player does not exist, cannot run recenter command.");
      return;
    }

    var closestVehicle = GetNearestVehicleManager();
    if (closestVehicle == null || closestVehicle.PiecesController == null)
    {
      Logger.LogWarning("No vehicle nearby to recenter.");
      return;
    }

    var piecesController = closestVehicle.PiecesController;
    if (!piecesController.m_nview || !piecesController.m_nview.IsValid())
    {
      Logger.LogWarning("Vehicle network view is not valid.");
      return;
    }

    if (!piecesController.m_nview.IsOwner())
    {
      Logger.LogWarning("You must be the owner of the vehicle to recenter it.");
      return;
    }

    piecesController.ManualRecenterVehicleOrigin();
    Logger.LogMessage("Vehicle recenter initiated. Check logs for details.");
  }

  public override List<string> CommandOptionList()
  {
    return VehicleCommandDefinitions
      .Where(x => !x.IsDebugOnly)
      .Select(x => x.CommandName)
      .ToList();
  }
  public override string Name => "vehicle";
}
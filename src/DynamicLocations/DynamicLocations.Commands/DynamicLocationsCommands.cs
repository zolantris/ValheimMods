using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text;
using DynamicLocations.Constants;
using DynamicLocations.Controllers;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;
using ZdoWatcher;
using Logger = Jotunn.Logger;

namespace DynamicLocations.Commands;

public interface IDynamicLocationsCommandHost
{
  bool HasPlayer { get; }
  bool HasSpawnController { get; }
  Vector3 PlayerPosition { get; }
  int? GetStoredLogoutPersistentId();
  Vector3 GetStoredLogoutOffset();
  ZDO? GetParentTargetZdo();
  ZDO? GetZdoByPersistentId(int persistentId);
  bool SyncLogoutPoint(ZDO zdo);
  void MoveTo(LocationVariation locationVariation);
  void ListAllKeys();
  void RemoveAllDynamicLocationKeys();
  void RemoveLogout();
  void LogMessage(string message);
}

internal sealed class UnityDynamicLocationsCommandHost : IDynamicLocationsCommandHost
{
  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer singleton.")]
  public bool HasPlayer => Player.m_localPlayer != null;

  [ExcludeFromCodeCoverage(Justification = "Reads PlayerSpawnController.Instance singleton.")]
  public bool HasSpawnController => PlayerSpawnController.Instance != null;

  public Vector3 PlayerPosition => GetPlayerPosition();

  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer singleton.")]
  private static Vector3 GetPlayerPosition() =>
    Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;

  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer singleton.")]
  public int? GetStoredLogoutPersistentId() =>
    LocationController.GetZdoFromStore(LocationVariation.Logout, Player.m_localPlayer);

  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer singleton.")]
  public Vector3 GetStoredLogoutOffset() =>
    LocationController.GetOffset(LocationVariation.Logout, Player.m_localPlayer);

  [ExcludeFromCodeCoverage(Justification = "Reads Valheim Player.m_localPlayer and ZNetView hierarchy.")]
  public ZDO? GetParentTargetZdo()
  {
    var localPlayer = Player.m_localPlayer;
    if (localPlayer == null || localPlayer.transform.parent == null) return null;
    var parentView = localPlayer.transform.parent.GetComponentInParent<ZNetView>();
    if (parentView == null || !parentView.IsValid()) return null;
    return parentView.GetZDO();
  }

  [ExcludeFromCodeCoverage(Justification = "Reads ZdoWatchController.Instance singleton.")]
  public ZDO? GetZdoByPersistentId(int persistentId) =>
    ZdoWatchController.Instance != null ? ZdoWatchController.Instance.GetZdo(persistentId) : null;

  [ExcludeFromCodeCoverage(Justification = "Calls PlayerSpawnController.Instance singleton.")]
  public bool SyncLogoutPoint(ZDO zdo) =>
    PlayerSpawnController.Instance != null && PlayerSpawnController.Instance.SyncLogoutPoint(zdo);

  [ExcludeFromCodeCoverage(Justification = "Calls PlayerSpawnController.Instance singleton.")]
  public void MoveTo(LocationVariation locationVariation) =>
    PlayerSpawnController.Instance?.DEBUG_MoveTo(locationVariation);

  [ExcludeFromCodeCoverage(Justification = "Calls LocationController static singleton.")]
  public void ListAllKeys() => LocationController.DEBUGCOMMAND_ListAllKeys();

  [ExcludeFromCodeCoverage(Justification = "Calls LocationController static singleton.")]
  public void RemoveAllDynamicLocationKeys() => LocationController.DEBUG_RemoveAllDynamicLocationKeys();

  [ExcludeFromCodeCoverage(Justification = "Calls LocationController static singleton.")]
  public void RemoveLogout() => LocationController.DEBUGCOMMAND_RemoveLogout();

  [ExcludeFromCodeCoverage(Justification = "Calls Jotunn.Logger.LogMessage.")]
  public void LogMessage(string message) => Logger.LogMessage(message);
}

public class KeyValueSerializer
{
  public static string Serialize(object obj, int indentLevel = 0)
  {
    if (obj == null) return string.Empty;

    var sb = new StringBuilder();
    var indent =
      new string(' ', indentLevel * 4); // 4 spaces per indentation level

    var type = obj.GetType();
    var properties =
      type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
    var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);

    foreach (var prop in properties)
    {
      var value = prop.GetValue(obj);
      SerializeValue(sb, prop.Name, value, indent, indentLevel);
    }

    foreach (var field in fields)
    {
      var value = field.GetValue(obj);
      SerializeValue(sb, field.Name, value, indent, indentLevel);
    }

    return sb.ToString();
  }

  private static void SerializeValue(StringBuilder sb, string name,
    object value, string indent, int indentLevel)
  {
    if (value == null)
    {
      sb.AppendLine($"{indent}{name}: null");
    }
    else if (value is string || value.GetType().IsPrimitive) // Basic types
    {
      sb.AppendLine($"{indent}{name}: {value}");
    }
    else if (value is IEnumerable enumerable) // Collection types
    {
      sb.AppendLine($"{indent}{name}:");
      foreach (var item in enumerable)
      {
        SerializeValue(sb, "- Item", item, indent + "  ", indentLevel + 1);
      }
    }
    else // Complex types (nested objects)
    {
      sb.AppendLine($"{indent}{name}:");
      sb.Append(Serialize(value, indentLevel + 1));
    }
  }
}

public static class DynamicLocationsCommandsCore
{
  public const string RootCommandName = "dynamic-locations";
  public const string ListAllKeysName = "list-all-keys";
  public const string ModIntegrationsName = "mod-integrations";
  public const string MoveToName = "move-to";
  public const string AddLogoutPointName = "add-logout-point";
  public const string MoveToLogoutPointName = "move-to-logout-point";
  public const string PlayerClearAllCommand = "playerClearAll";
  public const string PlayerClearLogoutCommand = "playerClearLogout";
  public const string HelpCommand = "help";

  private const string Indent = "\n-  ";

  public const string ListAllKeysHelp = "list all keys";
  public const string ModIntegrationsHelp =
    $"Lists all mods using this plugin, e.g. ValheimRaft/Vehicles. {Indent}Name + version will be output only.{Indent}To see everything add -v will output the whole object per integration.";
  public const string MoveToHelp = "Moves to logout point. Requires Admin privileges";
  public const string AddLogoutPointHelp =
    "Sets the logout point to the player's current parent ZNetView ZDO, onboard integration target, or the specified <persistentId> if provided.";
  public const string MoveToLogoutPointHelp =
    "Logs the stored logout point diagnostics and moves the player to the logout point.";

  public static readonly List<string> ModIntegrationsOptions = ["-v"];
  public static readonly List<string> MoveToOptions =
  [
    LocationVariationUtils.LogoutString,
    LocationVariationUtils.SpawnString,
  ];

  public static readonly List<string> RootCommandOptions =
  [
    ListAllKeysName,
    AddLogoutPointName,
    MoveToLogoutPointName,
    MoveToName,
    ModIntegrationsName,
    PlayerClearLogoutCommand,
    PlayerClearAllCommand,
  ];

  private static string FormatCommand(string? command) =>
    command == null ? "" : $"<{command}>:";

  private static string FormatCommand(string command, List<string>? args,
    string description) =>
    $"<{command}>: {string.Join("", args?.Select(arg => $" {FormatCommand(arg)}") ?? Array.Empty<string>())} {description}";

  public static string GetHelpText() =>
    string.Join("\n", "DynamicLocationsCLI Mod CLI: ",
      $"{FormatCommand(PlayerClearLogoutCommand)} removes logout for the current world, will not change other worlds",
      $"{FormatCommand(PlayerClearAllCommand)} clears all dynamicLogin and dynamicSpawn points for a player for the corresponding world",
      FormatCommand(AddLogoutPointName, null, AddLogoutPointHelp),
      FormatCommand(MoveToLogoutPointName, null, MoveToLogoutPointHelp),
      FormatCommand(MoveToName, MoveToOptions, MoveToHelp),
      FormatCommand(ListAllKeysName, null, ListAllKeysHelp),
      FormatCommand(ModIntegrationsName, ModIntegrationsOptions, ModIntegrationsHelp));

  private enum CommandsEnum
  {
    Help,
    AddLogoutPoint,
    MoveToLogoutPoint,
    MoveToLocation,
    ClearAll,
    ClearLogout,
    ListAllKeys,
    ListIntegrations,
  }

  private static CommandsEnum? GetCommandArg(string commandString)
  {
    return commandString switch
    {
      ModIntegrationsName => CommandsEnum.ListIntegrations,
      ListAllKeysName => CommandsEnum.ListAllKeys,
      AddLogoutPointName => CommandsEnum.AddLogoutPoint,
      MoveToLogoutPointName => CommandsEnum.MoveToLogoutPoint,
      MoveToName => CommandsEnum.MoveToLocation,
      PlayerClearAllCommand => CommandsEnum.ClearAll,
      PlayerClearLogoutCommand => CommandsEnum.ClearLogout,
      HelpCommand => CommandsEnum.Help,
      _ => null
    };
  }

  private static bool IsVerboseFlag(string arg) =>
    arg is "-v" or "-verbose" or "--verbose";

  public static void Run(string[] args, IDynamicLocationsCommandHost host)
  {
    if (args.Length == 0) return;

    var commandString = args[0] ?? "";
    if (commandString == "")
    {
      host.LogMessage("Must provide a argument for a command. Please run help for more information.");
      return;
    }

    var commandArg = GetCommandArg(commandString);
    if (commandArg == null)
    {
      host.LogMessage($"Command {commandString} not recognized. Please run help for more information.");
      return;
    }

    var nextArgs = args.Length > 1 ? args.Skip(1).ToArray() : [];

    switch (commandArg)
    {
      case CommandsEnum.ClearAll:
        RunPlayerClearAll(nextArgs, host);
        break;
      case CommandsEnum.ClearLogout:
        host.RemoveLogout();
        break;
      case CommandsEnum.ListAllKeys:
        host.ListAllKeys();
        break;
      case CommandsEnum.ListIntegrations:
        RunModIntegrations(nextArgs, host);
        break;
      case CommandsEnum.Help:
        host.LogMessage(GetHelpText());
        break;
      case CommandsEnum.AddLogoutPoint:
        RunAddLogoutPoint(nextArgs, host);
        break;
      case CommandsEnum.MoveToLogoutPoint:
        RunMoveToLogoutPoint(host);
        break;
      case CommandsEnum.MoveToLocation:
        RunMoveTo(nextArgs, host);
        break;
    }
  }

  public static void RunPlayerClearAll(string[] args, IDynamicLocationsCommandHost host)
  {
    if (args.Length == 0)
    {
      host.RemoveAllDynamicLocationKeys();
    }
  }

  public static void RunModIntegrations(string[] args, IDynamicLocationsCommandHost host)
  {
    var isVerbose = args.Length > 0 && IsVerboseFlag(args[0]);
    host.LogMessage("Listing all integrations by order");
    var index = 1;
    foreach (var dynamicLoginIntegration in LoginAPIController.loginIntegrationsByPriority)
    {
      if (isVerbose)
      {
        host.LogMessage(KeyValueSerializer.Serialize(dynamicLoginIntegration));
      }
      else
      {
        host.LogMessage(
          $"[LoginIntegration]: [index: {index}] -> ModName: {dynamicLoginIntegration.Name} ModVersion {dynamicLoginIntegration.Version}, priority {dynamicLoginIntegration.Priority}, guid: {dynamicLoginIntegration.Guid}");
      }

      index++;
    }
  }

  public static void RunMoveTo(string[] args, IDynamicLocationsCommandHost host)
  {
    if (args.Length == 0)
    {
      host.LogMessage($"Requires an argument of {string.Join(",", MoveToOptions.ToArray())}");
      return;
    }

    var firstArg = args[0];
    var locationType = LocationVariationUtils.ToLocationVaration(firstArg);
    if (locationType == null)
    {
      host.LogMessage($"Invalid input {firstArg}");
      return;
    }

    host.MoveTo(locationType.Value);
  }

  public static ZDO? ResolveLogoutTargetFromIntegrations()
  {
    foreach (var loginIntegration in LoginAPIController.loginIntegrationsByPriority)
    {
      if (loginIntegration == null) continue;
      var zdo = loginIntegration.GetCurrentLogoutTargetZdo();
      if (zdo != null) return zdo;
    }

    return null;
  }

  public static void RunAddLogoutPoint(string[] args, IDynamicLocationsCommandHost host)
  {
    if (!host.HasPlayer)
    {
      host.LogMessage("[DynamicLocations] No local player found; cannot add logout point.");
      return;
    }

    if (!host.HasSpawnController)
    {
      host.LogMessage("[DynamicLocations] PlayerSpawnController.Instance is null; cannot add logout point.");
      return;
    }

    ZDO? targetZdo;
    if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
    {
      if (!int.TryParse(args[0], out var persistentId))
      {
        host.LogMessage($"[DynamicLocations] Invalid persistent ID '{args[0]}'. Usage: dynamic-locations add-logout-point [persistentId]");
        return;
      }

      targetZdo = host.GetZdoByPersistentId(persistentId);
      if (targetZdo == null)
      {
        host.LogMessage($"[DynamicLocations] No ZDO found for persistent ID {persistentId}.");
        return;
      }
    }
    else
    {
      targetZdo = host.GetParentTargetZdo() ?? ResolveLogoutTargetFromIntegrations();
      if (targetZdo == null)
      {
        host.LogMessage("[DynamicLocations] Player is not parented to a valid ZNetView or onboard a registered integration target. Stand on a vehicle or pass a persistent ID: dynamic-locations add-logout-point <persistentId>");
        return;
      }
    }

    var synced = host.SyncLogoutPoint(targetZdo);
    var storedId = host.GetStoredLogoutPersistentId();
    var storedOffset = host.GetStoredLogoutOffset();
    host.LogMessage(
      $"[DynamicLocations] add-logout-point synced={synced} uid={targetZdo.m_uid} prefab={targetZdo.GetPrefab()} pos={targetZdo.GetPosition()} storedId={storedId?.ToString() ?? "null"} offset={storedOffset} playerPos={host.PlayerPosition}");
  }

  public static void RunMoveToLogoutPoint(IDynamicLocationsCommandHost host)
  {
    if (!host.HasSpawnController)
    {
      host.LogMessage("[DynamicLocations] PlayerSpawnController.Instance is null; cannot move to logout point.");
      return;
    }

    var storedId = host.GetStoredLogoutPersistentId();
    var storedOffset = host.GetStoredLogoutOffset();
    host.LogMessage(
      $"[DynamicLocations] move-to-logout-point storedId={storedId?.ToString() ?? "null"} offset={storedOffset} playerPos={host.PlayerPosition}");
    host.MoveTo(LocationVariation.Logout);
  }
}

public class ListAllKeysCommand : ConsoleCommand
{
  [ExcludeFromCodeCoverage(Justification = "Jotunn ConsoleCommand adapter; logic tested via DynamicLocationsCommandsCore.")]
  public override void Run(string[] args) => DynamicLocationsCommands.CommandHost.ListAllKeys();

  public override string Name => DynamicLocationsCommandsCore.ListAllKeysName;
  public override string Help { get; } = DynamicLocationsCommandsCore.ListAllKeysHelp;
}

public class ModIntegrationsCommand : ConsoleCommand
{
  [ExcludeFromCodeCoverage(Justification = "Jotunn ConsoleCommand adapter; logic tested via DynamicLocationsCommandsCore.")]
  public override void Run(string[] args) =>
    DynamicLocationsCommandsCore.RunModIntegrations(args, DynamicLocationsCommands.CommandHost);

  public override List<string> CommandOptionList() => DynamicLocationsCommandsCore.ModIntegrationsOptions;
  public override string Name => DynamicLocationsCommandsCore.ModIntegrationsName;
  public override string Help { get; } = DynamicLocationsCommandsCore.ModIntegrationsHelp;
}

public class MoveToCommand : ConsoleCommand
{
  [ExcludeFromCodeCoverage(Justification = "Jotunn ConsoleCommand adapter; logic tested via DynamicLocationsCommandsCore.")]
  public override void Run(string[] args) =>
    DynamicLocationsCommandsCore.RunMoveTo(args, DynamicLocationsCommands.CommandHost);

  public override List<string> CommandOptionList() => DynamicLocationsCommandsCore.MoveToOptions;
  public override bool IsCheat => true;
  public override string Name => DynamicLocationsCommandsCore.MoveToName;
  public override string Help { get; } = DynamicLocationsCommandsCore.MoveToHelp;
}

public class AddLogoutPointCommand : ConsoleCommand
{
  [ExcludeFromCodeCoverage(Justification = "Jotunn ConsoleCommand adapter; logic tested via DynamicLocationsCommandsCore.")]
  public override void Run(string[] args) =>
    DynamicLocationsCommandsCore.RunAddLogoutPoint(args, DynamicLocationsCommands.CommandHost);

  public override string Name => DynamicLocationsCommandsCore.AddLogoutPointName;
  public override string Help { get; } = DynamicLocationsCommandsCore.AddLogoutPointHelp;
}

public class MoveToLogoutPointCommand : ConsoleCommand
{
  [ExcludeFromCodeCoverage(Justification = "Jotunn ConsoleCommand adapter; logic tested via DynamicLocationsCommandsCore.")]
  public override void Run(string[] args) =>
    DynamicLocationsCommandsCore.RunMoveToLogoutPoint(DynamicLocationsCommands.CommandHost);

  public override bool IsCheat => true;
  public override string Name => DynamicLocationsCommandsCore.MoveToLogoutPointName;
  public override string Help { get; } = DynamicLocationsCommandsCore.MoveToLogoutPointHelp;
}

/// <summary>
/// This is a JotunnCommand embedder. It embeds the commands within here. Though due to this it might not properly validate args run.
/// </summary>
public class DynamicLocationsCommands : ConsoleCommand
{
  internal static IDynamicLocationsCommandHost CommandHost = new UnityDynamicLocationsCommandHost();

  public override string Help => DynamicLocationsCommandsCore.GetHelpText();

  [ExcludeFromCodeCoverage(Justification = "Jotunn ConsoleCommand adapter; logic tested via DynamicLocationsCommandsCore.")]
  public override void Run(string[] args) => DynamicLocationsCommandsCore.Run(args, CommandHost);

  [ExcludeFromCodeCoverage(Justification = "Reads Jotunn SynchronizationManager.Instance singleton.")]
  private bool IsAdmin()
  {
    if (!SynchronizationManager.Instance.PlayerIsAdmin)
    {
      CommandHost.LogMessage("Player is not admin, must be admin to run this command");
      return false;
    }

    return true;
  }

  public static void PlayerClearAll(string[] args) =>
    DynamicLocationsCommandsCore.RunPlayerClearAll(args, CommandHost);

  public void PlayerListAllDynamicLocationKeys() => CommandHost.ListAllKeys();

  public static void PlayerClearLogout() => CommandHost.RemoveLogout();

  public override List<string> CommandOptionList() => DynamicLocationsCommandsCore.RootCommandOptions;

  public override string Name => DynamicLocationsCommandsCore.RootCommandName;
}

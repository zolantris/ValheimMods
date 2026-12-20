using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace MultiPeer;

public static class MultiPeerConfig
{
  private const string SectionGeneral = "General";
  private const string SectionClient = "Client";
  public const string ConfigFileName = "zolantris.valheim.multipeer.cfg";
  public const string AdminPolicyFileName = "zolantris.MultiPeer.Admins.cfg";

  public static bool Enabled { get; private set; }
  public static bool FakePeer { get; private set; }
  public static long FakePeerId { get; private set; }
  public static int TimeoutSeconds { get; private set; } = 90;
  public static bool IsAdmin { get; private set; }
  public static bool ServerPeerPolicyEnabled { get; private set; }

  [ExcludeFromCodeCoverage( /* Justification = "BepInEx ConfigFile binding adapter; environment parsing and validation are covered through MultiPeerRuntimeRules." */)]
  public static void Initialize(ManualLogSource logger)
  {
    var config = new ConfigFile(Path.Combine(Paths.ConfigPath, ConfigFileName), false);
    var enabled = config.Bind(
      SectionGeneral,
      "Enabled",
      false,
      "Enable MultiPeer identity and debugger networking support.");
    var fakePeer = config.Bind(
      SectionClient,
      "FakePeer",
      false,
      "Replace this client's Valheim session identity with FakePeerId.");
    var fakePeerId = config.Bind(
      SectionClient,
      "FakePeerId",
      0L,
      "Per-process fake Valheim peer ID. Must be non-zero when FakePeer is enabled.");
    var timeoutSeconds = config.Bind(
      SectionGeneral,
      "TimeoutSeconds",
      90,
      new ConfigDescription(
        "Debugger-safe client/server network timeout.",
        new AcceptableValueRange<int>(5, 600)));
    var debuggerSafeTimeout = config.Bind(
      SectionGeneral,
      "DebuggerSafeTimeout",
      false,
      "Extend Valheim connector and RPC timeout values for debugger pauses.");
    var isAdmin = config.Bind(
      SectionClient,
      "IsAdmin",
      false,
      "Client-side display policy for this MultiPeer process.");

    Enabled = MultiPeerRuntimeRules.ParseBoolean(
      Environment.GetEnvironmentVariable("VALHEIM_MULTI_PEER_ENABLED"),
      enabled.Value);
    FakePeer = MultiPeerRuntimeRules.ParseBoolean(
      Environment.GetEnvironmentVariable("VALHEIM_MULTI_PEER_FAKE_PEER"),
      fakePeer.Value);
    FakePeerId = MultiPeerRuntimeRules.ParseLong(
      Environment.GetEnvironmentVariable("VALHEIM_MULTI_PEER_FAKE_PEER_ID"),
      fakePeerId.Value);
    TimeoutSeconds = MultiPeerRuntimeRules.ValidateTimeout(
      MultiPeerRuntimeRules.ParseInt(
        Environment.GetEnvironmentVariable("VALHEIM_MULTI_PEER_TIMEOUT_SECONDS"),
        timeoutSeconds.Value));

    MultiPeerRuntimeRules.ValidateFakePeerId(Enabled, FakePeer, FakePeerId);
    IsAdmin = MultiPeerRuntimeRules.ParseBoolean(
      Environment.GetEnvironmentVariable("VALHEIM_MULTI_PEER_ADMIN"),
      isAdmin.Value);

    var applyTimeout = MultiPeerRuntimeRules.ParseBoolean(
      Environment.GetEnvironmentVariable("VALHEIM_MULTI_PEER_DEBUGGER_TIMEOUT"),
      debuggerSafeTimeout.Value);
    if (applyTimeout) ApplyDebuggerTimeout(TimeoutSeconds, logger);
    LoadServerPeerPolicies(logger);
    logger.LogInfo(
      $"MultiPeer identity: enabled={Enabled}, fakePeer={FakePeer}, " +
      $"peerId={FakePeerId}, timeout={TimeoutSeconds}s.");
  }

  [ExcludeFromCodeCoverage( /* Justification = "BepInEx file binding adapter for dedicated server policy." */)]
  private static void LoadServerPeerPolicies(ManualLogSource logger)
  {
    ServerPeerPolicyEnabled = false;
    var policy = new ConfigFile(
      Path.Combine(Paths.ConfigPath, AdminPolicyFileName),
      false);
    var enabled = policy.Bind("Policy", "Enabled", false);
    if (!enabled.Value) return;
    for (var index = 1; index <= 10; index++)
    {
      var section = $"Peer{index}";
      var platformId = policy.Bind(section, "PlatformId", "").Value;
      var character = policy.Bind(section, "Character", "").Value;
      var peerId = policy.Bind(section, "PeerId", 0L).Value;
      var admin = policy.Bind(section, "IsAdmin", false).Value;
      if (peerId == 0 || string.IsNullOrWhiteSpace(character)) continue;
      PeerPolicies[MultiPeerAdminRules.Key(platformId, character)] =
        admin;
    }
    ServerPeerPolicyEnabled = PeerPolicies.Count > 0;
    logger.LogInfo($"Loaded {PeerPolicies.Count} MultiPeer server authorization entries.");
  }

  private static readonly Dictionary<string, bool> PeerPolicies = new();

  [ExcludeFromCodeCoverage( /* Justification = "Thin Valheim ZNetPeer adapter; permission lookup logic is covered through MultiPeerAdminRules." */)]
  public static bool TryGetServerPermission(
    ZNetPeer peer,
    out bool isAdmin)
  {
    isAdmin = false;
    if (!ServerPeerPolicyEnabled ||
        peer == null) return false;
    return MultiPeerAdminRules.TryGetPermission(
      PeerPolicies,
      peer.m_socket.GetHostName(),
      peer.m_playerName,
      out isAdmin);
  }

  [ExcludeFromCodeCoverage( /* Justification = "Thin adapter that invokes native Valheim ZRpc timeout behavior." */)]
  private static void ApplyDebuggerTimeout(int timeoutSeconds, ManualLogSource logger)
  {
    ZRpc.SetLongTimeout(true);
    SetStaticFloat(typeof(ZRpc), "m_timeout", timeoutSeconds, logger);
    SetStaticFloat(typeof(ZConnector), "m_timeout", timeoutSeconds, logger);
    SetStaticFloat(typeof(ZConnector2), "m_timeout", timeoutSeconds, logger);
    logger.LogInfo($"MultiPeer debugger-safe network timeout set to {timeoutSeconds} seconds.");
  }

  [ExcludeFromCodeCoverage( /* Justification = "Reflection adapter for private Valheim networking fields; missing fields are handled defensively." */)]
  private static void SetStaticFloat(
    Type owner,
    string fieldName,
    int value,
    ManualLogSource logger)
  {
    var field = AccessTools.Field(owner, fieldName);
    if (field == null)
    {
      logger.LogWarning($"Valheim networking field {owner.Name}.{fieldName} was not found.");
      return;
    }

    field.SetValue(null, (float)value);
  }
}

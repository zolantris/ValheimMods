#!/usr/bin/env node

import { execFileSync, spawn, spawnSync } from "node:child_process";
import crypto from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { Command } from "commander";
import { Listr } from "listr2";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, "..", "..");

export type LaunchCommand =
  | "launch"
  | "stop"
  | "status"
  | "logs"
  | "verify"
  | "snapshot"
  | "restoreSnapshot"
  | "help";
export type LaunchMode =
  | "singleplayer"
  | "clientServer"
  | "clientHost"
  | "clientDedicated"
  | "multipeer"
  | "normal"
  | "dedicated";
export type HostMode = "lan" | "dedicated" | "external";
export type ClientMode = "client" | "lanHost" | "singleplayer";

export interface LauncherOptions {
  command: LaunchCommand;
  mode: LaunchMode;
  hostMode: HostMode;
  profileRoot: string;
  profile: string;
  gamePath: string;
  serverPath: string;
  saveSource: string;
  serverSaveDir: string;
  saveIntervalSeconds: number;
  host: string;
  port: number;
  peers: number;
  world: string;
  serverName: string;
  character: string;
  originalCharacter: string;
  peerCharacters: string[];
  password: string;
  timeoutSeconds: number;
  readyTimeoutSeconds: number;
  peerLaunchDelaySeconds: number;
  dryRun: boolean;
  noLaunch: boolean;
  recreate: boolean;
  includeOriginal: boolean;
  allowCreateWorld: boolean;
  followLogs: boolean;
  skipAutostart: boolean;
  platformId: string;
  adminCharacters: string[];
}

export interface LogPaths {
  player: string;
  bepinex: string;
}

export interface LaunchPlanItem {
  role: string;
  world: string;
  executable: string;
  cwd: string;
  args: string[];
  env: Record<string, string>;
  logs: LogPaths;
  profilePath?: string;
  character?: string;
  fakePeerId?: string;
  windowKey?: string;
  windowTitle?: string;
}

export interface ProcessLedgerEntry {
  pid: number;
  runId?: string;
  tabPids?: number[];
  terminalPid?: number;
  role: string;
  executable: string;
  profilePath?: string;
  character?: string;
  logs?: Partial<LogPaths>;
  startedAt: string;
  world?: string;
  windowKey?: string;
}

export interface WindowLayout {
  x: number;
  y: number;
  width: number;
  height: number;
}

export type TopologyEntry = Pick<
  ProcessLedgerEntry,
  "role" | "character" | "world" | "logs"
>;

type DirectWorldRole = "host" | "client";

interface DirectWorldPeer {
  id: number;
  character: string;
  fake: boolean;
  fakePeerId?: string;
}

interface ProfileMove {
  from: string;
  to: string;
}

const DEFAULT_PROFILE_ROOT = path.join(
  os.homedir(),
  "AppData",
  "Roaming",
  "r2modmanPlus-local",
  "Valheim",
  "profiles",
);

function _requireArg(args: string[], index: number, option: string): string {
  const value = args[index];
  if (value === undefined) {
    throw new Error(`Missing value for '${option}'.`);
  }
  return value;
}

function findConfigPath(args: string[]): { path: string; explicit: boolean } {
  for (let index = 0; index < args.length - 1; index += 1) {
    const arg = args[index];
    if (arg?.replace(/^--?/, "").toLowerCase() === "config") {
      const configPath = args[index + 1];
      if (configPath !== undefined) {
        return { explicit: true, path: configPath };
      }
    }
  }
  return {
    explicit: false,
    path: path.join(repoRoot, ".valheim-launcher.json"),
  };
}

function normalizeLaunchMode(mode: string): LaunchMode {
  const normalized = mode.toLowerCase();
  if (normalized === "normal" || normalized === "singleplayer")
    return "singleplayer";
  if (normalized === "dedicated" || normalized === "clientdedicated")
    return "clientDedicated";
  if (
    normalized === "clienthost" ||
    normalized === "lanhost" ||
    normalized === "p2p"
  )
    return "clientHost";
  if (normalized === "clientserver") return "clientServer";
  if (normalized === "multipeer") return "multipeer";
  throw new Error(`Unsupported launch mode '${mode}'.`);
}

function normalizeClientMode(clientMode: string): ClientMode {
  const normalized = clientMode.toLowerCase();
  if (normalized === "client") return "client";
  if (normalized === "lanhost" || normalized === "clienthost" || normalized === "p2p")
    return "lanHost";
  if (normalized === "singleplayer" || normalized === "normal")
    return "singleplayer";
  throw new Error(
    `Unsupported clientMode '${clientMode}'. Expected 'client', 'lanHost', or 'singleplayer'.`,
  );
}

function loadLauncherConfig(args: string[]): Partial<LauncherOptions> {
  const config = findConfigPath(args);
  if (!fs.existsSync(config.path)) {
    if (config.explicit) {
      throw new Error(`Launcher config does not exist: ${config.path}`);
    }
    return {};
  }

  const parsed = JSON.parse(fs.readFileSync(config.path, "utf8")) as Record<
    string,
    unknown
  >;
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error(
      `Launcher config must contain a JSON object: ${config.path}`,
    );
  }

  const allowed = new Set([
    "clientMode",
    "mode",
    "hostMode",
    "profileRoot",
    "profile",
    "gamePath",
    "serverPath",
    "saveSource",
    "serverSaveDir",
    "saveIntervalSeconds",
    "host",
    "port",
    "peers",
    "world",
    "serverName",
    "character",
    "originalCharacter",
    "peerCharacters",
    "password",
    "timeoutSeconds",
    "readyTimeoutSeconds",
    "peerLaunchDelaySeconds",
    "dryRun",
    "noLaunch",
    "recreate",
    "includeOriginal",
    "allowCreateWorld",
    "followLogs",
    "skipAutostart",
    "platformId",
    "adminCharacters",
  ]);
  const unknown = Object.keys(parsed).filter((key) => !allowed.has(key));
  if (unknown.length > 0) {
    throw new Error(`Unknown launcher config field(s): ${unknown.join(", ")}`);
  }
  if (typeof parsed.clientMode === "string") {
    const clientMode = normalizeClientMode(parsed.clientMode);
    delete parsed.clientMode;
    if (clientMode === "singleplayer") {
      parsed.mode = "singleplayer";
    } else if (clientMode === "lanHost") {
      parsed.mode = "clientHost";
      parsed.hostMode = "lan";
    } else {
      const peerCount =
        typeof parsed.peers === "number" ? parsed.peers : 1;
      parsed.mode = peerCount > 1 ? "multipeer" : "clientServer";
    }
  } else if (typeof parsed.mode === "string") {
    parsed.mode = normalizeLaunchMode(parsed.mode);
  }
  return parsed as Partial<LauncherOptions>;
}

function createLauncherCommand(): Command {
  return new Command()
    .name("mod.ps1 launch")
    .description("Launch isolated Valheim server and client topologies")
    .helpOption("-H, --help", "Show launcher help")
    .argument(
      "[mode]",
      "singleplayer, clientServer, clientDedicated, or multipeer",
    )
    .option("-C, --config <path>", "Local launcher JSON")
    .option("-P, --profile <name>", "r2modman profile name")
    .option("--profile-root <path>", "r2modman profiles root")
    .option("--host-mode <mode>", "lan, dedicated, or external")
    .option("--game-path <path>", "Valheim game directory")
    .option("--server-path <path>", "Valheim dedicated-server directory")
    .option("--save-source <path>", "Local character/world save root")
    .option("--server-save-dir <path>", "Dedicated-server save root")
    .option(
      "--save-interval <seconds>",
      "Dedicated-server world save interval in seconds",
      (value) => Number.parseInt(value, 10),
    )
    .option("--host <address>", "Server address")
    .option("--port <number>", "Server port", (value) =>
      Number.parseInt(value, 10),
    )
    .option("--peers <number>", "Number of MultiPeer clones", (value) =>
      Number.parseInt(value, 10),
    )
    .option("-W, --world <name>", "Dedicated or LAN world name")
    .option("--server-name <name>", "Dedicated-server display name")
    .option("-c, --character <name>", "Original client character")
    .option("--original-character <name>", "Original/LAN-host character")
    .option("--peer-characters <names...>", "Peer character names")
    .option("--peer-1-character <name>", "Peer 1 character")
    .option("--peer-2-character <name>", "Peer 2 character")
    .option("--peer-3-character <name>", "Peer 3 character")
    .option("--peer-4-character <name>", "Peer 4 character")
    .option("--peer-5-character <name>", "Peer 5 character")
    .option("--peer-6-character <name>", "Peer 6 character")
    .option("--peer-7-character <name>", "Peer 7 character")
    .option("--peer-8-character <name>", "Peer 8 character")
    .option("--peer-9-character <name>", "Peer 9 character")
    .option("--peer-10-character <name>", "Peer 10 character")
    .option("--admins <names...>", "Admin character names")
    .option(
      "--admin <name>",
      "Add one admin character",
      (value, previous: string[] = []) => [...previous, value],
    )
    .option("--password <password>", "Server password")
    .option("--timeout-seconds <number>", "Debugger-safe timeout", (value) =>
      Number.parseInt(value, 10),
    )
    .option(
      "--ready-timeout-seconds <number>",
      "Server readiness timeout",
      (value) => Number.parseInt(value, 10),
    )
    .option(
      "--peer-launch-delay-seconds <number>",
      "Delay between peer launches",
      (value) => Number.parseInt(value, 10),
    )
    .option("--platform-id <id>", "Platform ID for MultiPeer admin policy")
    .option("--allow-create-world", "Create the dedicated world if missing")
    .option("--include-original", "Include the original profile in MultiPeer")
    .option("--follow-logs", "Stream process logs after launch")
    .option("--skip-autostart", "Skip DirectWorld automatic startup")
    .option("--dry-run", "Print the launch plan without starting processes")
    .option("--no-launch", "Prepare profiles without starting processes")
    .option("--recreate", "Recreate existing MultiPeer profile clones")
    .exitOverride();
}

function normalizeLauncherArgs(args: string[]): {
  command: LaunchCommand;
  argv: string[];
} {
  let command: LaunchCommand = "launch";
  const normalized: string[] = [];
  const valueOptions: Record<string, string> = {
    c: "character",
    character: "character",
    config: "config",
    gamepath: "game-path",
    host: "host",
    hostmode: "host-mode",
    originalcharacter: "original-character",
    p: "profile",
    password: "password",
    peerlaunchdelayseconds: "peer-launch-delay-seconds",
    peers: "peers",
    platformid: "platform-id",
    port: "port",
    profile: "profile",
    profileroot: "profile-root",
    readytimeoutseconds: "ready-timeout-seconds",
    saveinterval: "save-interval",
    saveintervalseconds: "save-interval",
    savesource: "save-source",
    servername: "server-name",
    serverpath: "server-path",
    serversavedir: "server-save-dir",
    timeoutseconds: "timeout-seconds",
    w: "world",
    world: "world",
  };
  const switchOptions: Record<string, string> = {
    allowcreateworld: "allow-create-world",
    dryrun: "dry-run",
    followlogs: "follow-logs",
    includeoriginal: "include-original",
    nolaunch: "no-launch",
    recreate: "recreate",
    skipautostart: "skip-autostart",
  };

  for (let index = 0; index < args.length; index += 1) {
    const raw = args[index];
    if (/^(?:-h|--help|-help)$/i.test(raw)) {
      command = "help";
      continue;
    }
    if (/^-(?:no-?launch)$/i.test(raw)) {
      normalized.push("--no-launch");
      continue;
    }
    if (raw === "-C") {
      if (index + 1 >= args.length)
        throw new Error(`Missing value for '${raw}'.`);
      normalized.push("--config", args[++index]);
      continue;
    }
    if (raw === "-P") {
      if (index + 1 >= args.length)
        throw new Error(`Missing value for '${raw}'.`);
      normalized.push("--profile", args[++index]);
      continue;
    }
    if (raw === "-W") {
      if (index + 1 >= args.length)
        throw new Error(`Missing value for '${raw}'.`);
      normalized.push("--world", args[++index]);
      continue;
    }
    if (
      ["launch", "stop", "status", "logs", "verify", "snapshot"].includes(
        raw.toLowerCase(),
      )
    ) {
      command = raw.toLowerCase() as LaunchCommand;
      continue;
    }
    if (
      raw.toLowerCase() === "restoresnapshot" ||
      raw.toLowerCase() === "restore-snapshot"
    ) {
      command = "restoreSnapshot";
      continue;
    }

    if (raw.startsWith("--")) {
      const modernName = raw.slice(2).toLowerCase();
      if (modernName === "peer-characters") {
        const values: string[] = [];
        while (index + 1 < args.length && !args[index + 1].startsWith("-")) {
          values.push(
            ...args[++index]
              .split(",")
              .map((value) => value.trim())
              .filter(Boolean),
          );
        }
        normalized.push("--peer-characters", ...values);
        continue;
      }
      if (modernName === "admins") {
        const values: string[] = [];
        while (index + 1 < args.length && !args[index + 1].startsWith("-")) {
          values.push(
            ...args[++index]
              .split(",")
              .map((value) => value.trim())
              .filter(Boolean),
          );
        }
        normalized.push("--admins", ...values);
        continue;
      }
      if (modernName === "admin") {
        if (index + 1 >= args.length)
          throw new Error(`Missing value for '${raw}'.`);
        normalized.push("--admin", args[++index]);
        continue;
      }
      if (/^peer-\d+-character$/.test(modernName)) {
        if (index + 1 >= args.length)
          throw new Error(`Missing value for '${raw}'.`);
        normalized.push(raw, args[++index]);
        continue;
      }
      const modernValueOptions = new Set([
        "config",
        "profile",
        "profile-root",
        "host-mode",
        "game-path",
        "server-path",
        "save-source",
        "server-save-dir",
        "save-interval",
        "host",
        "port",
        "peers",
        "world",
        "server-name",
        "character",
        "original-character",
        "password",
        "timeout-seconds",
        "ready-timeout-seconds",
        "peer-launch-delay-seconds",
        "platform-id",
      ]);
      if (modernValueOptions.has(modernName)) {
        if (index + 1 >= args.length)
          throw new Error(`Missing value for '${raw}'.`);
        normalized.push(raw, args[++index]);
        continue;
      }
      normalized.push(raw);
      continue;
    }

    const withoutDash = raw.replace(/^--?/, "");
    const normalizedName = withoutDash.toLowerCase();
    if (normalizedName === "admins") {
      const values: string[] = [];
      while (index + 1 < args.length && !args[index + 1].startsWith("-")) {
        values.push(
          ...args[++index]
            .split(",")
            .map((value) => value.trim())
            .filter(Boolean),
        );
      }
      normalized.push("--admins", ...values);
      continue;
    }
    if (normalizedName === "admin") {
      if (index + 1 >= args.length)
        throw new Error(`Missing value for '${raw}'.`);
      normalized.push("--admin", args[++index]);
      continue;
    }
    if (
      normalizedName === "characters" ||
      normalizedName === "peercharacters"
    ) {
      const values: string[] = [];
      while (index + 1 < args.length && !args[index + 1].startsWith("-")) {
        values.push(
          ...args[++index]
            .split(",")
            .map((value) => value.trim())
            .filter(Boolean),
        );
      }
      normalized.push("--peer-characters", ...values);
      continue;
    }
    const peerCharacterMatch = normalizedName.match(/^peer(\d+)character$/);
    if (peerCharacterMatch) {
      if (index + 1 >= args.length)
        throw new Error(`Missing value for '${raw}'.`);
      normalized.push(
        `--peer-${peerCharacterMatch[1]}-character`,
        args[++index],
      );
      continue;
    }
    if (switchOptions[normalizedName]) {
      normalized.push(`--${switchOptions[normalizedName]}`);
      continue;
    }
    if (valueOptions[normalizedName]) {
      if (index + 1 >= args.length)
        throw new Error(`Missing value for '${raw}'.`);
      normalized.push(`--${valueOptions[normalizedName]}`, args[++index]);
      continue;
    }
    if (!raw.startsWith("-") && command === "launch") {
      normalized.push(raw);
      continue;
    }
    throw new Error(`Unknown option '${raw}'.`);
  }

  return { argv: normalized, command };
}

export function printLauncherHelp(): void {
  const program = createLauncherCommand();
  console.log(program.helpInformation());
  console.log(
    [
      "",
      "Local config:",
      "  .valheim-launcher.json is ignored by Git.",
      "  Copy .valheim-launcher.Example.json to create one.",
      "",
      "Examples:",
      "  .\\mod.ps1 launch singleplayer -World zolraft -AllowCreateWorld",
      "  .\\mod.ps1 launch clientHost -World zolraft -AllowCreateWorld     # first player hosts LAN + 1 peer",
      "  .\\mod.ps1 launch clientServer -World zolraft -AllowCreateWorld   # dedicated server + 1 client",
      "  .\\mod.ps1 build-deploy ValheimRAFT -Launch singleplayer -World zolraft -AllowCreateWorld",
      "  .\\mod.ps1 launch multipeer -Peers 2 -World zoltest -PeerCharacters MP-A,MP-B",
    ].join("\n"),
  );
}

export function parseLauncherArgs(args: string[]): LauncherOptions {
  const defaults: LauncherOptions = {
    adminCharacters: [],
    allowCreateWorld: false,
    character: process.env.MULTIPEER_CHARACTER || "",
    command: "launch",
    dryRun: false,
    followLogs: false,
    skipAutostart: false,
    gamePath:
      process.env.MULTIPEER_GAME_PATH ||
      "C:\\steam\\steamapps\\common\\Valheim",
    host: process.env.MULTIPEER_HOST || "127.0.0.1",
    hostMode: "dedicated",
    includeOriginal: false,
    mode: "singleplayer",
    noLaunch: false,
    originalCharacter: process.env.MULTIPEER_ORIGINAL_CHARACTER || "",
    password: process.env.MULTIPEER_PASSWORD || "12345",
    peerCharacters: [],
    peerLaunchDelaySeconds: Number.parseInt(
      process.env.MULTIPEER_PEER_LAUNCH_DELAY_SECONDS || "5",
      10,
    ),
    peers: Number.parseInt(process.env.MULTIPEER_PEERS || "2", 10),
    platformId: process.env.MULTIPEER_PLATFORM_ID || "",
    port: Number.parseInt(process.env.MULTIPEER_PORT || "2456", 10),
    profile: process.env.MULTIPEER_PROFILE || "deepnorth",
    profileRoot: process.env.MULTIPEER_PROFILE_ROOT || DEFAULT_PROFILE_ROOT,
    readyTimeoutSeconds: Number.parseInt(
      process.env.MULTIPEER_READY_TIMEOUT_SECONDS || "600",
      10,
    ),
    recreate: false,
    saveIntervalSeconds: Number.parseInt(
      process.env.MULTIPEER_SAVE_INTERVAL || "30",
      10,
    ),
    saveSource:
      process.env.MULTIPEER_SAVE_SOURCE ||
      path.join(os.homedir(), "AppData", "LocalLow", "IronGate", "Valheim"),
    serverName: process.env.MULTIPEER_SERVER_NAME || "",
    serverPath:
      process.env.MULTIPEER_SERVER_PATH ||
      "C:\\steam\\steamapps\\common\\Valheim dedicated server",
    serverSaveDir: process.env.MULTIPEER_SERVER_SAVE_DIR || "",
    timeoutSeconds: Number.parseInt(
      process.env.MULTIPEER_TIMEOUT_SECONDS || "90",
      10,
    ),
    world: process.env.MULTIPEER_WORLD || "",
  };
  const normalized = normalizeLauncherArgs(args);
  if (normalized.command === "help") {
    return { ...defaults, command: "help" };
  }

  const localConfig = loadLauncherConfig(args);
  const options: LauncherOptions = {
    ...defaults,
    ...localConfig,
    command: normalized.command,
  };

  if (normalized.command !== "launch") return validateOptions(options);

  const program = createLauncherCommand();
  try {
    program.parse(normalized.argv, { from: "user" });
  } catch (error) {
    throw error instanceof Error ? error : new Error(String(error));
  }
  const mode = program.args[0];
  const cliOptions = program.opts();

  if (mode) options.mode = normalizeLaunchMode(mode);

  const stringFields: Record<string, keyof LauncherOptions> = {
    character: "character",
    gamePath: "gamePath",
    host: "host",
    hostMode: "hostMode",
    originalCharacter: "originalCharacter",
    password: "password",
    platformId: "platformId",
    profile: "profile",
    profileRoot: "profileRoot",
    saveSource: "saveSource",
    serverName: "serverName",
    serverPath: "serverPath",
    serverSaveDir: "serverSaveDir",
    world: "world",
  };
  for (const [cliName, field] of Object.entries(stringFields)) {
    if (cliOptions[cliName] !== undefined) {
      (options as unknown as Record<string, unknown>)[field] =
        cliOptions[cliName];
    }
  }

  for (const [cliName, field] of Object.entries({
    peerLaunchDelaySeconds: "peerLaunchDelaySeconds",
    peers: "peers",
    port: "port",
    readyTimeoutSeconds: "readyTimeoutSeconds",
    saveInterval: "saveIntervalSeconds",
    timeoutSeconds: "timeoutSeconds",
  })) {
    if (cliOptions[cliName] !== undefined) {
      (options as unknown as Record<string, unknown>)[field] =
        cliOptions[cliName];
    }
  }

  for (const cliName of [
    "dryRun",
    "noLaunch",
    "recreate",
    "includeOriginal",
    "allowCreateWorld",
    "followLogs",
    "skipAutostart",
  ]) {
    if (cliOptions[cliName] !== undefined) {
      (options as unknown as Record<string, unknown>)[cliName] =
        cliOptions[cliName];
    }
  }

  if (args.some((raw) => /^-{1,2}no-?launch$/i.test(raw))) {
    options.noLaunch = true;
  }

  if (cliOptions.peerCharacters !== undefined) {
    options.peerCharacters = (cliOptions.peerCharacters as string[])
      .flatMap((value) => value.split(","))
      .map((value) => value.trim())
      .filter(Boolean);
  }
  for (let index = 1; index <= 10; index += 1) {
    const cliName = `peer${index}Character`;
    if (cliOptions[cliName] !== undefined) {
      options.peerCharacters[index - 1] = String(cliOptions[cliName]);
    }
  }
  if (cliOptions.admins !== undefined) {
    options.adminCharacters = (cliOptions.admins as string[])
      .flatMap((value) => value.split(","))
      .map((value) => value.trim())
      .filter(Boolean);
  }
  if (cliOptions.admin !== undefined) {
    options.adminCharacters = cliOptions.admin as string[];
  }

  // First-player LAN host mode (`clientHost` or `clientServer -HostMode lan`)
  if (
    options.mode === "clientHost" ||
    (options.mode === "clientServer" &&
      String(cliOptions.hostMode ?? "").toLowerCase() === "lan")
  ) {
    options.mode = "multipeer";
    options.hostMode = "lan";
    options.includeOriginal = true;
    if (cliOptions.peers === undefined) {
      options.peers = 1;
    }
    if (options.peerCharacters.length < options.peers) {
      const defaultsForPeers = ["MP-A", "MP-B", "MP-C", "MP-D"];
      for (let i = options.peerCharacters.length; i < options.peers; i += 1) {
        options.peerCharacters.push(
          defaultsForPeers[i] ?? `MP-${i + 1}`,
        );
      }
    }
  }

  return validateOptions(options);
}

function validateOptions(options: LauncherOptions): LauncherOptions {
  if (options.character && !options.originalCharacter) {
    options.originalCharacter = options.character;
  }
  if (options.adminCharacters.length > 0 && !options.platformId) {
    throw new Error(
      "-Admins requires -PlatformId to bind the policy to a real platform identity.",
    );
  }
  if (
    ![
      "singleplayer",
      "clientServer",
      "clientHost",
      "clientDedicated",
      "multipeer",
      "normal",
      "dedicated",
    ].includes(options.mode)
  ) {
    throw new Error(`Unsupported launch mode '${options.mode}'.`);
  }
  if (!["lan", "dedicated", "external"].includes(options.hostMode)) {
    throw new Error(`Unsupported host mode '${options.hostMode}'.`);
  }
  if (
    !Number.isInteger(options.port) ||
    options.port < 1 ||
    options.port > 65535
  ) {
    throw new Error("Port must be between 1 and 65535.");
  }
  if (
    !Number.isInteger(options.peers) ||
    options.peers < 1 ||
    options.peers > 10
  ) {
    throw new Error("Peers must be between 1 and 10.");
  }
  if (!Number.isInteger(options.timeoutSeconds) || options.timeoutSeconds < 5) {
    throw new Error("TimeoutSeconds must be at least 5.");
  }
  if (
    !Number.isInteger(options.readyTimeoutSeconds) ||
    options.readyTimeoutSeconds < 1
  ) {
    throw new Error("ReadyTimeoutSeconds must be at least 1.");
  }
  if (
    !Number.isInteger(options.saveIntervalSeconds) ||
    options.saveIntervalSeconds < 1
  ) {
    throw new Error("SaveIntervalSeconds must be at least 1.");
  }
  if (
    !Number.isInteger(options.peerLaunchDelaySeconds) ||
    options.peerLaunchDelaySeconds < 0
  ) {
    throw new Error("PeerLaunchDelaySeconds cannot be negative.");
  }
  if (
    options.mode === "multipeer" &&
    options.hostMode === "lan" &&
    !options.world
  ) {
    throw new Error("LAN multipeer mode requires -World.");
  }
  if (
    options.command === "launch" &&
    options.mode === "singleplayer" &&
    !options.skipAutostart
  ) {
    if (!options.world) {
      const worlds = listWorldNames(options.saveSource);
      if (worlds.length > 0) {
        options.world = worlds[0];
      } else {
        throw new Error(
          "No Valheim world found for singleplayer DirectWorld autostart. Use -World.",
        );
      }
    }
    if (!options.character && !options.originalCharacter) {
      const characters = listCharacterNames(options.saveSource);
      if (characters.length === 1) {
        options.character = characters[0];
        options.originalCharacter = characters[0];
      } else if (characters.length > 1) {
        throw new Error(
          "-Character is required when multiple Valheim characters exist.",
        );
      }
    }
    if (!options.world) {
      throw new Error(
        "-World is required for singleplayer DirectWorld autostart.",
      );
    }
    if (!(options.character || options.originalCharacter)) {
      throw new Error(
        "-Character is required for singleplayer DirectWorld autostart.",
      );
    }
  }
  if (
    options.mode === "dedicated" ||
    options.mode === "clientDedicated" ||
    options.mode === "clientServer"
  ) {
    if (!options.world) {
      throw new Error(
        "-World is required for dedicated and dedicated MultiPeer launches.",
      );
    }
  }
  if (
    options.mode === "clientServer" &&
    !(options.character || options.originalCharacter)
  ) {
    throw new Error("-Character is required for clientServer launches.");
  }
  options.serverName ||= options.world;
  if (
    options.mode === "dedicated" ||
    options.mode === "clientDedicated" ||
    options.mode === "clientServer"
  ) {
    options.serverSaveDir ||= options.saveSource;
  }
  if (options.mode === "multipeer") {
    for (let index = 0; index < options.peers; index += 1) {
      if (!options.peerCharacters[index]) {
        throw new Error(
          `Specify exactly ${options.peers} existing peer characters with -PeerCharacters or -PeerNCharacter.`,
        );
      }
    }
    const names = [
      ...options.peerCharacters.slice(0, options.peers),
      ...(options.includeOriginal && options.originalCharacter
        ? [options.originalCharacter]
        : []),
    ];
    if (options.includeOriginal && !options.originalCharacter) {
      throw new Error("-IncludeOriginal requires -OriginalCharacter.");
    }
    if (
      new Set(names.map((name) => name.toLocaleLowerCase())).size !==
      names.length
    ) {
      throw new Error("All peer and original character names must be unique.");
    }
    options.serverSaveDir ||= options.saveSource;
    if (options.hostMode === "lan" && !options.includeOriginal) {
      throw new Error(
        "LAN host mode requires -IncludeOriginal with -OriginalCharacter.",
      );
    }
  }
  return options;
}

export function updateIni(
  text: string,
  valuesBySection: Record<string, Record<string, string | number | boolean>>,
): string {
  let output = text.replace(/\r?\n/g, "\n");
  for (const [section, values] of Object.entries(valuesBySection)) {
    const lines = output.split("\n");
    const sectionHeader = `[${section}]`;
    let sectionStart = lines.findIndex((line) => line.trim() === sectionHeader);
    if (sectionStart < 0) {
      if (lines.length > 0 && lines[lines.length - 1].trim() !== "") {
        lines.push("");
      }
      lines.push(sectionHeader);
      sectionStart = lines.length - 1;
    }

    let sectionEnd = lines.length;
    for (let index = sectionStart + 1; index < lines.length; index += 1) {
      if (/^\s*\[[^\]]+\]\s*$/.test(lines[index])) {
        sectionEnd = index;
        break;
      }
    }

    for (const [key, value] of Object.entries(values)) {
      let settingIndex = -1;
      const settingPattern = new RegExp(`^\\s*${escapeRegExp(key)}\\s*=`);
      for (let index = sectionStart + 1; index < sectionEnd; index += 1) {
        if (settingPattern.test(lines[index])) {
          settingIndex = index;
          break;
        }
      }
      if (settingIndex >= 0) {
        const indentMatch = /^(\s*)/.exec(lines[settingIndex]);
        const indent = indentMatch ? indentMatch[1] : "";
        const settingWasEmpty =
          /^\s*[^=]+=\s*$/.test(lines[settingIndex]);
        if (
          settingWasEmpty &&
          settingIndex + 1 < sectionEnd &&
          lines[settingIndex + 1].trim() ===
            formatIniValue(value).trim()
        ) {
          lines.splice(settingIndex + 1, 1);
          sectionEnd -= 1;
        }
        lines[settingIndex] =
          `${indent}${key} = ${formatIniValue(value)}`;
      } else {
        lines.splice(sectionEnd, 0, `${key} = ${formatIniValue(value)}`);
        sectionEnd += 1;
      }
    }

    output = lines.join("\n");
  }
  return `${output.replace(/\n{3,}/g, "\n\n").trimEnd()}\n`;
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

function formatIniValue(value: string | number | boolean): string {
  if (typeof value === "boolean") {
    return value ? "true" : "false";
  }
  return String(value);
}

export function writeDirectWorldConfig(
  profilePath: string,
  options: LauncherOptions,
  role: DirectWorldRole,
  peer: DirectWorldPeer,
): void {
  const configPath = path.join(
    profilePath,
    "BepInEx",
    "config",
    "zolantris.DirectWorld.cfg",
  );
  fs.mkdirSync(path.dirname(configPath), { recursive: true });
  const current = fs.existsSync(configPath)
    ? fs.readFileSync(configPath, "utf8")
    : "";
  const isJoin = role === "client";
  const updated = updateIni(current, {
    DirectWorld: {
      AllowCreateWorld: role === "host" && options.allowCreateWorld,
      DirectWorldEnabled: !options.skipAutostart,
      DirectWorldName: role === "host" ? options.world : "",
      DirectWorldPassword: options.password,
      DirectWorldPlayerName: peer.character,
      DirectWorldRole: role === "host" ? "LanHost" : "ClientJoin",
      ExpectedServerWorld: role === "host" ? "" : options.world,
      IsJoinServer: isJoin,
      IsOpenServer: role === "host",
      IsPublicServer: false,
      IsServer: role === "host",
      JoinServerPort: options.port,
      JoinServerUrl: options.host,
      ServerOnlineBackendType: "CustomSocket",
    },
  });
  fs.writeFileSync(configPath, updated, "utf8");

  const peerConfigPath = path.join(
    profilePath,
    "BepInEx",
    "config",
    "com.zolantris.valheim.multipeer.cfg",
  );
  const peerCurrent = fs.existsSync(peerConfigPath)
    ? fs.readFileSync(peerConfigPath, "utf8")
    : "";
  const peerUpdated = updateIni(peerCurrent, {
    Client: {
      FakePeer: peer.fake,
      FakePeerId: peer.fakePeerId ?? peer.id,
      IsAdmin: options.adminCharacters.some(
        (name) =>
          name.toLocaleLowerCase() === peer.character.toLocaleLowerCase(),
      ),
    },
    General: {
      DebuggerSafeTimeout: true,
      Enabled: peer.fake,
      PeerId: peer.id,
      TimeoutSeconds: options.timeoutSeconds,
    },
  });
  fs.writeFileSync(peerConfigPath, peerUpdated, "utf8");
}

function writeServerAdminPolicy(options: LauncherOptions): void {
  const configPath = path.join(
    options.serverPath,
    "BepInEx",
    "config",
    "zolantris.MultiPeer.Admins.cfg",
  );
  const adminNames = new Set(
    options.adminCharacters.map((name) => name.toLocaleLowerCase()),
  );
  const values: Record<string, Record<string, string | number | boolean>> = {
    Policy: { Enabled: options.adminCharacters.length > 0 },
  };
  for (let index = 0; index < options.peers; index += 1) {
    const name = options.peerCharacters[index];
    values[`Peer${index + 1}`] = {
      Character: name,
      IsAdmin: adminNames.has(name.toLocaleLowerCase()),
      PeerId: index + 1,
      PlatformId: options.platformId,
    };
  }
  fs.mkdirSync(path.dirname(configPath), { recursive: true });
  const current = fs.existsSync(configPath)
    ? fs.readFileSync(configPath, "utf8")
    : "";
  fs.writeFileSync(configPath, updateIni(current, values), "utf8");
}

export function removeQuickConnect(profilePath: string): string[] {
  const pluginsRoot = path.join(profilePath, "BepInEx", "plugins");
  if (!fs.existsSync(pluginsRoot)) {
    return [];
  }
  const removed = [];
  for (const child of fs.readdirSync(pluginsRoot, { withFileTypes: true })) {
    const candidate = path.join(pluginsRoot, child.name);
    if (!child.isDirectory()) {
      continue;
    }
    if (!containsFileNamed(candidate, "QuickConnect.dll")) {
      continue;
    }
    assertPathWithin(pluginsRoot, candidate);
    fs.rmSync(candidate, { recursive: true });
    removed.push(candidate);
  }
  return removed;
}

function containsFileNamed(root: string, fileName: string): boolean {
  return fs.readdirSync(root, { withFileTypes: true }).some((entry) => {
    const candidate = path.join(root, entry.name);
    return entry.isDirectory()
      ? containsFileNamed(candidate, fileName)
      : entry.name.toLowerCase() === fileName.toLowerCase();
  });
}

function cloneProfile(
  options: LauncherOptions,
  peerId: number,
  fakePeerId: string,
  character: string,
): string {
  const source = path.join(options.profileRoot, options.profile);
  const cloneName = `${options.profile}.multipeer-${peerId}`;
  const destination = path.join(options.profileRoot, cloneName);
  assertPathWithin(options.profileRoot, source);
  assertPathWithin(options.profileRoot, destination);
  if (!fs.existsSync(source)) {
    throw new Error(`Source profile does not exist: ${source}`);
  }
  if (fs.existsSync(destination) && options.recreate) {
    fs.rmSync(destination, { recursive: true });
  }
  if (!fs.existsSync(destination)) {
    fs.cpSync(source, destination, { recursive: true });
    fs.rmSync(path.join(destination, "BepInEx", "LogOutput.log"), {
      force: true,
    });
  } else {
    refreshCloneRuntime(source, destination);
  }
  removeQuickConnect(destination);
  writeDirectWorldConfig(destination, options, "client", {
    character,
    fake: true,
    fakePeerId,
    id: peerId,
  });
  return destination;
}

export function refreshCloneRuntime(
  sourceProfile: string,
  cloneProfile: string,
): void {
  for (const relativeDirectory of [
    path.join("BepInEx", "plugins"),
    path.join("BepInEx", "core"),
    path.join("doorstop_libs"),
  ]) {
    const sourceDirectory = path.join(sourceProfile, relativeDirectory);
    if (!fs.existsSync(sourceDirectory)) {
      continue;
    }
    const destinationDirectory = path.join(cloneProfile, relativeDirectory);
    if (fs.existsSync(destinationDirectory)) {
      assertPathWithin(cloneProfile, destinationDirectory);
      fs.rmSync(destinationDirectory, { force: true, recursive: true });
    }
    fs.cpSync(sourceDirectory, destinationDirectory, {
      force: true,
      recursive: true,
    });
  }
}

function assertPathWithin(root: string, target: string): void {
  const relative = path.relative(path.resolve(root), path.resolve(target));
  if (
    relative === "" ||
    relative.startsWith("..") ||
    path.isAbsolute(relative)
  ) {
    throw new Error(`Refusing to operate outside '${root}': ${target}`);
  }
}

export function createLaunchPlan(options: LauncherOptions): LaunchPlanItem[] {
  const sourceProfile = path.join(options.profileRoot, options.profile);
  const plan = [];
  if (
    options.mode === "clientDedicated" ||
    options.mode === "dedicated" ||
    options.mode === "clientServer"
  ) {
    plan.push(createDedicatedPlan(options));
    if (
      options.mode === "clientServer" ||
      options.mode === "clientDedicated" ||
      (options.mode === "dedicated" &&
        (options.character || options.originalCharacter))
    ) {
      plan.push(
        createClientPlan(
          options,
          sourceProfile,
          0,
          false,
          "client",
          options.character || options.originalCharacter,
        ),
      );
    }
    return plan;
  }
  if (options.mode === "singleplayer" || options.mode === "normal") {
    plan.push(
      createClientPlan(
        options,
        sourceProfile,
        0,
        false,
        "client",
        options.originalCharacter,
      ),
    );
    return plan;
  }

  if (options.hostMode === "dedicated") {
    plan.push(createDedicatedPlan(options));
  } else if (options.hostMode === "lan") {
    plan.push(
      createClientPlan(
        options,
        sourceProfile,
        0,
        false,
        "host",
        options.originalCharacter,
      ),
    );
  }

  for (let index = 1; index <= options.peers; index += 1) {
    plan.push(
      createClientPlan(
        options,
        path.join(options.profileRoot, `${options.profile}.multipeer-${index}`),
        index,
        true,
        "client",
        options.peerCharacters[index - 1],
      ),
    );
  }
  if (options.includeOriginal && options.hostMode !== "lan") {
    plan.push(
      createClientPlan(
        options,
        sourceProfile,
        0,
        false,
        "client",
        options.originalCharacter,
      ),
    );
  }
  return plan;
}

function createDedicatedPlan(options: LauncherOptions): LaunchPlanItem {
  const logRoot = path.join(repoRoot, ".multipeer", "logs", "dedicated");
  return {
    args: [
      "-console",
      "-nographics",
      "-batchmode",
      "-name",
      options.serverName,
      "-port",
      String(options.port),
      "-world",
      options.world || "MultiPeerDebug",
      "-password",
      options.password,
      "-public",
      "0",
      "-savedir",
      options.serverSaveDir,
      "-saveinterval",
      String(options.saveIntervalSeconds),
      "-logFile",
      path.join(logRoot, "Player.log"),
    ],
    cwd: options.serverPath,
    env: {
      VALHEIM_MULTI_PEER_DEBUGGER_TIMEOUT: "1",
      VALHEIM_MULTI_PEER_ENABLED: options.mode === "multipeer" ? "1" : "0",
      VALHEIM_MULTI_PEER_FAKE_PEER: "0",
      VALHEIM_MULTI_PEER_TIMEOUT_SECONDS: String(options.timeoutSeconds),
    },
    executable: path.join(options.serverPath, "valheim_server.exe"),
    logs: {
      bepinex: path.join(options.serverPath, "BepInEx", "LogOutput.log"),
      player: path.join(logRoot, "Player.log"),
    },
    role: "dedicated",
    world: options.world,
  };
}

function createClientPlan(
  options: LauncherOptions,
  profilePath: string,
  peerId: number,
  fake: boolean,
  role = "client",
  character = "",
): LaunchPlanItem {
  const doorstop = path.join(
    profilePath,
    "BepInEx",
    "core",
    "BepInEx.Preloader.dll",
  );
  const label = fake ? `peer-${peerId}` : "original";
  const logRoot = path.join(repoRoot, ".multipeer", "logs", label);
  const args = [
    "-console",
    "--doorstop-enable",
    "true",
    "--doorstop-target-assembly",
    doorstop,
  ];
  if (options.mode === "multipeer") {
    args.push("-savedir", path.join(profilePath, ".multipeer-saves"));
  }
  args.push("-logFile", path.join(logRoot, "Player.log"));
  const fakePeerId = fake ? generateFakePeerId() : "0";
  const windowKey = fake
    ? `peer-${peerId}`
    : role === "host"
      ? "host"
      : "original";
  const windowTitle =
    options.mode === "multipeer"
      ? formatClientWindowTitle(peerId, character, role)
      : undefined;
  return {
    args,
    character,
    cwd: options.gamePath,
    env: {
      VALHEIM_MULTI_PEER_DEBUGGER_TIMEOUT: "1",
      VALHEIM_MULTI_PEER_ENABLED: options.mode === "multipeer" ? "1" : "0",
      VALHEIM_MULTI_PEER_FAKE_PEER: fake ? "1" : "0",
      VALHEIM_MULTI_PEER_FAKE_PEER_ID: fakePeerId,
      VALHEIM_MULTI_PEER_ID: String(peerId),
      VALHEIM_MULTI_PEER_TIMEOUT_SECONDS: String(options.timeoutSeconds),
    },
    executable: path.join(options.gamePath, "valheim.exe"),
    fakePeerId,
    logs: {
      bepinex: path.join(profilePath, "BepInEx", "LogOutput.log"),
      player: path.join(logRoot, "Player.log"),
    },
    profilePath,
    role: fake ? `peer-${peerId}` : role,
    windowKey,
    windowTitle,
    world: options.world,
  };
}

export function generateFakePeerId(): string {
  const random = crypto.randomBytes(8).readBigUInt64LE(0);
  const maxSigned = (1n << 63n) - 1n;
  const minimum = 1_000_000_000n;
  return ((random % (maxSigned - minimum)) + minimum).toString();
}

function prepareProfiles(
  options: LauncherOptions,
  plan: LaunchPlanItem[],
): void {
  const sourceProfile = path.join(options.profileRoot, options.profile);
  assertPathWithin(options.profileRoot, sourceProfile);
  const disabledQuickConnect = disableQuickConnect(sourceProfile);
  saveProfileState(disabledQuickConnect);
  writeServerAdminPolicy(options);
  for (const item of plan) {
    if (item.role === "dedicated") {
      continue;
    }

    if (item.role.startsWith("peer-")) {
      const peerId = Number(item.env.VALHEIM_MULTI_PEER_ID);
      cloneProfile(
        options,
        peerId,
        item.fakePeerId ?? "0",
        item.character ?? "",
      );
    } else if (
      options.mode === "multipeer" ||
      options.mode === "dedicated" ||
      options.mode === "clientServer" ||
      options.mode === "clientDedicated"
    ) {
      writeDirectWorldConfig(
        sourceProfile,
        options,
        item.role as DirectWorldRole,
        {
          character: item.character ?? "",
          fake: false,
          id: 0,
        },
      );
    }
    if (options.mode === "multipeer") {
      if (item.profilePath) {
        seedSaves(item.profilePath, options.saveSource, item.role === "host");
      }
    }
  }
}

function prepareDedicatedProfile(options: LauncherOptions): void {
  const sourceProfile = path.join(options.profileRoot, options.profile);
  assertPathWithin(options.profileRoot, sourceProfile);
  disableQuickConnect(sourceProfile);
  writeDirectWorldConfig(
    sourceProfile,
    options,
    options.mode === "singleplayer" ? "host" : "client",
    {
      character: options.character || options.originalCharacter,
      fake: false,
      id: 0,
    },
  );
}

export function listWorldNames(saveRoot: string): string[] {
  const names = new Set<string>();
  for (const folder of ["worlds", "worlds_local"]) {
    const directory = path.join(saveRoot, folder);
    if (!fs.existsSync(directory)) {
      continue;
    }
    for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
      if (!entry.isDirectory()) continue;
      const worldDirectory = path.join(directory, entry.name);
      const hasWorldSave = fs.readdirSync(worldDirectory, { recursive: true })
        .some((name) =>
          String(name).toLowerCase().endsWith(".db") ||
          String(name).toLowerCase().endsWith(".db2") ||
          String(name).toLowerCase().endsWith(".fwl"));
      if (hasWorldSave) names.add(entry.name);
    }
  }
  return [...names].sort((left, right) => left.localeCompare(right));
}

export function listCharacterNames(saveRoot: string): string[] {
  const names = new Set<string>();
  for (const folder of ["characters", "characters_local"]) {
    const directory = path.join(saveRoot, folder);
    if (!fs.existsSync(directory)) {
      continue;
    }
    for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
      if (
        entry.isFile() &&
        entry.name.toLowerCase().endsWith(".fch") &&
        !entry.name.toLowerCase().includes("_backup_")
      ) {
        names.add(path.basename(entry.name, ".fch"));
      }
    }
  }
  return [...names].sort((left, right) => left.localeCompare(right));
}

export function assertCharactersExist(
  options: LauncherOptions,
  plan: LaunchPlanItem[] = createLaunchPlan(options),
): void {
  const available = listCharacterNames(options.saveSource);
  const availableLookup = new Set(
    available.map((name) => name.toLocaleLowerCase()),
  );
  const missing = plan
    .map((item) => item.character)
    .filter((name): name is string => Boolean(name))
    .filter((name) => !availableLookup.has(name.toLocaleLowerCase()));
  if (missing.length > 0) {
    throw new Error(
      `Missing Valheim character profile(s): ${[...new Set(missing)].join(", ")}. ` +
      `Available: ${available.join(", ") || "(none)"}. Create them in Valheim first.`,
    );
  }
}

export function assertWorldExists(options: LauncherOptions): void {
  if (
    !(
      (options.mode === "multipeer" && options.hostMode === "dedicated") ||
      options.mode === "dedicated" ||
      options.mode === "clientDedicated" ||
      options.mode === "clientServer"
    )
  ) {
    return;
  }
  if (options.allowCreateWorld) {
    return;
  }
  const roots = ["worlds_local", "worlds"];
  const exists = roots.some((root) => {
    const worldDirectory = path.join(
      options.serverSaveDir,
      root,
      options.world,
    );
    if (!fs.existsSync(worldDirectory)) {
      return false;
    }
    return fs
      .readdirSync(worldDirectory, { recursive: true })
      .some(
        (name) =>
          String(name).toLowerCase().endsWith(".db") ||
          String(name).toLowerCase().endsWith(".db2") ||
          String(name).toLowerCase().endsWith(".fwl"),
      );
  });
  if (!exists) {
    throw new Error(
      `Dedicated world '${options.world}' was not found under '${options.serverSaveDir}'. ` +
      `Use -ServerSaveDir to select the correct save root or -AllowCreateWorld explicitly.`,
    );
  }
}

export function computeFileSha256(filePath: string): string {
  return crypto
    .createHash("sha256")
    .update(fs.readFileSync(filePath))
    .digest("hex");
}

export function collectPluginDllFiles(
  pluginsRoot: string,
): Map<string, { displayPath: string; fullPath: string }> {
  const result = new Map<string, { displayPath: string; fullPath: string }>();
  if (!fs.existsSync(pluginsRoot)) {
    return result;
  }

  const walk = (dir: string): void => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const fullPath = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        walk(fullPath);
      } else if (entry.isFile() && entry.name.toLowerCase().endsWith(".dll")) {
        const displayPath = path
          .relative(pluginsRoot, fullPath)
          .replace(/\\/g, "/");
        result.set(displayPath.toLowerCase(), { displayPath, fullPath });
      }
    }
  };

  walk(pluginsRoot);
  return result;
}

export function assertPluginDllHashesMatch(
  options: LauncherOptions,
  plan: LaunchPlanItem[],
  checkPreparedPeers = false,
): void {
  const shouldVerify =
    options.mode === "clientDedicated" ||
    options.mode === "clientServer" ||
    options.mode === "multipeer";
  if (!shouldVerify) {
    return;
  }

  const hasDedicated = plan.some((item) => item.role === "dedicated");
  const roots: Array<{ label: string; pluginsRoot: string }> = [];
  const seenRoots = new Set<string>();
  const addRoot = (label: string, pluginsRoot: string): void => {
    const normalized = path.resolve(pluginsRoot).toLowerCase();
    if (seenRoots.has(normalized)) return;
    seenRoots.add(normalized);
    roots.push({ label, pluginsRoot });
  };

  if (hasDedicated) {
    addRoot(
      "dedicated server",
      path.join(options.serverPath, "BepInEx", "plugins"),
    );
  }

  addRoot(
    `client profile '${options.profile}'`,
    path.join(options.profileRoot, options.profile, "BepInEx", "plugins"),
  );

  if (checkPreparedPeers) {
    for (const item of plan) {
      if (item.role === "dedicated" || !item.profilePath) continue;
      addRoot(
        `${item.role} (${path.basename(item.profilePath)})`,
        path.join(item.profilePath, "BepInEx", "plugins"),
      );
    }
  }

  if (roots.length < 2) {
    return;
  }

  const reference = roots[0];
  const referenceDlls = collectPluginDllFiles(reference.pluginsRoot);
  if (referenceDlls.size === 0) {
    return;
  }

  const referenceHashes = new Map<string, string>();
  const mismatches: string[] = [];

  for (let i = 1; i < roots.length; i += 1) {
    const target = roots[i];
    const targetDlls = collectPluginDllFiles(target.pluginsRoot);
    if (targetDlls.size === 0) {
      continue;
    }

    for (const [key, refEntry] of referenceDlls.entries()) {
      const targetEntry = targetDlls.get(key);
      if (!targetEntry) {
        continue;
      }

      let refHash = referenceHashes.get(key);
      if (!refHash) {
        refHash = computeFileSha256(refEntry.fullPath);
        referenceHashes.set(key, refHash);
      }
      const targetHash = computeFileSha256(targetEntry.fullPath);

      if (refHash !== targetHash) {
        mismatches.push(
          `  - ${refEntry.displayPath}\n` +
          `      ${reference.label}: ${refHash.slice(0, 12)} (${refEntry.fullPath})\n` +
          `      ${target.label}: ${targetHash.slice(0, 12)} (${targetEntry.fullPath})`,
        );
      }
    }
  }

  if (mismatches.length > 0) {
    throw new Error(
      `Plugin DLL hash mismatch detected between server and client profiles (refusing to launch):\n` +
      `${mismatches.join("\n")}\n` +
      `Deploy matching binaries to both server and client (e.g. '.\\mod.ps1 deploy ValheimRAFT') ` +
      `and use '-Recreate' if MultiPeer clones are stale.`,
    );
  }
}

function seedSaves(
  profilePath: string,
  saveSource: string,
  includeWorlds: boolean,
): void {
  if (!fs.existsSync(saveSource)) {
    throw new Error(`Valheim save source does not exist: ${saveSource}`);
  }
  const destination = path.join(profilePath, ".multipeer-saves");
  fs.mkdirSync(destination, { recursive: true });
  const saveFolders = includeWorlds
    ? ["characters", "characters_local", "worlds", "worlds_local"]
    : ["characters", "characters_local"];
  for (const folder of saveFolders) {
    const sourceFolder = path.join(saveSource, folder);
    if (!fs.existsSync(sourceFolder)) {
      continue;
    }
    fs.cpSync(sourceFolder, path.join(destination, folder), {
      errorOnExist: false,
      force: false,
      recursive: true,
    });
  }
}

export function formatClientWindowTitle(
  peerId: number,
  character = "",
  _role = "client",
): string {
  const trimmedName = character.trim();
  return trimmedName
    ? `Valheim - Peer ${peerId} (${trimmedName})`
    : `Valheim - Peer ${peerId}`;
}

export function getWindowLayoutKey(
  entry: Pick<ProcessLedgerEntry, "role" | "windowKey">,
): string | undefined {
  if (entry.windowKey) {
    return entry.windowKey;
  }
  if (entry.role === "dedicated") {
    return undefined;
  }
  if (entry.role.startsWith("peer-")) {
    return entry.role;
  }
  if (entry.role === "host") {
    return "host";
  }
  if (entry.role === "client" || entry.role === "original") {
    return "original";
  }
  return undefined;
}

export function windowLayoutsPath(): string {
  return path.join(repoRoot, ".multipeer", "window-layouts.json");
}

export function parseWindowRect(text: string): WindowLayout | undefined {
  const parts = text
    .trim()
    .split(",")
    .map((part) => Number.parseInt(part.trim(), 10));
  if (parts.length !== 4 || parts.some((part) => !Number.isInteger(part))) {
    return undefined;
  }
  const [x, y, width, height] = parts;
  if (width <= 0 || height <= 0) {
    return undefined;
  }
  return { height, width, x, y };
}

export function loadWindowLayouts(
  filePath: string = windowLayoutsPath(),
): Record<string, WindowLayout> {
  if (!fs.existsSync(filePath)) {
    return {};
  }
  try {
    const parsed = JSON.parse(fs.readFileSync(filePath, "utf8")) as unknown;
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
      return {};
    }
    const result: Record<string, WindowLayout> = {};
    for (const [key, value] of Object.entries(
      parsed as Record<string, unknown>,
    )) {
      if (!value || typeof value !== "object" || Array.isArray(value)) {
        continue;
      }
      const record = value as Record<string, unknown>;
      if (
        typeof record.x === "number" &&
        Number.isFinite(record.x) &&
        typeof record.y === "number" &&
        Number.isFinite(record.y) &&
        typeof record.width === "number" &&
        Number.isFinite(record.width) &&
        record.width > 0 &&
        typeof record.height === "number" &&
        Number.isFinite(record.height) &&
        record.height > 0
      ) {
        result[key] = {
          height: Math.round(record.height),
          width: Math.round(record.width),
          x: Math.round(record.x),
          y: Math.round(record.y),
        };
      }
    }
    return result;
  } catch {
    return {};
  }
}

export function saveWindowLayouts(
  layouts: Record<string, WindowLayout>,
  filePath: string = windowLayoutsPath(),
): void {
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  fs.writeFileSync(filePath, JSON.stringify(layouts, null, 2), "utf8");
}

export function captureManagedWindowLayouts(
  entries: ProcessLedgerEntry[],
  filePath: string = windowLayoutsPath(),
): Record<string, WindowLayout> {
  const existing = loadWindowLayouts(filePath);
  const targets = entries
    .map((entry) => ({
      key: getWindowLayoutKey(entry),
      pid: entry.pid,
    }))
    .filter(
      (target): target is { key: string; pid: number } =>
        Boolean(target.key) && Number.isInteger(target.pid) && target.pid > 0,
    );
  if (targets.length === 0) {
    return existing;
  }

  try {
    const csPath = path
      .join(__dirname, "LauncherWindowManager.cs")
      .replace(/'/g, "''");
    const queries = targets
      .map((target) => {
        const safeKey = target.key.replace(/'/g, "''");
        return `$r=[ValheimLauncher.LauncherWindowManager]::GetProcessWindowRect(${target.pid}); if($r){Write-Output ('${safeKey}|'+$r)}`;
      })
      .join("; ");
    const output = execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", `Add-Type -Path '${csPath}'; ${queries}`],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    );
    if (!output) {
      return existing;
    }
    let updated = false;
    const merged: Record<string, WindowLayout> = { ...existing };
    for (const line of output.split(/\r?\n/)) {
      const separator = line.indexOf("|");
      if (separator < 0) continue;
      const key = line.slice(0, separator).trim();
      const layout = parseWindowRect(line.slice(separator + 1));
      if (key && layout) {
        merged[key] = layout;
        updated = true;
      }
    }
    if (updated) {
      saveWindowLayouts(merged, filePath);
    }
    return merged;
  } catch {
    return existing;
  }
}

export function configureClientWindow(
  pid: number,
  title?: string,
  layout?: WindowLayout,
  timeoutMs = 15000,
): boolean {
  if (!Number.isInteger(pid) || pid <= 0 || (!title && !layout)) {
    return false;
  }
  try {
    const csPath = path
      .join(__dirname, "LauncherWindowManager.cs")
      .replace(/'/g, "''");
    const safeTitle = (title ?? "").replace(/'/g, "''");
    const x = layout ? Math.round(layout.x) : 0;
    const y = layout ? Math.round(layout.y) : 0;
    const width = layout ? Math.round(layout.width) : 0;
    const height = layout ? Math.round(layout.height) : 0;
    const applyLayout = layout ? "$true" : "$false";
    const command =
      `Add-Type -Path '${csPath}'; ` +
      `[ValheimLauncher.LauncherWindowManager]::ConfigureProcessWindow(${pid}, '${safeTitle}', ${x}, ${y}, ${width}, ${height}, ${applyLayout}, ${timeoutMs})`;
    const output = execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", command],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    );
    return typeof output === "string" && output.trim().toLowerCase() === "true";
  } catch {
    return false;
  }
}

function ledgerPath() {
  return path.join(repoRoot, ".multipeer", "processes.json");
}

function profileStatePath() {
  return path.join(repoRoot, ".multipeer", "profile-state.json");
}

function saveProfileState(entries: ProfileMove[]): void {
  fs.mkdirSync(path.dirname(profileStatePath()), { recursive: true });
  fs.writeFileSync(
    profileStatePath(),
    JSON.stringify(entries, null, 2),
    "utf8",
  );
}

function loadProfileState(): ProfileMove[] {
  if (!fs.existsSync(profileStatePath())) {
    return [];
  }
  const parsed: unknown = JSON.parse(
    fs.readFileSync(profileStatePath(), "utf8"),
  );
  return Array.isArray(parsed) ? (parsed as ProfileMove[]) : [];
}

function restoreQuickConnect() {
  for (const move of loadProfileState()) {
    if (!fs.existsSync(move.to) || fs.existsSync(move.from)) {
      continue;
    }
    fs.renameSync(move.to, move.from);
  }
  saveProfileState([]);
}

export function disableQuickConnect(profilePath: string): ProfileMove[] {
  const pluginsRoot = path.join(profilePath, "BepInEx", "plugins");
  if (!fs.existsSync(pluginsRoot)) {
    return [];
  }
  const moved: ProfileMove[] = [];
  for (const child of fs.readdirSync(pluginsRoot, { withFileTypes: true })) {
    const candidate = path.join(pluginsRoot, child.name);
    if (
      !child.isDirectory() ||
      child.name.endsWith(".multipeer-disabled") ||
      !containsFileNamed(candidate, "QuickConnect.dll")
    ) {
      continue;
    }
    const disabled = `${candidate}.multipeer-disabled`;
    assertPathWithin(pluginsRoot, candidate);
    assertPathWithin(pluginsRoot, disabled);
    if (fs.existsSync(disabled)) {
      continue;
    }
    fs.renameSync(candidate, disabled);
    moved.push({ from: candidate, to: disabled });
  }
  return moved;
}

function loadLedger(): ProcessLedgerEntry[] {
  const ledger = ledgerPath();
  if (!fs.existsSync(ledger)) {
    return [];
  }
  return JSON.parse(fs.readFileSync(ledger, "utf8")) as ProcessLedgerEntry[];
}

export function printLogPaths(
  entries: Array<
    Pick<ProcessLedgerEntry, "role" | "character" | "logs">
  >,
): void {
  if (entries.length === 0) {
    return;
  }

  console.log("MultiPeer log paths (copy/paste for AI):");
  const ordered = [...entries].sort((left, right) => {
    if (left.role === "dedicated") return -1;
    if (right.role === "dedicated") return 1;
    const leftNumber = Number(left.role.match(/^peer-(\d+)$/)?.[1] ?? 0);
    const rightNumber = Number(right.role.match(/^peer-(\d+)$/)?.[1] ?? 0);
    return leftNumber - rightNumber || left.role.localeCompare(right.role);
  });

  for (const entry of ordered) {
    const character = entry.character ? ` (${entry.character})` : "";
    const label = `${entry.role}${character}`;
    const logs = entry.logs || {};
    if (logs.bepinex) {
      console.log(`${label} BepInEx: ${logs.bepinex}`);
    }
    if (logs.player) {
      console.log(`${label} Player: ${logs.player}`);
    }
  }
}

function saveLedger(entries: ProcessLedgerEntry[]): void {
  const ledger = ledgerPath();
  fs.mkdirSync(path.dirname(ledger), { recursive: true });
  fs.writeFileSync(ledger, JSON.stringify(entries, null, 2), "utf8");
}

let cachedPowerShellExecutable: string | undefined;

export function resolvePowerShellExecutable(): string {
  if (cachedPowerShellExecutable) {
    return cachedPowerShellExecutable;
  }
  const pwshCheck = spawnSync("where.exe", ["pwsh.exe"], {
    encoding: "utf8",
    stdio: "ignore",
  });
  cachedPowerShellExecutable =
    pwshCheck.status === 0 ? "pwsh.exe" : "powershell.exe";
  return cachedPowerShellExecutable;
}

function getProcessDetails(pid: number):
  | {
    executablePath: string;
    commandLine: string;
  }
  | undefined {
  try {
    const output = execFileSync(
      resolvePowerShellExecutable(),
      [
        "-NoProfile",
        "-Command",
        `(Get-CimInstance Win32_Process -Filter "ProcessId=${pid}").ExecutablePath + "|" + (Get-CimInstance Win32_Process -Filter "ProcessId=${pid}").CommandLine`,
      ],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    ).trim();
    const separator = output.indexOf("|");
    if (separator < 0) return undefined;
    return {
      commandLine: output.slice(separator + 1).trim(),
      executablePath: output.slice(0, separator).trim(),
    };
  } catch {
    return undefined;
  }
}

function isLauncherTabCommandLine(
  commandLine: string,
  runId?: string,
): boolean {
  if (runId && commandLine.includes(runId)) {
    return true;
  }
  const lower = commandLine.toLocaleLowerCase();
  return (
    lower.includes("launch-dedicated-server.ps1") ||
    lower.includes("logvalheim.ps1") ||
    (lower.includes("get-content") && lower.includes("logoutput.log"))
  );
}

function stopOrphanedLauncherTabs(): void {
  try {
    const command =
      "Get-CimInstance Win32_Process -Filter \"Name='pwsh.exe' OR Name='powershell.exe'\" | " +
      "Where-Object { $_.CommandLine -and (" +
      "$_.CommandLine -match 'launch-dedicated-server\\.ps1' -or " +
      "$_.CommandLine -match 'logValheim\\.ps1' -or " +
      "($_.CommandLine -match 'Get-Content' -and $_.CommandLine -match 'LogOutput\\.log')" +
      ") } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }";
    execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", command],
      {
        stdio: "ignore",
      },
    );
  } catch {
    // Ignore errors when no orphaned launcher tabs exist.
  }
}

export function closeLauncherTerminalWindows(): void {
  try {
    const csPath = path
      .join(__dirname, "LauncherWtWindowCloser.cs")
      .replace(/'/g, "''");
    const command = `Add-Type -Path '${csPath}'; [ValheimLauncher.LauncherWtWindowCloser]::CloseLauncherWindows()`;
    execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", command],
      {
        stdio: "ignore",
      },
    );
  } catch {
    // Ignore errors when no Windows Terminal windows are open or Win32 API is unavailable.
  }
}

export function stopManagedProcesses(
  entries: ProcessLedgerEntry[] = loadLedger(),
  {
    dryRun = false,
    extraExecutables = [],
  }: { dryRun?: boolean; extraExecutables?: string[] } = {},
): void {
  const sorted = [...entries].sort(
    (left, right) =>
      (left.role === "dedicated" ? 1 : -1) -
      (right.role === "dedicated" ? 1 : -1),
  );
  if (!dryRun) {
    captureManagedWindowLayouts(sorted);
  }
  const executablesToStop = new Set<string>(
    extraExecutables.filter((exe) => Boolean(exe)),
  );
  for (const entry of sorted) {
    if (entry.executable) {
      executablesToStop.add(entry.executable);
    }
    if (dryRun) {
      continue;
    }
    for (const pid of new Set(entry.tabPids ?? [])) {
      const details = getProcessDetails(pid);
      if (
        details &&
        isLauncherTabCommandLine(details.commandLine, entry.runId)
      ) {
        try {
          execFileSync("taskkill", ["/PID", String(pid), "/T", "/F"], {
            stdio: "ignore",
          });
        } catch {
          // The process may already have exited or been reused.
        }
      }
    }
    if (entry.pid) {
      const details = getProcessDetails(entry.pid);
      const executableMatches =
        details?.executablePath &&
        details.executablePath.toLocaleLowerCase() ===
        entry.executable.toLocaleLowerCase();
      if (executableMatches) {
        try {
          execFileSync("taskkill", ["/PID", String(entry.pid), "/T", "/F"], {
            stdio: "ignore",
          });
        } catch {
          // The process may already have exited or been reused.
        }
      }
    }
    if (entry.terminalPid) {
      const details = getProcessDetails(entry.terminalPid);
      if (
        details?.commandLine &&
        isLauncherTabCommandLine(details.commandLine, entry.runId)
      ) {
        try {
          execFileSync(
            "taskkill",
            ["/PID", String(entry.terminalPid), "/T", "/F"],
            { stdio: "ignore" },
          );
        } catch {
          // The terminal may already have exited or been reused.
        }
      }
    }
  }
  if (!dryRun) {
    for (const executablePath of executablesToStop) {
      stopProcessesAtPath(executablePath);
    }
    stopOrphanedLauncherTabs();
    closeLauncherTerminalWindows();
    saveLedger([]);
  }
}

export function isServerReady(
  item: Pick<TopologyEntry, "world" | "logs">,
): boolean {
  return Object.values(item.logs || {}).some((logPath) => {
    if (!fs.existsSync(logPath)) {
      return false;
    }
    const text = fs.readFileSync(logPath, "utf8");
    const marker = text.match(
      /\[MultiPeerVerify\] serverWorld=(\S+) worldUid=(\d+) seed=(\S+)/,
    );
    if (marker && !logPath.toLocaleLowerCase().endsWith("logoutput.log")) {
      return marker[1] === item.world;
    }
    const nativeLoad = text.match(/ZNet\.LoadWorld:\s+(\S+)\s+\(/);
    return Boolean(nativeLoad && nativeLoad[1] === item.world);
  });
}

function waitForServerReady(
  item: LaunchPlanItem,
  timeoutSeconds: number,
  onProgress?: (message: string) => void,
): void {
  const deadline = Date.now() + timeoutSeconds * 1000;
  const positions = new Map();
  const startedAt = Date.now();
  let lastElapsedSeconds = -1;
  while (Date.now() < deadline) {
    const elapsedSeconds = Math.max(
      0,
      Math.floor((Date.now() - startedAt) / 1000),
    );
    if (elapsedSeconds !== lastElapsedSeconds) {
      lastElapsedSeconds = elapsedSeconds;
      onProgress?.(
        `Waiting for dedicated server '${item.world}' (${elapsedSeconds}/${timeoutSeconds}s)`,
      );
    }
    for (const [_kind, logPath] of Object.entries(item.logs || {})) {
      if (!fs.existsSync(logPath)) {
        continue;
      }
      const start = positions.get(logPath) || 0;
      const buffer = fs.readFileSync(logPath);
      if (buffer.length <= start) {
        continue;
      }
      positions.set(logPath, buffer.length);
      for (const _line of buffer
        .subarray(start)
        .toString("utf8")
        .split(/\r?\n/)
        .filter(Boolean)) {
        onProgress?.(_line);
      }
    }
    if (isServerReady(item)) {
      return;
    }
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 250);
  }
  throw new Error(
    `Dedicated server '${item.world}' did not become ready within ${timeoutSeconds}s.`,
  );
}

function startPlan(
  plan: LaunchPlanItem[],
  options: LauncherOptions,
  onProgress?: (message: string) => void,
): void {
  const entries: ProcessLedgerEntry[] = [];
  let launchedPeerCount = 0;
  const dedicated = plan.find((item) => item.role === "dedicated");
  const windowLayouts = options.mode === "multipeer" ? loadWindowLayouts() : {};
  const runId = crypto.randomUUID();
  const topologyTerminal = dedicated
    ? startTopologyTerminal(plan, runId)
    : undefined;
  for (const item of plan) {
    if (!fs.existsSync(item.executable)) {
      throw new Error(`Executable does not exist: ${item.executable}`);
    }
    onProgress?.(
      `Starting ${item.role}${item.character ? `:${item.character}` : ""}`,
    );
    const processId =
      item.role === "dedicated"
        ? topologyTerminal?.serverPid
        : (() => {
          const child = spawn(item.executable, item.args, {
            cwd: item.cwd,
            detached: true,
            env: { ...process.env, ...item.env },
            stdio: "ignore",
            windowsHide: false,
          });
          child.unref();
          if (child.pid === undefined) {
            throw new Error(
              `Failed to start ${item.role}: no process ID was returned.`,
            );
          }
          return child.pid;
        })();
    if (processId === undefined || processId === 0) {
      throw new Error(
        `Failed to start ${item.role}: no process ID was returned.`,
      );
    }
    onProgress?.(
      `Started ${item.role}${item.character ? `:${item.character}` : ""} (PID ${processId})`,
    );
    entries.push({
      character: item.character,
      executable: item.executable,
      logs: item.logs,
      pid: processId,
      profilePath: item.profilePath,
      role: item.role,
      runId: item.role === "dedicated" ? runId : undefined,
      startedAt: new Date().toISOString(),
      tabPids:
        item.role === "dedicated" ? topologyTerminal?.tabPids : undefined,
      terminalPid:
        item.role === "dedicated" ? topologyTerminal?.terminalPid : undefined,
      windowKey: item.windowKey,
      world: item.world,
    });
    saveLedger(entries);
    if (
      item.role !== "dedicated" &&
      (item.windowTitle ||
        (options.mode === "multipeer" &&
          item.windowKey &&
          windowLayouts[item.windowKey]))
    ) {
      const savedLayout = item.windowKey
        ? windowLayouts[item.windowKey]
        : undefined;
      const windowTimeoutMs = Math.max(
        15000,
        Math.min(options.readyTimeoutSeconds * 1000, 60000),
      );
      if (
        !configureClientWindow(
          processId,
          item.windowTitle,
          savedLayout,
          windowTimeoutMs,
        )
      ) {
        onProgress?.(
          `Window handle not ready within ${Math.round(windowTimeoutMs / 1000)}s for ${item.role} (PID ${processId})`,
        );
      }
    }
    const launchClientAlongsideServer =
      options.mode === "clientDedicated" ||
      options.mode === "clientServer" ||
      options.mode === "dedicated";
    if (item.role === "dedicated") {
      saveLedger(entries);
      const hasClientInPlan = plan.some((entry) => entry.role === "client");
      if (!launchClientAlongsideServer || !hasClientInPlan) {
        try {
          waitForServerReady(item, options.readyTimeoutSeconds, onProgress);
          onProgress?.(
            `Dedicated server ready: '${item.world}' (PID ${processId})`,
          );
        } catch (error) {
          stopManagedProcesses(entries);
          throw error;
        }
      }
    } else if (
      item.role.startsWith("peer-") ||
      ((options.mode === "dedicated" ||
        options.mode === "clientDedicated" ||
        options.mode === "clientServer") &&
        item.role === "client" &&
        Boolean(item.character))
    ) {
      try {
        waitForPeerReady(item, options.readyTimeoutSeconds, onProgress);
        if (
          item.windowTitle ||
          (options.mode === "multipeer" &&
            item.windowKey &&
            windowLayouts[item.windowKey])
        ) {
          const savedLayout = item.windowKey
            ? windowLayouts[item.windowKey]
            : undefined;
          configureClientWindow(processId, item.windowTitle, savedLayout, 2000);
        }
        onProgress?.(
          `${item.role}${item.character ? `:${item.character}` : ""} connected`,
        );
      } catch (error) {
        stopManagedProcesses(entries);
        throw error;
      }
      launchedPeerCount += 1;
      if (
        launchedPeerCount <
        plan.filter((entry) => entry.role.startsWith("peer-")).length
      ) {
        sleep(options.peerLaunchDelaySeconds);
      }
    }
  }

  function sleep(seconds: number): void {
    if (seconds <= 0) return;
    Atomics.wait(
      new Int32Array(new SharedArrayBuffer(4)),
      0,
      0,
      seconds * 1000,
    );
  }

  function waitForPeerReady(
    item: LaunchPlanItem,
    timeoutSeconds: number,
    onProgress?: (message: string) => void,
  ): void {
    const deadline = Date.now() + timeoutSeconds * 1000;
    const startedAt = Date.now();
    let lastElapsedSeconds = -1;
    while (Date.now() < deadline) {
      const logText = readItemLogs(item);
      const elapsedSeconds = Math.max(
        0,
        Math.floor((Date.now() - startedAt) / 1000),
      );
      if (elapsedSeconds !== lastElapsedSeconds) {
        lastElapsedSeconds = elapsedSeconds;
        onProgress?.(
          `Waiting for ${item.role}${item.character ? `:${item.character}` : ""} (${elapsedSeconds}/${timeoutSeconds}s)`,
        );
      }
      if (isPeerConnected(item, logText)) {
        return;
      }
      if (
        /DirectWorld exhausted connection retries|OnApplicationQuit/.test(
          logText,
        )
      ) {
        throw new Error(
          `${item.role}:${item.character} failed to connect during startup. See ${item.logs.player}.`,
        );
      }

      sleep(0.25);
    }
    throw new Error(
      `${item.role}:${item.character} did not connect within ${timeoutSeconds}s.`,
    );
  }
}

export function isPeerConnected(
  item: Pick<LaunchPlanItem, "character">,
  logText: string,
): boolean {
  return (
    logText.includes("[MultiPeerVerify] connected=true") &&
    (!item.character ||
      logText
        .toLocaleLowerCase()
        .includes(`character=${item.character.toLocaleLowerCase()}`))
  );
}

function readItemLogs(item: LaunchPlanItem): string {
  return Object.values(item.logs)
    .filter((logPath) => fs.existsSync(logPath))
    .map((logPath) => fs.readFileSync(logPath, "utf8"))
    .join("\n");
}

function quotePowerShellArgument(value: string): string {
  return `'${value.replace(/'/g, "''")}'`;
}

export function createDedicatedTerminalArgs(
  item: LaunchPlanItem,
  runId = "test-run",
): string[] {
  const launchFile = path.join(repoRoot, ".multipeer", "dedicated-launch.json");
  fs.mkdirSync(path.dirname(launchFile), { recursive: true });
  fs.writeFileSync(
    launchFile,
    JSON.stringify(
      {
        args: item.args,
        cwd: item.cwd,
        executable: item.executable,
        runId,
      },
      null,
      2,
    ),
    "utf8",
  );
  const shell = resolvePowerShellExecutable();
  const profileArgs = shell === "pwsh.exe" ? ["-p", "PowerShell"] : [];
  return [
    "-w",
    "new",
    ...profileArgs,
    "--title",
    "Valheim Dedicated Server",
    "--suppressApplicationTitle",
    shell,
    "-NoProfile",
    "-File",
    path.join(repoRoot, "scripts", "launch-dedicated-server.ps1"),
    "-LaunchFile",
    launchFile,
  ];
}

export function createTopologyTerminalArgs(
  plan: LaunchPlanItem[],
  runId = "test-run",
): string[] {
  const dedicated = plan.find((item) => item.role === "dedicated");
  if (!dedicated) {
    return [];
  }
  const args = createDedicatedTerminalArgs(dedicated, runId);
  for (const item of plan) {
    const label =
      item.role === "dedicated"
        ? "Dedicated"
        : item.role === "host" || item.role === "original"
          ? "Original"
          : item.role;
    const logTabs =
      item.role === "dedicated"
        ? [
          {
            logPath: item.logs.bepinex,
            title: "Dedicated - BepInEx",
          },
        ]
        : [
          {
            logPath: item.logs.player,
            title: `${label} - Player`,
          },
        ];
    const shell = resolvePowerShellExecutable();
    const profileArgs = shell === "pwsh.exe" ? ["-p", "PowerShell"] : [];
    for (const tab of logTabs) {
      args.push(
        ";",
        "new-tab",
        ...profileArgs,
        "--title",
        tab.title,
        "--suppressApplicationTitle",
        shell,
        "-NoProfile",
        "-File",
        path.join(repoRoot, "logValheim.ps1"),
        "-LogPath",
        tab.logPath,
      );
    }
  }
  const combinedPaths = plan
    .map((item) =>
      item.role === "dedicated" ? item.logs.bepinex : item.logs.player,
    )
    .map(quotePowerShellArgument)
    .join(",");
  const combinedShell = resolvePowerShellExecutable();
  const combinedProfileArgs =
    combinedShell === "pwsh.exe" ? ["-p", "PowerShell"] : [];
  args.push(
    ";",
    "new-tab",
    ...combinedProfileArgs,
    "--title",
    "Combined Logs",
    "--suppressApplicationTitle",
    combinedShell,
    "-NoProfile",
    "-Command",
    `Get-Content -LiteralPath @(${combinedPaths}) -Wait -Tail 300`,
  );
  return args;
}

function findProcessPidsAtPath(executablePath: string): number[] {
  const escapedPath = executablePath.replace(/'/g, "''");
  const command =
    `$target='${escapedPath}'; ` +
    "Get-CimInstance Win32_Process | " +
    "Where-Object { $_.ExecutablePath -and " +
    "[IO.Path]::GetFullPath($_.ExecutablePath) -eq [IO.Path]::GetFullPath($target) } | " +
    "ForEach-Object { $_.ProcessId }";
  try {
    return execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", command],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    )
      .split(/\r?\n/)
      .map((line) => Number.parseInt(line.trim(), 10))
      .filter((pid) => Number.isInteger(pid));
  } catch {
    return [];
  }
}

function findTerminalWindowPid(serverPid: number): number | undefined {
  const command =
    `$targetPid=${serverPid}; ` +
    "for($i=0;$i -lt 20 -and $targetPid;$i++){ " +
    '$process=Get-CimInstance Win32_Process -Filter \\"ProcessId=$targetPid\\"; ' +
    "if(!$process){break}; " +
    'Write-Output \\"$($process.Name)|$($process.ProcessId)\\"; ' +
    "if($process.Name -ieq 'WindowsTerminal.exe' -or $process.Name -ieq 'wt.exe'){break}; " +
    "$targetPid=$process.ParentProcessId " +
    "}";
  try {
    const output = execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", command],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    );
    for (const line of output.split(/\r?\n/)) {
      const [name, pidText] = line.split("|");
      const pid = Number.parseInt(pidText ?? "", 10);
      if (
        (name?.toLocaleLowerCase() === "windowsterminal.exe" ||
          name?.toLocaleLowerCase() === "wt.exe") &&
        Number.isInteger(pid)
      ) {
        return pid;
      }
    }
  } catch {
    return undefined;
  }
  return undefined;
}

function isWindowsTerminalHost(pid: number): boolean {
  try {
    const name = execFileSync(
      resolvePowerShellExecutable(),
      [
        "-NoProfile",
        "-Command",
        `(Get-CimInstance Win32_Process -Filter "ProcessId=${pid}").Name`,
      ],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    ).trim();
    return name.toLocaleLowerCase() === "windowsterminal.exe";
  } catch {
    return false;
  }
}

function waitForTerminalWindowPid(serverPid: number): number | undefined {
  for (let index = 0; index < 20; index += 1) {
    const terminalPid = findTerminalWindowPid(serverPid);
    if (terminalPid && terminalPid !== serverPid) {
      return terminalPid;
    }
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 250);
  }
  return undefined;
}

function waitForServerProcess(executablePath: string): number | undefined {
  for (let index = 0; index < 40; index += 1) {
    const pids = findProcessPidsAtPath(executablePath);
    if (pids.length > 0) {
      return pids[0];
    }
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 250);
  }
  return undefined;
}

function findPowerShellPids(): number[] {
  try {
    return execFileSync(
      resolvePowerShellExecutable(),
      [
        "-NoProfile",
        "-Command",
        "Get-CimInstance Win32_Process -Filter \"Name='pwsh.exe' OR Name='powershell.exe'\" | ForEach-Object { $_.ProcessId }",
      ],
      {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      },
    )
      .split(/\r?\n/)
      .map((line) => Number.parseInt(line.trim(), 10))
      .filter((pid) => Number.isInteger(pid));
  } catch {
    return [];
  }
}

interface TopologyTerminalResult {
  serverPid: number;
  tabPids: number[];
  terminalPid?: number;
}

function startTopologyTerminal(
  plan: LaunchPlanItem[],
  runId: string,
): TopologyTerminalResult | undefined {
  const dedicated = plan.find((item) => item.role === "dedicated");
  if (!dedicated) {
    return undefined;
  }
  const terminalCheck = spawnSync("where.exe", ["wt.exe"], {
    encoding: "utf8",
    stdio: "ignore",
  });
  if (terminalCheck.status === 0) {
    const powerShellBefore = new Set(findPowerShellPids());
    const terminalEnvironment = { ...process.env };
    delete terminalEnvironment.WT_SESSION;
    delete terminalEnvironment.WT_PROFILE_ID;
    delete terminalEnvironment.WT_TAB_ID;
    const terminal = spawn("wt.exe", createTopologyTerminalArgs(plan, runId), {
      detached: true,
      env: terminalEnvironment,
      stdio: "ignore",
      windowsHide: false,
    });
    terminal.unref();
    const serverPid =
      waitForServerProcess(dedicated.executable) ?? terminal.pid ?? 0;
    for (let index = 0; index < 20; index += 1) {
      const powerShellAfter = findPowerShellPids();
      if (powerShellAfter.some((pid) => !powerShellBefore.has(pid))) {
        break;
      }
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 250);
    }
    const tabPids = findPowerShellPids().filter(
      (pid) => !powerShellBefore.has(pid),
    );
    const discoveredTerminalPid =
      serverPid > 0
        ? (waitForTerminalWindowPid(serverPid) ?? terminal.pid)
        : terminal.pid;
    return {
      serverPid,
      tabPids,
      terminalPid:
        discoveredTerminalPid && !isWindowsTerminalHost(discoveredTerminalPid)
          ? discoveredTerminalPid
          : undefined,
    };
  }

  const child = spawn(dedicated.executable, dedicated.args, {
    cwd: dedicated.cwd,
    detached: true,
    env: { ...process.env, ...dedicated.env },
    stdio: "inherit",
    windowsHide: false,
  });
  child.unref();
  return {
    serverPid: child.pid ?? 0,
    tabPids: [],
  };
}

function stopProcessesAtPath(executablePath: string): void {
  try {
    const escapedPath = executablePath.replace(/'/g, "''");
    const command =
      `$target='${escapedPath}'; ` +
      "Get-CimInstance Win32_Process | " +
      "Where-Object { $_.ExecutablePath -and " +
      "[IO.Path]::GetFullPath($_.ExecutablePath) -eq [IO.Path]::GetFullPath($target) } | " +
      "ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }";
    execFileSync(
      resolvePowerShellExecutable(),
      ["-NoProfile", "-Command", command],
      {
        stdio: "ignore",
      },
    );
  } catch {
    // Ignore errors when no matching process is running.
  }
}

export function clearLogFile(logPath: string): void {
  for (let attempt = 0; attempt < 20; attempt += 1) {
    try {
      fs.writeFileSync(logPath, "", "utf8");
      return;
    } catch (error) {
      const code =
        error instanceof Error && "code" in error ? String(error.code) : "";
      if (code !== "EBUSY" && code !== "EPERM") {
        throw error;
      }
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 100);
    }
  }
  throw new Error(`Log file remained locked after shutdown: ${logPath}`);
}

export async function launch(
  options: LauncherOptions,
): Promise<LaunchPlanItem[]> {
  const plan = createLaunchPlan(options);
  if (options.dryRun) {
    console.log(JSON.stringify(plan, null, 2));
    printLogPaths(plan);
    return plan;
  }

  await new Listr(
    [
      {
        task: () => {
          assertCharactersExist(options, plan);
          assertWorldExists(options);
          assertPluginDllHashesMatch(options, plan, false);
        },
        title: "Validate launcher configuration",
      },
      {
        enabled: () => !options.noLaunch,
        task: () => {
          stopManagedProcesses(loadLedger(), {
            extraExecutables: plan.map((item) => item.executable),
          });
          restoreQuickConnect();
        },
        title: "Stop previous launcher processes",
      },
      {
        enabled: () =>
          options.mode === "multipeer" ||
          options.mode === "singleplayer" ||
          ((options.mode === "dedicated" ||
            options.mode === "clientDedicated" ||
            options.mode === "clientServer") &&
            Boolean(options.character || options.originalCharacter)),
        task: () => {
          if (options.mode === "multipeer") {
            prepareProfiles(options, plan);
            return;
          }
          prepareDedicatedProfile(options);
        },
        title: "Prepare isolated profiles",
      },
      {
        enabled: () =>
          options.mode === "multipeer" ||
          options.mode === "clientDedicated" ||
          options.mode === "clientServer",
        task: () => {
          assertPluginDllHashesMatch(options, plan, true);
        },
        title: "Verify server and client plugin DLL hashes",
      },
      {
        enabled: () => !options.noLaunch,
        task: (_context, task) => {
          for (const item of plan) {
            fs.mkdirSync(path.dirname(item.logs.player), { recursive: true });
            fs.mkdirSync(path.dirname(item.logs.bepinex), { recursive: true });
            for (const logPath of Object.values(item.logs)) {
              clearLogFile(logPath);
            }
          }
          startPlan(plan, options, (message) => {
            task.output = message;
          });
        },
        title: "Start Valheim topology",
      },
    ],
    {
      exitOnError: true,
    },
  ).run();

  printLogPaths(loadLedger().length > 0 ? loadLedger() : plan);

  if (options.followLogs && !options.noLaunch) {
    streamLogs(loadLedger());
  }

  return plan;
}

export async function main(args: string[]): Promise<void> {
  const options = parseLauncherArgs(args);
  if (options.command === "help") {
    printLauncherHelp();
    return;
  }
  if (options.command === "stop") {
    stopManagedProcesses(loadLedger(), {
      extraExecutables: [
        path.join(options.serverPath, "valheim_server.exe"),
        path.join(options.gamePath, "valheim.exe"),
      ],
    });
    restoreQuickConnect();
    return;
  }
  if (options.command === "status") {
    const entries = loadLedger();
    printLogPaths(entries);
    console.log(JSON.stringify(entries, null, 2));
    return;
  }
  if (options.command === "logs") {
    const entries = loadLedger();
    printLogPaths(entries);
    streamLogs(entries);
    return;
  }
  if (options.command === "verify") {
    const entries = loadLedger();
    printLogPaths(entries);
    verifyTopology(entries);
    return;
  }
  if (options.command === "snapshot") {
    console.log(JSON.stringify(snapshotWindowLayouts(loadLedger()), null, 2));
    return;
  }
  if (options.command === "restoreSnapshot") {
    const restored = restoreWindowLayouts(loadLedger());
    console.log(JSON.stringify(restored, null, 2));
    return;
  }
  await launch(options);
}

export function snapshotWindowLayouts(
  entries: ProcessLedgerEntry[],
  filePath: string = windowLayoutsPath(),
): Record<string, WindowLayout> {
  if (entries.length === 0) {
    throw new Error("No active MultiPeer process ledger was found.");
  }
  return captureManagedWindowLayouts(entries, filePath);
}

export function restoreWindowLayouts(
  entries: ProcessLedgerEntry[],
  filePath: string = windowLayoutsPath(),
): string[] {
  if (entries.length === 0) {
    throw new Error("No active MultiPeer process ledger was found.");
  }
  const layouts = loadWindowLayouts(filePath);
  const restored: string[] = [];
  for (const entry of entries) {
    if (entry.role === "dedicated" || !Number.isInteger(entry.pid) || entry.pid <= 0) {
      continue;
    }
    const key = getWindowLayoutKey(entry);
    const peerMatch = entry.role.match(/^peer-(\d+)$/);
    const title = peerMatch
      ? formatClientWindowTitle(
          Number(peerMatch[1]),
          entry.character ?? "",
          entry.role,
        )
      : key === "host" || key === "original"
        ? formatClientWindowTitle(0, entry.character ?? "", entry.role)
        : undefined;
    const layout = key ? layouts[key] : undefined;
    if (configureClientWindow(entry.pid, title, layout, 2000)) {
      restored.push(key ?? entry.role);
    }
  }
  return restored;
}

export function verifyTopology(
  entries: TopologyEntry[],
  readText: (file: string) => string = (file) => fs.readFileSync(file, "utf8"),
): boolean {
  if (entries.length === 0) {
    throw new Error("No active MultiPeer process ledger was found.");
  }
  const server = entries.find((entry) => entry.role === "dedicated");
  if (!server) {
    throw new Error(
      "No dedicated server is present in the MultiPeer topology.",
    );
  }
  const readLogs = (entry: TopologyEntry): string =>
    (Object.values(entry.logs || {}) as string[])
      .filter((file) => fs.existsSync(file))
      .map(readText)
      .join("\n");
  const serverMarker = readLogs(server).match(
    /\[MultiPeerVerify\] serverWorld=(\S+) worldUid=(\d+) seed=(\S+)/,
  );
  const nativeServerLoad = readLogs(server).match(
    /ZNet\.LoadWorld:\s+(\S+)\s+\([^)]+\),\s+save number\s+(\d+)/,
  );
  if (!serverMarker && !nativeServerLoad) {
    throw new Error(
      "The dedicated server has not reported its loaded world yet.",
    );
  }
  const loadedWorld = serverMarker?.[1] || nativeServerLoad?.[1];
  const serverWorldUid = serverMarker?.[2];
  if (server.world && loadedWorld !== server.world) {
    throw new Error(
      `Dedicated server loaded '${loadedWorld}' but expected '${server.world}'.`,
    );
  }

  const peers = entries.filter((entry) => entry.role.startsWith("peer-"));
  if (peers.length === 0) {
    throw new Error("No MultiPeer client peers are present in the topology.");
  }
  for (const peer of peers) {
    const text = readLogs(peer);
    if (/ZNet\.LoadWorld:/.test(text)) {
      throw new Error(
        `${peer.role} loaded a local world and did not remain a client.`,
      );
    }
    const marker = text.match(
      /\[MultiPeerVerify\] connected=true character=(\S+) world=(\S+) worldUid=(\d+)/,
    );
    if (!marker) {
      throw new Error(
        `${peer.role} has not completed a verified server connection.`,
      );
    }
    if (marker[1].toLocaleLowerCase() !== peer.character?.toLocaleLowerCase()) {
      throw new Error(
        `${peer.role} connected as '${marker[1]}' but expected '${peer.character}'.`,
      );
    }
    if (serverWorldUid && marker[3] !== serverWorldUid) {
      throw new Error(
        `${peer.role} connected to world UID ${marker[3]} instead of server UID ${serverWorldUid}.`,
      );
    }
  }
  return true;
}

export function streamLogs(entries: ProcessLedgerEntry[]): void {
  if (entries.length === 0) {
    throw new Error("No active MultiPeer process ledger was found.");
  }
  const positions = new Map();
  const combinedPath = path.join(
    repoRoot,
    ".multipeer",
    "logs",
    "combined.log",
  );
  fs.mkdirSync(path.dirname(combinedPath), { recursive: true });
  fs.writeFileSync(combinedPath, "", "utf8");

  const tick = () => {
    for (const entry of entries) {
      const label = entry.character
        ? `${entry.role}:${entry.character}`
        : entry.role;
      for (const [kind, logPath] of Object.entries(entry.logs || {})) {
        if (!fs.existsSync(logPath)) {
          continue;
        }
        const start = positions.get(logPath) || 0;
        const buffer = fs.readFileSync(logPath);
        if (buffer.length <= start) {
          continue;
        }
        const text = buffer.subarray(start).toString("utf8");
        positions.set(logPath, buffer.length);
        for (const line of text.split(/\r?\n/).filter(Boolean)) {
          const formatted = `[${new Date().toISOString()}] [${label}] [${kind}] ${line}\n`;
          process.stdout.write(`${logColor(entry.role)}${formatted}\u001b[0m`);
          fs.appendFileSync(combinedPath, formatted, "utf8");
        }
      }
    }
  };
  tick();
  const timer = setInterval(tick, 250);
  process.once("SIGINT", () => {
    clearInterval(timer);
    process.exit(0);
  });
}

function logColor(role: string): string {
  if (role === "dedicated") return "\u001b[94m";
  if (role === "original" || role === "host") return "\u001b[36m";
  const peerMatch = role.match(/^peer-(\d+)$/);
  if (peerMatch) {
    const colors = [
      "\u001b[32m",
      "\u001b[33m",
      "\u001b[36m",
      "\u001b[92m",
      "\u001b[96m",
    ];
    const index = (Number(peerMatch[1]) - 1) % colors.length;
    return colors[index];
  }
  return "\u001b[37m";
}

if (process.argv[1] && path.resolve(process.argv[1]) === __filename) {
  const rawArgs = process.argv.slice(2);
  main(rawArgs.length === 0 ? ["launch", "normal"] : rawArgs).catch(
    (error: unknown) => {
      console.error(error instanceof Error ? error.message : String(error));
      process.exitCode = 1;
    },
  );
}

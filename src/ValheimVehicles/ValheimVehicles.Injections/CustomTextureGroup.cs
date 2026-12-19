using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Jotunn.Utils;
using UnityEngine;
using ValheimVehicles.Compat;
using ValheimVehicles.BepInExConfig;
using Paths = BepInEx.Paths;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Injections;

public class CustomTextureGroup
{
  private static readonly string[] m_validExtensions =
    new string[3] { ".png", ".jpg", ".jpeg" };

  private static Dictionary<string, CustomTextureGroup> m_groups = new();

  private Dictionary<string, CustomTexture> m_textureLookUp = new();

  private Dictionary<int, CustomTexture> m_textureHashLookUp = new();

  private List<CustomTexture> m_textures = new();

  public List<CustomTexture> Textures => m_textures;

  public static int GetTextureHash(string name) => name.GetStableHashCode();

  public CustomTexture GetTextureByHash(int hash)
  {
    CustomTexture texture;
    return m_textureHashLookUp.TryGetValue(hash, out texture) ? texture : null;
  }

  public CustomTexture GetTextureByName(string name)
  {
    CustomTexture texture;
    return m_textureLookUp.TryGetValue(name, out texture) ? texture : null;
  }

  public static CustomTextureGroup? Get(string groupName)
  {
    if (m_groups.TryGetValue(groupName, out var group)) return group;

    return null;
  }

  public static CustomTextureGroup GetOrCreate(string groupName)
  {
    if (!m_groups.TryGetValue(groupName, out var group))
    {
      group = new CustomTextureGroup();
      m_groups.Add(groupName, group);
    }

    return group;
  }

  public static void ClearGroups()
  {
    m_groups.Clear();
  }

  public static bool IsSupportedTextureFile(string file)
  {
    if (string.IsNullOrWhiteSpace(file)) return false;

    var ext = Path.GetExtension(file);
    return m_validExtensions.Contains(ext, StringComparer.InvariantCultureIgnoreCase) &&
           !Path.GetFileNameWithoutExtension(file)
             .EndsWith("_normal", StringComparison.InvariantCultureIgnoreCase);
  }

  public static string[] GetFilesFromDirectory(string groupDirectory)
  {
    if (string.IsNullOrWhiteSpace(groupDirectory) || !Directory.Exists(groupDirectory))
      return Array.Empty<string>();

    return Directory.GetFiles(groupDirectory);
  }

  [ExcludeFromCodeCoverage]
  public static string[] GetFiles(string groupName, string modFolderName)
  {
    var groupDirectory = Path.Combine(Paths.PluginPath, modFolderName, "Assets", groupName);
    return GetFilesFromDirectory(groupDirectory);
  }

  [ExcludeFromCodeCoverage]
  public static CustomTextureGroup Load(string groupName)
  {
    var group = GetOrCreate(groupName);
    var files = Array.Empty<string>();

    var modFolderName = ModSupportConfig.PluginFolderName.Value;
    if (modFolderName != "" &&
        Directory.Exists(Path.Combine(Paths.PluginPath, modFolderName)))
    {
      Logger.LogDebug(
        "PluginFolderName path detected, resolving optional custom textures from that folder");
      files = GetFiles(groupName, modFolderName);
    }
    else
    {
      foreach (var possibleModFolderName in ValheimRAFT_API.possibleModFolderNames)
      {
        if (!Directory.Exists(Path.Combine(Paths.PluginPath, possibleModFolderName)))
          continue;

        files = GetFiles(groupName, possibleModFolderName);
        break;
      }
    }

    foreach (var file in files)
    {
      if (IsSupportedTextureFile(file))
        group.AddTexture(file);
    }

    return group;
  }

  [ExcludeFromCodeCoverage]
  public void AddTexture(string file)
  {
    var name = Path.GetFileNameWithoutExtension(file);
    var ext = Path.GetExtension(file);
    var path = Path.GetDirectoryName(file);
    var texture = new CustomTexture();
    var normal = Path.Combine(path, name + "_normal" + ext);
    if (File.Exists(normal))
      texture.Normal = AssetUtils.LoadTexture(normal, false);

    texture.Texture = AssetUtils.LoadTexture(file, false);
    texture.Texture.name = name;
    AddTexture(name, texture);
  }

  [ExcludeFromCodeCoverage]
  public bool AddTexture(string name, Texture? texture, Texture? normal = null)
  {
    if (string.IsNullOrWhiteSpace(name) || texture == null)
      return false;

    var customTexture = new CustomTexture
    {
      Texture = texture,
      Normal = normal!
    };

    return AddTexture(name, customTexture);
  }

  [ExcludeFromCodeCoverage]
  public void AddTexture(CustomTexture texture)
  {
    if (texture == null || texture.Texture == null) return;
    AddTexture(texture.Texture.name, texture);
  }

  public bool AddTexture(string name, CustomTexture texture)
  {
    if (string.IsNullOrWhiteSpace(name) || texture == null)
      return false;

    if (m_textureLookUp.ContainsKey(name))
      return false;

    m_textureLookUp.Add(name, texture);
    m_textureHashLookUp.Add(name.GetStableHashCode(), texture);
    texture.Index = m_textures.Count;
    m_textures.Add(texture);
    return true;
  }
}
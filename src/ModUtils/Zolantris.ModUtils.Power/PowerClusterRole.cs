// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;

namespace Zolantris.ModUtils.Power
{
  /// <summary>
  /// Role a prefab plays inside a power network cluster.
  /// Allows satellite mods (Logistics, RailSystem, VehicleCore, etc.) to participate
  /// in power clusters without PowerSystem hard-referencing their assemblies.
  /// </summary>
  public enum PowerClusterRole
  {
    None = 0,
    Source = 1,
    Storage = 2,
    Consumer = 3,
    PassiveConsumer = 4,
    Conduit = 5,
    Pylon = 6
  }

  /// <summary>
  /// Describes a prefab from another module that participates in PowerSystem clusters.
  /// </summary>
  public interface IPowerClusterParticipant
  {
    /// <summary>Stable hash code of the prefab name (e.g. <c>prefabName.GetStableHashCode()</c>).</summary>
    int PrefabHash { get; }

    /// <summary>Canonical prefab name.</summary>
    string PrefabName { get; }

    /// <summary>Role this prefab plays when building power network simulation data.</summary>
    PowerClusterRole Role { get; }

    /// <summary>
    /// Optional minimum join range override in meters. Zero or negative uses the default range for <see cref="Role"/>.
    /// </summary>
    float MinJoinRange { get; }
  }

  /// <summary>
  /// Immutable default implementation of <see cref="IPowerClusterParticipant"/>.
  /// </summary>
  public sealed class PowerClusterParticipantDescriptor : IPowerClusterParticipant
  {
    public int PrefabHash { get; }
    public string PrefabName { get; }
    public PowerClusterRole Role { get; }
    public float MinJoinRange { get; }

    public PowerClusterParticipantDescriptor(
      int prefabHash,
      string prefabName,
      PowerClusterRole role,
      float minJoinRange = 0f)
    {
      if (string.IsNullOrWhiteSpace(prefabName))
      {
        throw new ArgumentException("Prefab name must not be null or whitespace.", nameof(prefabName));
      }

      PrefabHash = prefabHash;
      PrefabName = prefabName;
      Role = role;
      MinJoinRange = float.IsNaN(minJoinRange) || float.IsInfinity(minJoinRange) || minJoinRange < 0f
        ? 0f
        : minJoinRange;
    }
  }
}

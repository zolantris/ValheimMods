using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using ValheimVehicles;
using ValheimVehicles.Serialization;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.Shared;

/// <summary>
/// Offline public API / ABI surface contract test (Section 0.4.4).
/// Guards against accidental breaking renames, removals, optional-parameter additions,
/// or major AssemblyVersion drift across Tier-1 libraries and Tier-2 vehicle packages.
/// </summary>
[TestFixture]
public class PublicApiSurfaceContractTests
{
  private static string FindRepoRoot()
  {
    var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
    while (dir != null)
    {
      if (File.Exists(Path.Combine(dir.FullName, "ValheimMods.sln")))
      {
        return dir.FullName;
      }

      dir = dir.Parent;
    }

    Assert.Fail("Could not locate ValheimMods.sln from test directory.");
    return string.Empty;
  }

  public static IEnumerable<string> CollectPublicApiSignatures(Assembly assembly)
  {
    var signatures = new SortedSet<string>(StringComparer.Ordinal);
    Type[] types;
    try
    {
      types = assembly.GetExportedTypes();
    }
    catch (ReflectionTypeLoadException ex)
    {
      types = ex.Types.Where(t => t != null && t.IsPublic).Cast<Type>().ToArray();
    }

    const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    foreach (var type in types)
    {
      var typeName = FormatTypeName(type);
      signatures.Add($"T|{typeName}|{(type.IsInterface ? "iface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class")}");

      foreach (var field in type.GetFields(flags))
      {
        signatures.Add($"F|{typeName}.{field.Name}|{FormatTypeName(field.FieldType)}|{(field.IsStatic ? "static" : "inst")}");
      }

      foreach (var prop in type.GetProperties(flags))
      {
        signatures.Add($"P|{typeName}.{prop.Name}|{FormatTypeName(prop.PropertyType)}|get={prop.GetMethod != null}|set={prop.SetMethod != null}");
      }

      foreach (var ctor in type.GetConstructors(flags))
      {
        signatures.Add($"C|{typeName}..ctor({FormatParameters(ctor.GetParameters())})");
      }

      foreach (var method in type.GetMethods(flags))
      {
        if (method.IsSpecialName) continue;
        var genericArity = method.IsGenericMethodDefinition ? $"`{method.GetGenericArguments().Length}" : string.Empty;
        signatures.Add($"M|{typeName}.{method.Name}{genericArity}({FormatParameters(method.GetParameters())})->{FormatTypeName(method.ReturnType)}");
      }
    }

    return signatures;
  }

  private static string FormatParameters(ParameterInfo[] parameters)
  {
    if (parameters.Length == 0) return string.Empty;
    var sb = new StringBuilder();
    for (var i = 0; i < parameters.Length; i++)
    {
      if (i > 0) sb.Append(',');
      var p = parameters[i];
      sb.Append(FormatTypeName(p.ParameterType));
      if (p.IsOut) sb.Append("[out]");
      else if (p.ParameterType.IsByRef) sb.Append("[ref]");
      if (p.IsOptional || p.HasDefaultValue) sb.Append("[opt]");
    }
    return sb.ToString();
  }

  private static string FormatTypeName(Type? type)
  {
    if (type == null) return "void";
    if (type.IsByRef) return FormatTypeName(type.GetElementType()) + "&";
    if (type.IsArray) return $"{FormatTypeName(type.GetElementType())}[{new string(',', type.GetArrayRank() - 1)}]";
    if (type.IsGenericParameter) return type.Name;
    if (type.IsGenericType)
    {
      var def = type.GetGenericTypeDefinition();
      var baseName = def.FullName ?? def.Name;
      var tick = baseName.IndexOf('`');
      if (tick > 0) baseName = baseName.Substring(0, tick);
      var args = type.GetGenericArguments().Select(FormatTypeName);
      return $"{baseName}<{string.Join(",", args)}>";
    }

    return type.FullName ?? type.Name;
  }

  [Test]
  public void AssemblyVersions_ArePinnedToMajorOnly()
  {
    var tier1 = new[]
    {
      (Name: "Zolantris.ModUtils", Assembly: typeof(IPowerService).Assembly, Expected: new System.Version(1, 0, 0, 0)),
      (Name: "ConvexHullLib", Assembly: typeof(ConvexHullCalculator).Assembly, Expected: new System.Version(1, 0, 0, 0)),
    };

    var tier2 = new[]
    {
      (Name: "VehicleCore", Assembly: typeof(VehicleCoreApi).Assembly),
      (Name: "PowerSystem", Assembly: typeof(global::PowerSystem.PowerSystemPlugin).Assembly),
      (Name: "ValheimRAFT", Assembly: typeof(global::ValheimRAFT.ValheimRaftPlugin).Assembly),
      (Name: "Cannons", Assembly: typeof(global::Cannons.CannonsPlugin).Assembly),
      (Name: "VehicleLand", Assembly: typeof(global::VehicleLand.VehicleLandPlugin).Assembly),
      (Name: "VehicleRails", Assembly: typeof(global::VehicleRails.VehicleRailsPlugin).Assembly),
      (Name: "VehicleTools", Assembly: typeof(global::VehicleTools.VehicleToolsPlugin).Assembly),
      (Name: "VehicleUnderwater", Assembly: typeof(global::VehicleUnderwater.VehicleUnderwaterPlugin).Assembly),
      (Name: "SwivelMechanisms", Assembly: typeof(global::SwivelMechanisms.SwivelMechanismsPlugin).Assembly),
    };

    Assert.Multiple(() =>
    {
      foreach (var item in tier1)
      {
        Assert.That(item.Assembly.GetName().Name, Is.EqualTo(item.Name));
        Assert.That(item.Assembly.GetName().Version, Is.EqualTo(item.Expected),
          $"{item.Name} AssemblyVersion must remain pinned to major {item.Expected}.");
      }

      foreach (var item in tier2)
      {
        Assert.That(item.Assembly.GetName().Name, Is.EqualTo(item.Name));
        Assert.That(item.Assembly.GetName().Version, Is.EqualTo(new System.Version(7, 0, 0, 0)),
          $"{item.Name} AssemblyVersion must remain pinned to major 7.0.0.0.");
      }
    });
  }

  public static List<string> FindBreakingChanges(
    IEnumerable<string> baselineSignatures,
    IEnumerable<string> currentSignatures)
  {
    var currentSet = new HashSet<string>(currentSignatures, StringComparer.Ordinal);
    return baselineSignatures
      .Select(l => l.Trim())
      .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal))
      .Where(sig => !currentSet.Contains(sig))
      .Distinct(StringComparer.Ordinal)
      .OrderBy(sig => sig, StringComparer.Ordinal)
      .ToList();
  }

  [Test]
  public void FindBreakingChanges_DetectsRemovalsSignatureChangesAndAllowsAdditions()
  {
    var baseline = new[]
    {
      "# Comment line",
      "T|Zolantris.ModUtils.Example|class",
      "F|Zolantris.ModUtils.Example.Speed|System.Single|inst",
      "M|Zolantris.ModUtils.Example.Run(System.Int32)->System.Void",
    };

    var additiveCurrent = new[]
    {
      "T|Zolantris.ModUtils.Example|class",
      "F|Zolantris.ModUtils.Example.Speed|System.Single|inst",
      "M|Zolantris.ModUtils.Example.Run(System.Int32)->System.Void",
      "M|Zolantris.ModUtils.Example.Run(System.Int32,System.Boolean)->System.Void",
    };

    Assert.That(FindBreakingChanges(baseline, additiveCurrent), Is.Empty);

    var breakingCurrent = new[]
    {
      "T|Zolantris.ModUtils.Example|class",
      "P|Zolantris.ModUtils.Example.Speed|System.Single|get=True|set=True",
      "M|Zolantris.ModUtils.Example.Run(System.Int32,System.Boolean[opt])->System.Void",
    };

    var breaking = FindBreakingChanges(baseline, breakingCurrent);
    Assert.That(breaking, Is.EqualTo(new[]
    {
      "F|Zolantris.ModUtils.Example.Speed|System.Single|inst",
      "M|Zolantris.ModUtils.Example.Run(System.Int32)->System.Void",
    }));
  }

  [Test]
  public void ReleasePublicApiSnapshot_ExportsOrComparesAgainstPreviousRelease_WhenConfigured()
  {
    var exportDir = Environment.GetEnvironmentVariable("EXPORT_PUBLIC_API_SNAPSHOT_DIR");
    var compareDir = Environment.GetEnvironmentVariable("COMPARE_PUBLIC_API_SNAPSHOT_DIR");

    var targets = new[]
    {
      (Name: "Zolantris.ModUtils", Assembly: typeof(IPowerService).Assembly),
      (Name: "ConvexHullLib", Assembly: typeof(ConvexHullCalculator).Assembly),
      (Name: "VehicleCore", Assembly: typeof(VehicleCoreApi).Assembly),
    };

    if (!string.IsNullOrWhiteSpace(exportDir))
    {
      Directory.CreateDirectory(exportDir);
      foreach (var target in targets)
      {
        var current = CollectPublicApiSignatures(target.Assembly).ToList();
        Assert.That(current, Is.Not.Empty, $"Expected non-empty public API surface for {target.Name}.");
        File.WriteAllLines(Path.Combine(exportDir, $"{target.Name}.api.txt"), current, Encoding.UTF8);
      }
    }

    if (!string.IsNullOrWhiteSpace(compareDir))
    {
      foreach (var target in targets)
      {
        var baselineFile = Path.Combine(compareDir, $"{target.Name}.api.txt");
        if (!File.Exists(baselineFile)) continue;

        var shipped = File.ReadAllLines(baselineFile);
        var current = CollectPublicApiSignatures(target.Assembly);
        var missing = FindBreakingChanges(shipped, current);
        Assert.That(missing, Is.Empty,
          $"ABI Violation in {target.Name}: {missing.Count} shipped public symbol(s) removed or changed:\n" +
          string.Join("\n", missing.Take(25)));
      }
    }

    Assert.Pass("Release public API snapshot hook verified.");
  }

  [Test]
  public void SharedPowerContract_ExposesRequiredMembers()
  {
    var iface = typeof(IPowerService);
    Assert.Multiple(() =>
    {
      Assert.That(iface.GetProperty(nameof(IPowerService.IsPowerSystemActive)), Is.Not.Null);
      Assert.That(iface.GetProperty(nameof(IPowerService.PylonConnectionRange)), Is.Not.Null);
      Assert.That(iface.GetProperty(nameof(IPowerService.DoSwivelsRequirePower)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.GetNetworkEnergySummary)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.GetMechanismRequiredPowerStatus)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.GetNetworkPowerStatusString)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.GetAvailableNetworkEnergy)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.ConsumeNetworkEnergy)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.TryConsumeNetworkEnergy)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.TryReserveNetworkEnergy)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.RefundReservation)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.TryFindNearestNetwork)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.GetVehicleOnboardStorageTotals)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.ConsumeVehicleOnboardStorageEnergy)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.ChargeVehicleFromOnboardSources)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.RegisterClusterParticipant)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.UnregisterClusterParticipant)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.TryGetClusterParticipant)), Is.Not.Null);
      Assert.That(iface.GetMethod(nameof(IPowerService.GetClusterParticipants)), Is.Not.Null);

      Assert.That(typeof(PowerServiceRegistry).GetMethod(nameof(PowerServiceRegistry.Register)), Is.Not.Null);
      Assert.That(typeof(PowerServiceRegistry).GetMethod(nameof(PowerServiceRegistry.RegisterClusterParticipant)), Is.Not.Null);
      Assert.That(typeof(PowerConsumerHookRegistry).GetMethod(nameof(PowerConsumerHookRegistry.SetConsumerDemand)), Is.Not.Null);
      Assert.That(typeof(PowerConsumerHookRegistry).GetMethod(nameof(PowerConsumerHookRegistry.CreateConsumerHandle)), Is.Not.Null);
      Assert.That(typeof(IPowerConsumerHandle).GetMethod(nameof(IPowerConsumerHandle.SetDemandState)), Is.Not.Null);
      Assert.That(typeof(PowerNetworkDebugRegistry).GetMethod(nameof(PowerNetworkDebugRegistry.RegisterProvider)), Is.Not.Null);
      Assert.That(typeof(PowerNetworkDebugRegistry).GetMethod(nameof(PowerNetworkDebugRegistry.AppendDebugLines)), Is.Not.Null);
      Assert.That(typeof(PowerZdoVars).GetMethod(nameof(PowerZdoVars.IsPowerZdoKey)), Is.Not.Null);
      Assert.That(PowerPrefabNames.AllCorePowerPrefabs.Length, Is.GreaterThanOrEqualTo(6));
    });
  }

  [Test]
  public void SharedInterfacesAndConfigMigrator_ExposeRequiredMembers()
  {
    Assert.Multiple(() =>
    {
      Assert.That(typeof(ILogisticsBridge).GetProperty(nameof(ILogisticsBridge.IsLogisticsActive)), Is.Not.Null);
      Assert.That(typeof(ILogisticsBridge).GetProperty(nameof(ILogisticsBridge.DefaultTransferRadiusMeters)), Is.Not.Null);
      Assert.That(typeof(ILogisticsBridge).GetProperty(nameof(ILogisticsBridge.EitrTransferBeamWidthScale)), Is.Not.Null);
      Assert.That(typeof(ILogisticsBridge).GetMethod(nameof(ILogisticsBridge.IsLogisticsCrate)), Is.Not.Null);
      Assert.That(typeof(ILogisticsBridge).GetMethod(nameof(ILogisticsBridge.QueryStationSupply)), Is.Not.Null);
      Assert.That(typeof(ILogisticsBridge).GetMethod(nameof(ILogisticsBridge.QueryStationDemand)), Is.Not.Null);
      Assert.That(typeof(ILogisticsBridge).GetMethod(nameof(ILogisticsBridge.QueryVehicleCargo)), Is.Not.Null);
      Assert.That(typeof(LogisticsBridgeRegistry).GetMethod(nameof(LogisticsBridgeRegistry.Register)), Is.Not.Null);
      Assert.That(typeof(LogisticsBridgeRegistry).GetMethod(nameof(LogisticsBridgeRegistry.RegisterDockedVehicleProvider)), Is.Not.Null);
      Assert.That(typeof(LogisticsBridgeRegistry).GetMethod(nameof(LogisticsBridgeRegistry.UnregisterDockedVehicleProvider)), Is.Not.Null);
      Assert.That(typeof(LogisticsBridgeRegistry).GetMethod(nameof(LogisticsBridgeRegistry.IsVehicleDocked)), Is.Not.Null);
      Assert.That(typeof(IWaterZoneService).GetProperty(nameof(IWaterZoneService.IsUnderwaterModuleActive)), Is.Not.Null);
      Assert.That(typeof(WaterZoneServiceRegistry).GetMethod(nameof(WaterZoneServiceRegistry.Register)), Is.Not.Null);
      Assert.That(typeof(ISwivelService).GetProperty(nameof(ISwivelService.IsSwivelModuleActive)), Is.Not.Null);
      Assert.That(typeof(ISwivelService).GetProperty(nameof(ISwivelService.IsSwivelPanelOpen)), Is.Not.Null);
      Assert.That(typeof(SwivelServiceRegistry).GetMethod(nameof(SwivelServiceRegistry.Register)), Is.Not.Null);
      Assert.That(typeof(SwivelServiceRegistry).GetMethod(nameof(SwivelServiceRegistry.Unregister)), Is.Not.Null);
      Assert.That(typeof(SwivelServiceRegistry).GetMethod(nameof(SwivelServiceRegistry.Reset)), Is.Not.Null);
      Assert.That(typeof(LegacyConfigMigrator).GetMethod(nameof(LegacyConfigMigrator.MigrateFileIfNeeded)), Is.Not.Null);
      Assert.That(typeof(LegacyConfigMigrator).GetMethod(nameof(LegacyConfigMigrator.MigrateFromValheimRaft)), Is.Not.Null);
    });
  }

  [Test]
  public void ConvexHullLibAndVehicleCoreApi_ExposeRequiredTypesAndConstants()
  {
    Assert.Multiple(() =>
    {
      Assert.That(typeof(ConvexHullCalculator).Assembly.GetName().Name, Is.EqualTo("ConvexHullLib"));
      Assert.That(typeof(ConvexHullJob).Assembly, Is.SameAs(typeof(ConvexHullCalculator).Assembly));
      Assert.That(typeof(ConvexHullResultData).Assembly, Is.SameAs(typeof(ConvexHullCalculator).Assembly));
      Assert.That(typeof(PrefabColliderPointData).Assembly, Is.SameAs(typeof(ConvexHullCalculator).Assembly));
      Assert.That(typeof(ConvexHullDataSerializer).Assembly, Is.SameAs(typeof(ConvexHullCalculator).Assembly));

      Assert.That(VehicleCoreApi.MajorVersion, Is.EqualTo(7));
      Assert.That(VehicleCoreApi.PluginGuid, Is.EqualTo("zolantris.VehicleCore"));
      Assert.That(typeof(VehicleCoreApi).GetMethod(
        nameof(VehicleCoreApi.ValidateCompatibility),
        BindingFlags.Public | BindingFlags.Static), Is.Not.Null);
    });
  }
}

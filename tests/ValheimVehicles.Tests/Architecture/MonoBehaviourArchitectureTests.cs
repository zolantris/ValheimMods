using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Architecture;

[TestFixture]
public class MonoBehaviourArchitectureTests
{
  private static readonly HashSet<string> ForbiddenUnityICallTypeNames = new(StringComparer.Ordinal)
  {
    "UnityEngine.MonoBehaviour",
    "UnityEngine.Component",
    "UnityEngine.Transform",
    "UnityEngine.GameObject",
    "UnityEngine.Rigidbody",
    "UnityEngine.Collider",
    "UnityEngine.MeshCollider",
    "UnityEngine.BoxCollider",
    "UnityEngine.SphereCollider",
    "UnityEngine.Mesh",
    "UnityEngine.Physics",
    "UnityEngine.AudioSource",
    "UnityEngine.Coroutine",
    "ZNetView",
    "ZDO",
    "Player",
    "ZoneSystem"
  };

  private static IEnumerable<Type> GetPureCoreAndServiceTypes()
  {
    var assembly = typeof(VehicleMovementCore).Assembly;
    return assembly.GetTypes().Where(t =>
      t.IsPublic &&
      !t.IsEnum &&
      (
        t.Namespace == "ValheimVehicles.Services" ||
        (t.Namespace == "ValheimVehicles.SharedScripts" &&
         (t.Name.EndsWith("Core", StringComparison.Ordinal) ||
          t.Name.EndsWith("Math", StringComparison.Ordinal)))
      ));
  }

  private static bool IsForbiddenType(Type? type)
  {
    if (type == null) return false;

    if (type.IsByRef || type.IsArray || type.IsPointer)
      return IsForbiddenType(type.GetElementType());

    if (type.IsGenericType)
    {
      if (type.GetGenericArguments().Any(IsForbiddenType))
        return true;
    }

    var fullName = type.FullName;
    if (fullName != null && ForbiddenUnityICallTypeNames.Contains(fullName))
      return true;

    return typeof(MonoBehaviour).IsAssignableFrom(type);
  }

  [Test]
  public void PureCoreAndServiceTypes_ExistAndDoNotInheritFromMonoBehaviour()
  {
    var types = GetPureCoreAndServiceTypes().ToList();
    Assert.That(types, Is.Not.Empty, "Expected at least one pure Core/Service/Math type.");

    foreach (var type in types)
    {
      Assert.That(typeof(MonoBehaviour).IsAssignableFrom(type), Is.False,
        $"{type.FullName} must be a pure C# class/struct/interface, not a MonoBehaviour.");
    }
  }

  [Test]
  public void PureCoreAndServiceTypes_DoNotExposeForbiddenUnityICallTypes()
  {
    var violations = new List<string>();
    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    foreach (var type in GetPureCoreAndServiceTypes())
    {
      foreach (var field in type.GetFields(flags))
      {
        if (IsForbiddenType(field.FieldType))
          violations.Add($"{type.Name}.{field.Name} (field type {field.FieldType.Name})");
      }

      foreach (var prop in type.GetProperties(flags))
      {
        if (IsForbiddenType(prop.PropertyType))
          violations.Add($"{type.Name}.{prop.Name} (property type {prop.PropertyType.Name})");
      }

      foreach (var method in type.GetMethods(flags))
      {
        if (method.IsSpecialName) continue;
        if (IsForbiddenType(method.ReturnType))
          violations.Add($"{type.Name}.{method.Name}() (return type {method.ReturnType.Name})");

        foreach (var param in method.GetParameters())
        {
          if (IsForbiddenType(param.ParameterType))
            violations.Add($"{type.Name}.{method.Name}({param.Name}: {param.ParameterType.Name})");
        }
      }
    }

    Assert.That(violations, Is.Empty,
      "Pure Core/Service/Math types must not reference Unity/Valheim ICall types:\n" + string.Join("\n", violations));
  }
}

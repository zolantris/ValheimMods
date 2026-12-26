using System;
using System.Collections.Generic;
using System.Reflection;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using UnityEngine.Rendering;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.ModUtils;

[TestFixture]
[NonParallelizable]
public class ParticleAndDebugLineTests
{
  private static bool SkipGetCollisionEvents(ref int __result)
  {
    __result = 0;
    return false;
  }

  private sealed class RecordingForwarder : MonoBehaviour, IParticleSystemCollisionForwarder
  {
    public GameObject? LastOther;
    public List<ParticleCollisionEvent>? LastEvents;
    public int CallCount;

    public void OnParticleCollisionEvent(GameObject other, List<ParticleCollisionEvent> collisionEvent)
    {
      CallCount++;
      LastOther = other;
      LastEvents = collisionEvent;
    }
  }

  private sealed class FakeDebugLine : IRuntimeDebugLine
  {
    public bool IsValid { get; set; } = true;
    public bool Enabled { get; set; }
    public Vector3 LastStart;
    public Vector3 LastEnd;
    public Color LastColor;
    public float LastWidth;
    public bool LastOverrideMaterialColor;
    public int ConfigureCount;

    public void Configure(Vector3 start, Vector3 end, Color color, float width, bool overrideMaterialColor)
    {
      ConfigureCount++;
      LastStart = start;
      LastEnd = end;
      LastColor = color;
      LastWidth = width;
      LastOverrideMaterialColor = overrideMaterialColor;
    }
  }

  private sealed class ValidationSample
  {
    [SkipValidation]
    public int SkippedField;

    public int NormalField;
  }

  private static readonly FieldInfo SingletonObjField =
    typeof(RuntimeDebugLineDrawer).GetField("_singletonObject", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo DefaultMatField =
    typeof(RuntimeDebugLineDrawer).GetField("_defaultMat", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo InitMethod =
    typeof(RuntimeDebugLineDrawer).GetMethod("Init", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly MethodInfo OnParticleCollisionMethod =
    typeof(ParticleSystem_CollisionForwarder).GetMethod("OnParticleCollision", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo AwakeMethod =
    typeof(ParticleSystem_CollisionForwarder).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly MethodInfo DrawerUpdateMethod =
    typeof(RuntimeDebugLineDrawer).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PsField =
    typeof(ParticleSystem_CollisionForwarder).GetField("_ps", BindingFlags.Instance | BindingFlags.NonPublic)!;
  private static readonly PropertyInfo SingletonInstanceProp =
    typeof(SingletonBehaviour<RuntimeDebugLineDrawer>).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!;

  private UnityTestHarness _unity = null!;
  private Action<ParticleSystem, GameObject, List<ParticleCollisionEvent>> _prevCollectAction = null!;
  private Func<GameObject, string> _prevGetNameAction = null!;
  private Action<ParticleSystem_CollisionForwarder> _prevResolveAction = null!;
  private Material? _prevDebugRayMaterial;
  private Func<float> _prevTimeProvider = null!;
  private Func<float, IRuntimeDebugLine>? _prevCreateLineOverride;
  private Func<RuntimeDebugLineDrawer, bool> _prevIsInstanceActiveCheck = null!;
  private bool _prevIsEnabled;
  private bool _prevHasMaterialColorOverride;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());

    _prevCollectAction = ParticleSystem_CollisionForwarder.CollectCollisionEventsAction;
    _prevGetNameAction = ParticleSystem_CollisionForwarder.GetObjectNameAction;
    _prevResolveAction = ParticleSystem_CollisionForwarder.ResolveComponentsAction;

    _prevDebugRayMaterial = RuntimeDebugLineDrawer.DebugRayMaterial;
    _prevTimeProvider = RuntimeDebugLineDrawer.TimeProvider;
    _prevCreateLineOverride = RuntimeDebugLineDrawer.CreateLineOverride;
    _prevIsInstanceActiveCheck = RuntimeDebugLineDrawer.IsInstanceActiveCheck;
    _prevIsEnabled = RuntimeDebugLineDrawer.IsEnabled;
    _prevHasMaterialColorOverride = RuntimeDebugLineDrawer.HasMaterialColorOverride;

    ClearDrawerSingleton();
  }

  [TearDown]
  public void TearDown()
  {
    ParticleSystem_CollisionForwarder.CollectCollisionEventsAction = _prevCollectAction;
    ParticleSystem_CollisionForwarder.GetObjectNameAction = _prevGetNameAction;
    ParticleSystem_CollisionForwarder.ResolveComponentsAction = _prevResolveAction;

    RuntimeDebugLineDrawer.DebugRayMaterial = _prevDebugRayMaterial!;
    RuntimeDebugLineDrawer.TimeProvider = _prevTimeProvider;
    RuntimeDebugLineDrawer.CreateLineOverride = _prevCreateLineOverride;
    RuntimeDebugLineDrawer.IsInstanceActiveCheck = _prevIsInstanceActiveCheck;
    RuntimeDebugLineDrawer.IsEnabled = _prevIsEnabled;
    RuntimeDebugLineDrawer.HasMaterialColorOverride = _prevHasMaterialColorOverride;

    ClearDrawerSingleton();
    _unity.Dispose();
  }

  private static void ClearDrawerSingleton()
  {
    SingletonInstanceProp.SetValue(null, null);
    SingletonObjField.SetValue(null, null);
  }

  #region SkipValidationAttribute

  [Test]
  public void SkipValidationAttribute_TargetsFieldsOnlyAndCanBeApplied()
  {
    var usage = (AttributeUsageAttribute?)Attribute.GetCustomAttribute(
      typeof(SkipValidationAttribute),
      typeof(AttributeUsageAttribute));

    Assert.That(usage, Is.Not.Null);
    Assert.Multiple(() =>
    {
      Assert.That(usage!.ValidOn, Is.EqualTo(AttributeTargets.Field));
      Assert.That(usage.AllowMultiple, Is.False);
      Assert.That(new SkipValidationAttribute(), Is.InstanceOf<Attribute>());
    });

    var skipped = typeof(ValidationSample).GetField(nameof(ValidationSample.SkippedField))!;
    var normal = typeof(ValidationSample).GetField(nameof(ValidationSample.NormalField))!;
    Assert.Multiple(() =>
    {
      Assert.That(skipped.GetCustomAttribute<SkipValidationAttribute>(), Is.Not.Null);
      Assert.That(normal.GetCustomAttribute<SkipValidationAttribute>(), Is.Null);
    });
  }

  #endregion

  #region ParticleSystem_CollisionForwarder

  [Test]
  public void CollisionForwarder_Awake_ResolvesParticleSystemAndParentForwarder()
  {
    var parent = new GameObject("Parent");
    var parentForwarder = parent.AddComponent<RecordingForwarder>();

    var child = new GameObject("Child");
    child.transform.SetParent(parent.transform, false);
    var ps = child.AddComponent<ParticleSystem>();
    var comp = child.AddComponent<ParticleSystem_CollisionForwarder>();

    AwakeMethod.Invoke(comp, null);

    Assert.Multiple(() =>
    {
      Assert.That(PsField.GetValue(comp), Is.SameAs(ps));
      Assert.That(comp._forwarder, Is.SameAs(parentForwarder));
    });
  }

  [Test]
  public void CollisionForwarder_Awake_UsesCustomResolveAction()
  {
    ParticleSystem_CollisionForwarder? seen = null;
    ParticleSystem_CollisionForwarder.ResolveComponentsAction = c => seen = c;

    var go = new GameObject("CustomResolve");
    var comp = go.AddComponent<ParticleSystem_CollisionForwarder>();
    AwakeMethod.Invoke(comp, null);

    Assert.That(seen, Is.SameAs(comp));
  }

  [Test]
  public void CollisionForwarder_SetForwarder_UpdatesForwarder()
  {
    var go = new GameObject("ForwarderHost");
    var comp = go.AddComponent<ParticleSystem_CollisionForwarder>();
    var mock = Substitute.For<IParticleSystemCollisionForwarder>();

    comp.SetForwarder(mock);
    Assert.That(comp._forwarder, Is.SameAs(mock));

    comp.SetForwarder(null!);
    Assert.That(comp._forwarder, Is.Null);
  }

  [Test]
  public void CollisionForwarder_OnParticleCollision_WithoutCollectEvents_ForwardsNullEvents()
  {
    var go = new GameObject("Emitter");
    var other = new GameObject("HitTarget");
    var comp = go.AddComponent<ParticleSystem_CollisionForwarder>();
    var forwarder = Substitute.For<IParticleSystemCollisionForwarder>();
    comp.SetForwarder(forwarder);
    comp.ShouldCollectEvents = false;

    var collectCalled = false;
    ParticleSystem_CollisionForwarder.CollectCollisionEventsAction = (_, _, _) => collectCalled = true;

    OnParticleCollisionMethod.Invoke(comp, new object?[] { other });

    Assert.That(collectCalled, Is.False);
    forwarder.Received(1).OnParticleCollisionEvent(other, null);
  }

  [Test]
  public void CollisionForwarder_OnParticleCollision_WithCollectEvents_CollectsAndForwardsList()
  {
    var go = new GameObject("Emitter");
    var other = new GameObject("HitTarget");
    var ps = go.AddComponent<ParticleSystem>();
    var comp = go.AddComponent<ParticleSystem_CollisionForwarder>();
    AwakeMethod.Invoke(comp, null);

    var forwarder = new RecordingForwarder();
    comp.SetForwarder(forwarder);
    comp.ShouldCollectEvents = true;

    ParticleSystem? seenPs = null;
    GameObject? seenOther = null;
    List<ParticleCollisionEvent>? seenEvents = null;
    ParticleSystem_CollisionForwarder.CollectCollisionEventsAction = (p, o, e) =>
    {
      seenPs = p;
      seenOther = o;
      seenEvents = e;
    };

    OnParticleCollisionMethod.Invoke(comp, new object?[] { other });

    Assert.Multiple(() =>
    {
      Assert.That(seenPs, Is.SameAs(ps));
      Assert.That(seenOther, Is.SameAs(other));
      Assert.That(seenEvents, Is.Not.Null);
      Assert.That(forwarder.CallCount, Is.EqualTo(1));
      Assert.That(forwarder.LastOther, Is.SameAs(other));
      Assert.That(forwarder.LastEvents, Is.SameAs(seenEvents));
    });
  }

  [Test]
  public void CollisionForwarder_OnParticleCollision_DefaultCollectActionAndNullOtherAndForwarder()
  {
    var go = new GameObject("Emitter");
    var other = new GameObject("Target");
    var ps = go.AddComponent<ParticleSystem>();
    var comp = go.AddComponent<ParticleSystem_CollisionForwarder>();
    AwakeMethod.Invoke(comp, null);
    comp.SetForwarder(null!);

    // Default ParticlePhysicsExtensions.GetCollisionEvents calls into Unity's native engine helper,
    // which rejects headless NUnity instances with null m_CachedPtr. Stub that native entry point.
    var harmony = new HarmonyLib.Harmony($"test.pscollision.{Guid.NewGuid():N}");
    try
    {
      var nativeGetEvents = HarmonyLib.AccessTools.Method(
        typeof(ParticlePhysicsExtensions).Assembly.GetType("UnityEngine.ParticleSystemExtensionsImpl"),
        "GetCollisionEvents");
      if (nativeGetEvents != null)
      {
        harmony.Patch(nativeGetEvents, prefix: new HarmonyLib.HarmonyMethod(typeof(ParticleAndDebugLineTests), nameof(SkipGetCollisionEvents)));
      }
      comp.ShouldCollectEvents = true;
      Assert.DoesNotThrow(() => OnParticleCollisionMethod.Invoke(comp, new object?[] { other }));
    }
    finally
    {
      harmony.UnpatchAll(harmony.Id);
    }

    // With collection disabled, null other and null forwarder are handled cleanly.
    comp.ShouldCollectEvents = false;
    Assert.DoesNotThrow(() => OnParticleCollisionMethod.Invoke(comp, new object?[] { null }));

    Assert.Multiple(() =>
    {
      Assert.That(ParticleSystem_CollisionForwarder.GetObjectNameAction(go), Is.EqualTo("Emitter"));
      Assert.That(ParticleSystem_CollisionForwarder.GetObjectNameAction(null!), Is.EqualTo("null"));
      Assert.That(PsField.GetValue(comp), Is.SameAs(ps));
    });
  }

  #endregion

  #region RuntimeDebugLineDrawer

  [Test]
  public void RuntimeDebugLineDrawer_OnAwake_CreatesDefaultMaterialAndIsIdempotent()
  {
    var go = new GameObject("Drawer");
    var drawer = go.AddComponent<RuntimeDebugLineDrawer>();
    RuntimeDebugLineDrawer.DebugRayMaterial = null!;

    drawer.OnAwake();
    var firstMat = (Material)DefaultMatField.GetValue(drawer)!;

    Assert.Multiple(() =>
    {
      Assert.That(firstMat, Is.Not.Null);
      Assert.That(firstMat.color, Is.EqualTo(Color.white));
      Assert.That(firstMat.renderQueue, Is.EqualTo(3000));
    });

    // Second call must keep existing _defaultMat.
    var altShader = Shader.Find("Standard");
    RuntimeDebugLineDrawer.DebugRayMaterial = new Material(altShader) { renderQueue = 2000 };
    drawer.OnAwake();

    Assert.That(DefaultMatField.GetValue(drawer), Is.SameAs(firstMat));
  }

  [Test]
  public void RuntimeDebugLineDrawer_OnAwake_UsesConfiguredDebugRayMaterial()
  {
    var shader = Shader.Find("Sprites/Default");
    var customMat = new Material(shader) { renderQueue = 2400 };
    RuntimeDebugLineDrawer.DebugRayMaterial = customMat;

    var go = new GameObject("DrawerCustomMat");
    var drawer = go.AddComponent<RuntimeDebugLineDrawer>();
    drawer.OnAwake();

    Assert.Multiple(() =>
    {
      Assert.That(DefaultMatField.GetValue(drawer), Is.SameAs(customMat));
      Assert.That(customMat.renderQueue, Is.EqualTo(3000));
    });
  }

  [Test]
  public void RuntimeDebugLineDrawer_DrawLine_DisabledDoesNothingAndInitDisabledNoOps()
  {
    RuntimeDebugLineDrawer.IsEnabled = false;

    RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.one, Color.red);
    InitMethod.Invoke(null, null);

    Assert.Multiple(() =>
    {
      Assert.That(RuntimeDebugLineDrawer.Instance, Is.Null);
      Assert.That(SingletonObjField.GetValue(null), Is.Null);
    });

    // Update while disabled should also return early cleanly.
    var go = new GameObject("DrawerDisabled");
    var drawer = go.AddComponent<RuntimeDebugLineDrawer>();
    RuntimeDebugLineDrawer.TimeProvider = () => throw new InvalidOperationException("Should not query time when disabled");
    Assert.DoesNotThrow(() => DrawerUpdateMethod.Invoke(drawer, null));
  }

  [Test]
  public void RuntimeDebugLineDrawer_DrawLine_CreatesUnityLineAndConfiguresAdapter()
  {
    RuntimeDebugLineDrawer.IsEnabled = true;
    RuntimeDebugLineDrawer.CreateLineOverride = null;
    RuntimeDebugLineDrawer.HasMaterialColorOverride = true;

    var start = new Vector3(1f, 2f, 3f);
    var end = new Vector3(4f, 5f, 6f);
    RuntimeDebugLineDrawer.DrawLine(start, end, RuntimeDebugLineDrawer.TGreen, duration: 0.25f, width: 0.1f);

    var instance = RuntimeDebugLineDrawer.Instance;
    Assert.That(instance, Is.Not.Null);
    Assert.That(_unity.Registry.DontDestroyOnLoadObjects, Contains.Item(instance!.gameObject));

    var lr = instance.GetComponentInChildren<LineRenderer>();
    Assert.That(lr, Is.Not.Null);
    Assert.Multiple(() =>
    {
      Assert.That(lr.enabled, Is.True);
      Assert.That(lr.positionCount, Is.EqualTo(2));
      Assert.That(lr.GetPosition(0), Is.EqualTo(start));
      Assert.That(lr.GetPosition(1), Is.EqualTo(end));
      Assert.That(lr.startColor, Is.EqualTo(RuntimeDebugLineDrawer.TGreen));
      Assert.That(lr.endColor, Is.EqualTo(RuntimeDebugLineDrawer.TGreen));
      Assert.That(lr.startWidth, Is.EqualTo(0.1f));
      Assert.That(lr.endWidth, Is.EqualTo(0.1f));
      Assert.That(lr.material.color, Is.EqualTo(RuntimeDebugLineDrawer.TGreen));
      Assert.That(lr.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
      Assert.That(lr.receiveShadows, Is.False);
      Assert.That(lr.useWorldSpace, Is.True);
    });

    // Draw again with HasMaterialColorOverride = false after clearing to reuse UnityLineRendererAdapter.
    RuntimeDebugLineDrawer.ClearAll();
    Assert.That(lr.enabled, Is.False);

    RuntimeDebugLineDrawer.HasMaterialColorOverride = false;
    RuntimeDebugLineDrawer.DrawLine(end, start, RuntimeDebugLineDrawer.TBlue, duration: 0.5f, width: 0.2f);
    Assert.Multiple(() =>
    {
      Assert.That(lr.enabled, Is.True);
      Assert.That(lr.startColor, Is.EqualTo(RuntimeDebugLineDrawer.TBlue));
      Assert.That(lr.material.color, Is.EqualTo(RuntimeDebugLineDrawer.TGreen));
    });

    // Destroy the LineRenderer and verify ClearAll/Update tolerate invalid adapters cleanly.
    UnityEngine.Object.DestroyImmediate(lr);
    Assert.DoesNotThrow(() => RuntimeDebugLineDrawer.ClearAll());
  }

  [Test]
  public void RuntimeDebugLineDrawer_DrawLine_InactiveInstanceSkipsDrawing()
  {
    RuntimeDebugLineDrawer.IsEnabled = true;
    var created = 0;
    RuntimeDebugLineDrawer.CreateLineOverride = _ =>
    {
      created++;
      return new FakeDebugLine();
    };

    var go = new GameObject("InactiveDrawer");
    go.SetActive(false);
    var drawer = go.AddComponent<RuntimeDebugLineDrawer>();
    SingletonInstanceProp.SetValue(null, drawer);

    RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.up, RuntimeDebugLineDrawer.TRed);
    Assert.That(created, Is.EqualTo(0));

    go.SetActive(true);
    RuntimeDebugLineDrawer.IsInstanceActiveCheck = _ => false;
    RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.up, RuntimeDebugLineDrawer.TRed);
    Assert.That(created, Is.EqualTo(0));
  }

  [Test]
  public void RuntimeDebugLineDrawer_PoolsExpiresReusesAndSkipsInvalidPooledLines()
  {
    RuntimeDebugLineDrawer.IsEnabled = true;
    var now = 10f;
    RuntimeDebugLineDrawer.TimeProvider = () => now;
    var createdLines = new List<FakeDebugLine>();
    RuntimeDebugLineDrawer.CreateLineOverride = _ =>
    {
      var fake = new FakeDebugLine();
      createdLines.Add(fake);
      return fake;
    };

    // ClearAll before Init is a safe no-op.
    Assert.DoesNotThrow(() => RuntimeDebugLineDrawer.ClearAll());

    // First draw triggers Init; verify ClearAll on empty _lines is a safe no-op.
    RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.one, RuntimeDebugLineDrawer.TOrange, duration: 0.001f, width: 0.05f);
    Assert.That(createdLines, Has.Count.EqualTo(1));
    var first = createdLines[0];
    Assert.Multiple(() =>
    {
      Assert.That(first.Enabled, Is.True);
      Assert.That(first.ConfigureCount, Is.EqualTo(1));
      Assert.That(first.LastWidth, Is.EqualTo(0.05f));
    });

    // Before clamped min expiry (0.016f), Update keeps line active.
    now = 10.01f;
    DrawerUpdateMethod.Invoke(RuntimeDebugLineDrawer.Instance, null);
    Assert.That(first.Enabled, Is.True);

    // After expiry, Update disables and returns line to pool.
    now = 10.02f;
    DrawerUpdateMethod.Invoke(RuntimeDebugLineDrawer.Instance, null);
    Assert.That(first.Enabled, Is.False);

    // Next draw reuses pooled valid line instead of allocating a new one.
    RuntimeDebugLineDrawer.DrawLine(Vector3.left, Vector3.right, RuntimeDebugLineDrawer.TYellow, duration: 1f, width: 0.08f);
    Assert.Multiple(() =>
    {
      Assert.That(createdLines, Has.Count.EqualTo(1));
      Assert.That(first.Enabled, Is.True);
      Assert.That(first.ConfigureCount, Is.EqualTo(2));
    });

    // Expire a now-invalid line; Update must still deactivate without touching Enabled.
    first.IsValid = false;
    now = 12f;
    DrawerUpdateMethod.Invoke(RuntimeDebugLineDrawer.Instance, null);

    // Next draw discards invalid pooled line and creates a fresh line.
    RuntimeDebugLineDrawer.DrawLine(Vector3.zero, Vector3.forward, Color.cyan, duration: 0.5f, width: 0.03f);
    Assert.Multiple(() =>
    {
      Assert.That(createdLines, Has.Count.EqualTo(2));
      Assert.That(createdLines[1].Enabled, Is.True);
    });

    // ClearAll disables valid lines and tolerates invalid ones.
    RuntimeDebugLineDrawer.ClearAll();
    Assert.That(createdLines[1].Enabled, Is.False);

    // Empty ClearAll after fresh singleton init.
    ClearDrawerSingleton();
    var emptyGo = new GameObject("EmptyDrawer");
    var emptyDrawer = emptyGo.AddComponent<RuntimeDebugLineDrawer>();
    SingletonInstanceProp.SetValue(null, emptyDrawer);
    Assert.DoesNotThrow(() => RuntimeDebugLineDrawer.ClearAll());
  }

  #endregion
}

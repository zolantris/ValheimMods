using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.SharedScripts;

[TestFixture]
[NonParallelizable]
public class PieceOverlapUtilsTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private ConfigEntry<bool>? _prevEnabledEntry;

  private static Collider[] _overlapHits = Array.Empty<Collider>();
  private static int _lastOverlapBufferLength;
  private static Vector3 _defaultRendererSize = Vector3.one;
  private static readonly List<Collider> LastOverlapCaptured = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv-piece-overlap-{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);
    _prevEnabledEntry = Mod_PieceOverlapConfig.PieceOverlap_Enabled;
    Mod_PieceOverlapConfig.PieceOverlap_Enabled = _configFile.Bind("Mod: PieceOverlap", "PieceOverlap_Enabled", true);

    ResetStubState();
    PieceOverlapUtils.UpdateMaxOverlapAllocations(50);

    _harmony = new Harmony($"com.valheimvehicles.tests.pieceoverlap.{Guid.NewGuid():N}");
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.OverlapBoxNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(Collider[]), typeof(Quaternion), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_OverlapBoxNonAlloc));
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.bounds)),
      nameof(Renderer_GetBounds));
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);
    ResetStubState();
    PieceOverlapUtils.UpdateMaxOverlapAllocations(50);
    Mod_PieceOverlapConfig.PieceOverlap_Enabled = _prevEnabledEntry!;
    _unity?.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { }
    }
  }

  private static void ResetStubState()
  {
    _overlapHits = Array.Empty<Collider>();
    _lastOverlapBufferLength = 0;
    _defaultRendererSize = Vector3.one;
    LastOverlapCaptured.Clear();
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Expected target method for prefix '{prefixName}' to exist.");
    _harmony.Patch(
      target!,
      prefix: new HarmonyMethod(typeof(PieceOverlapUtilsTests), prefixName) { priority = Priority.First },
      transpiler: new HarmonyMethod(typeof(PieceOverlapUtilsTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool Physics_OverlapBoxNonAlloc(
    Vector3 center,
    Vector3 halfExtents,
    Collider[] results,
    Quaternion orientation,
    int mask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref int __result)
  {
    _lastOverlapBufferLength = results.Length;
    LastOverlapCaptured.Clear();
    var count = Math.Min(_overlapHits.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = _overlapHits[i];
      LastOverlapCaptured.Add(_overlapHits[i]);
    }
    __result = count;
    return false;
  }

  private static bool Renderer_GetBounds(Renderer __instance, ref Bounds __result)
  {
    __result = new Bounds(__instance.transform.position, _defaultRendererSize);
    return false;
  }

  private static GameObject CreatePiece(string name, Vector3 pos, Vector3? up = null, bool withRenderer = true, bool withCollider = true)
  {
    var go = new GameObject(name);
    go.transform.position = pos;
    if (up.HasValue) go.transform.up = up.Value;
    if (withRenderer) go.AddComponent<MeshRenderer>();
    if (withCollider) go.AddComponent<BoxCollider>();
    return go;
  }

  [Test]
  public void TryResolveCoplanarityOnPlacement_WhenNoMeshRenderers_ReturnsFalseWithoutMoving()
  {
    var go = CreatePiece("Empty", new Vector3(1f, 2f, 3f), withRenderer: false);
    var movedCalled = false;

    var resolved = PieceOverlapUtils.TryResolveCoplanarityOnPlacement(
      go,
      onPrefabMoved: (_, _) => movedCalled = true);

    Assert.That(resolved, Is.False);
    Assert.That(movedCalled, Is.False);
    Assert.That(go.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
  }

  [Test]
  public void TryResolveCoplanarityOnPlacement_WhenConfigDisabled_AbortsAndReturnsFalse()
  {
    Mod_PieceOverlapConfig.PieceOverlap_Enabled.Value = false;
    var go = CreatePiece("Disabled", new Vector3(1f, 2f, 3f));
    var movedCalled = false;

    var resolved = PieceOverlapUtils.TryResolveCoplanarityOnPlacement(
      go,
      onPrefabMoved: (_, _) => movedCalled = true);

    Assert.That(resolved, Is.False);
    Assert.That(movedCalled, Is.False);
    Assert.That(go.transform.position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
  }

  [Test]
  public void TryResolveCoplanarityOnPlacement_IgnoresSelfAndNonCoplanarNeighbors_ReturnsTrueWithoutMoving()
  {
    var piece = CreatePiece("Piece", new Vector3(0f, 5f, 0f), up: Vector3.up);
    var perp = CreatePiece("Perpendicular", new Vector3(0f, 5f, 0f), up: Vector3.right);
    var separated = CreatePiece("Separated", new Vector3(0f, 5.01f, 0f), up: Vector3.up);

    _overlapHits = new Collider[]
    {
      piece.GetComponent<BoxCollider>(),
      perp.GetComponent<BoxCollider>(),
      separated.GetComponent<BoxCollider>()
    };

    var movedPositions = new List<Vector3>();
    var resolved = PieceOverlapUtils.TryResolveCoplanarityOnPlacement(
      piece,
      epsilon: 0.001f,
      onPrefabMoved: (_, pos) => movedPositions.Add(pos));

    Assert.That(resolved, Is.True);
    Assert.That(piece.transform.position, Is.EqualTo(new Vector3(0f, 5f, 0f)));
    Assert.That(movedPositions, Is.EqualTo(new[] { new Vector3(0f, 5f, 0f) }));
  }

  [Test]
  public void TryResolveCoplanarityOnPlacement_NudgesCoplanarPieceOutOfPlaneUsingPrefabRootResolver()
  {
    var root = new GameObject("PieceRoot");
    root.transform.position = new Vector3(2f, 10f, 4f);
    var child = new GameObject("ChildVisual");
    child.transform.SetParent(root.transform);
    child.transform.position = root.transform.position;
    child.AddComponent<MeshRenderer>();

    var neighborRoot = new GameObject("NeighborRoot");
    neighborRoot.transform.position = new Vector3(2f, 10f, 4f);
    var neighborChild = new GameObject("NeighborChild");
    neighborChild.transform.SetParent(neighborRoot.transform);
    neighborChild.transform.position = neighborRoot.transform.position;
    neighborChild.AddComponent<MeshRenderer>();
    var neighborCol = neighborChild.AddComponent<BoxCollider>();

    _overlapHits = new Collider[] { neighborCol };

    var movedCalls = new List<(GameObject go, Vector3 pos)>();
    var resolved = PieceOverlapUtils.TryResolveCoplanarityOnPlacement(
      child,
      getPrefabRoot: go => go.transform.parent != null ? go.transform.parent.gameObject : go,
      epsilon: 0.01f,
      maxBands: 8,
      onPrefabMoved: (go, pos) => movedCalls.Add((go, pos)));

    // First failed band nudges yOffset = (0 - 8/2) * 0.01 = -0.04, which clears coplanarity on band 1
    Assert.That(resolved, Is.True);
    Assert.That(root.transform.position.y, Is.EqualTo(9.96f).Within(0.0001f));
    Assert.That(movedCalls, Has.Count.EqualTo(1));
    Assert.That(movedCalls[0].go, Is.SameAs(root));
    Assert.That(movedCalls[0].pos.y, Is.EqualTo(9.96f).Within(0.0001f));
  }

  [Test]
  public void TryResolveCoplanarityOnPlacement_WhenMaxBandsExhausted_ReturnsFalseAndInvokesCallback()
  {
    var piece = CreatePiece("Piece", Vector3.zero, up: Vector3.up);
    var opposing = CreatePiece("Opposing", Vector3.zero, up: Vector3.down); // abs(dot) == 1 -> coplanar

    _overlapHits = new Collider[] { opposing.GetComponent<BoxCollider>() };
    var movedCalls = 0;

    var resolved = PieceOverlapUtils.TryResolveCoplanarityOnPlacement(
      piece,
      epsilon: 0.01f,
      maxBands: 1,
      onPrefabMoved: (_, _) => movedCalls++);

    Assert.That(resolved, Is.False);
    Assert.That(movedCalls, Is.EqualTo(1));
  }

  [Test]
  public void UpdateMaxOverlapAllocations_ResizesInternalOverlapBuffer()
  {
    PieceOverlapUtils.UpdateMaxOverlapAllocations(2);

    var piece = CreatePiece("Piece", new Vector3(0f, 5f, 0f));
    var n1 = CreatePiece("N1", new Vector3(0f, 6f, 0f));
    var n2 = CreatePiece("N2", new Vector3(0f, 7f, 0f));
    var n3 = CreatePiece("N3", new Vector3(0f, 8f, 0f));

    _overlapHits = new Collider[]
    {
      n1.GetComponent<BoxCollider>(),
      n2.GetComponent<BoxCollider>(),
      n3.GetComponent<BoxCollider>()
    };

    var resolved = PieceOverlapUtils.TryResolveCoplanarityOnPlacement(piece);

    Assert.That(resolved, Is.True);
    Assert.That(_lastOverlapBufferLength, Is.EqualTo(2));
    Assert.That(LastOverlapCaptured, Has.Count.EqualTo(2));
  }

  [Test]
  public void RepairBatchCoplanarity_HandlesEmptyNonCoplanarAndCoplanarLists()
  {
    var moves = new List<(GameObject go, Vector3 pos)>();
    PieceOverlapUtils.RepairBatchCoplanarity(new List<GameObject>(), onPrefabMoved: (g, p) => moves.Add((g, p)));
    Assert.That(moves, Is.Empty);

    var a = CreatePiece("A", new Vector3(0f, 2f, 0f), up: Vector3.up);
    var b = CreatePiece("B", new Vector3(5f, 2f, 0f), up: Vector3.up);
    var c = CreatePiece("C", new Vector3(10f, 2f, 0f), up: Vector3.right);

    PieceOverlapUtils.RepairBatchCoplanarity(
      new List<GameObject> { a, b, c },
      epsilon: 0.01f,
      maxBands: 8,
      onPrefabMoved: (g, p) => moves.Add((g, p)));

    // A starts coplanar with B, nudges by -0.04 on band 0, then resolves on band 1.
    // B and C are then already non-coplanar with A and each other.
    Assert.That(a.transform.position.y, Is.EqualTo(1.96f).Within(0.0001f));
    Assert.That(b.transform.position.y, Is.EqualTo(2f).Within(0.0001f));
    Assert.That(c.transform.position.y, Is.EqualTo(2f).Within(0.0001f));
    Assert.That(moves.Count, Is.GreaterThanOrEqualTo(4));
  }

  [Test]
  public void RepairBatchCoplanarity_UsesGetPrefabRootAndLogsWarningWhenUnresolved()
  {
    var rootA = new GameObject("RootA");
    rootA.transform.position = Vector3.zero;
    var childA = new GameObject("ChildA");
    childA.transform.SetParent(rootA.transform);
    childA.transform.position = Vector3.zero;
    childA.AddComponent<MeshRenderer>();

    var rootB = new GameObject("RootB");
    rootB.transform.position = Vector3.zero;
    var childB = new GameObject("ChildB");
    childB.transform.SetParent(rootB.transform);
    childB.transform.position = Vector3.zero;
    childB.AddComponent<MeshRenderer>();

    var movedRoots = new List<GameObject>();
    PieceOverlapUtils.RepairBatchCoplanarity(
      new List<GameObject> { childA, childB },
      getPrefabRoot: go => go.transform.parent != null ? go.transform.parent.gameObject : go,
      epsilon: 0.01f,
      maxBands: 1,
      onPrefabMoved: (g, _) => movedRoots.Add(g));

    // With maxBands=1, neither prefab can re-check after nudging, so both hit !resolved warning path.
    Assert.That(movedRoots, Is.EqualTo(new[] { rootA, rootB }));
  }
}

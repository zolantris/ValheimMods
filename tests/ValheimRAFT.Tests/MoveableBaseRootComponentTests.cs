using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using Zolantris.ModUtils;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class MoveableBaseRootComponentTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private static readonly List<string> LoggedErrors = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"com.valheimraft.tests.moveablebaseroot.{Guid.NewGuid():N}");
    LoggedErrors.Clear();

    var logError = AccessTools.Method(typeof(LoggerProvider), nameof(LoggerProvider.LogError), new[] { typeof(string), typeof(string), typeof(int) });
    Assert.That(logError, Is.Not.Null);
    _harmony.Patch(logError, prefix: new HarmonyMethod(typeof(MoveableBaseRootComponentTests), nameof(CaptureLogError)));

    var wntAwake = AccessTools.Method(typeof(WearNTear), "Awake");
    if (wntAwake != null) _harmony.Patch(wntAwake, prefix: new HarmonyMethod(typeof(MoveableBaseRootComponentTests), nameof(SkipNoOp)));
    var pieceAwake = AccessTools.Method(typeof(Piece), "Awake");
    if (pieceAwake != null) _harmony.Patch(pieceAwake, prefix: new HarmonyMethod(typeof(MoveableBaseRootComponentTests), nameof(SkipNoOp)));
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      LoggedErrors.Clear();
    }
    finally
    {
      _harmony.UnpatchAll(_harmony.Id);
      _unity.Dispose();
    }
  }

  private static bool SkipNoOp() => false;

  private static bool CaptureLogError(string val)
  {
    LoggedErrors.Add(val);
    return false;
  }

  [Test]
  public void Awake_LogsV1DeprecationError()
  {
    var go = new GameObject("LegacyRaftRoot");
    var comp = go.AddComponent<MoveableBaseRootComponent>();

    Assert.That(comp, Is.Not.Null);
    Assert.That(LoggedErrors, Has.Count.EqualTo(1));
    Assert.That(LoggedErrors[0], Does.Contain("V1 vehicles are removed"));
  }

  [Test]
  public void DeprecatedStubMethods_ReturnSafeDefaultsAndDoNotThrow()
  {
    var go = new GameObject("LegacyRaftRoot");
    var comp = go.AddComponent<MoveableBaseRootComponent>();
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    var piece = go.AddComponent<Piece>();
    var wnt = go.AddComponent<WearNTear>();
    var zdo = new ZDO();

    var getColliderBottom = typeof(MoveableBaseRootComponent).GetMethod("GetColliderBottom", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var getPieceCount = typeof(MoveableBaseRootComponent).GetMethod("GetPieceCount", BindingFlags.Instance | BindingFlags.NonPublic)!;
    // Retained V1 private no-op stubs (flagged as dead code candidates for cleanup; invoked here
    // only to verify they remain harmless stubs and meet the 95% file coverage target).
    var sync = typeof(MoveableBaseRootComponent).GetMethod("Sync", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var computeContainerWeight = typeof(MoveableBaseRootComponent).GetMethod("ComputeContainerWeight", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var computePieceWeight = typeof(MoveableBaseRootComponent).GetMethod("ComputePieceWeight", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var getParentId = typeof(MoveableBaseRootComponent).GetMethod("GetParentID", BindingFlags.Static | BindingFlags.NonPublic)!;
    var updatePieceCount = typeof(MoveableBaseRootComponent).GetMethod("UpdatePieceCount", BindingFlags.Instance | BindingFlags.NonPublic)!;

    Assert.Multiple(() =>
    {
      Assert.DoesNotThrow(() => comp.CleanUp());
      Assert.DoesNotThrow(() => sync.Invoke(comp, null));
      Assert.DoesNotThrow(() => comp.FixedUpdate());
      Assert.DoesNotThrow(() => comp.LateUpdate());
      Assert.DoesNotThrow(() => comp.Client_UpdateAllPieces());
      Assert.DoesNotThrow(() => comp.ServerSyncAllPieces());
      Assert.DoesNotThrow(() => comp.UpdatePieces(new List<ZDO> { zdo }));
      Assert.That(getColliderBottom.Invoke(comp, null), Is.EqualTo(0f));
      Assert.DoesNotThrow(() => MoveableBaseRootComponent.AddInactivePiece(1, nv));
      Assert.DoesNotThrow(() => comp.UpdateMass(nv, false));
      Assert.DoesNotThrow(() => comp.UpdateMass(nv, true));
      Assert.DoesNotThrow(() => comp.RemovePiece(nv));
      Assert.That(computeContainerWeight.Invoke(comp, new object?[] { null, false }), Is.EqualTo(0f));
      Assert.That(computePieceWeight.Invoke(comp, new object?[] { piece, false }), Is.EqualTo(0f));
      Assert.DoesNotThrow(() => comp.DestroyPiece(wnt));
      Assert.DoesNotThrow(() => comp.DestroyBoat());
      Assert.DoesNotThrow(() => MoveableBaseRootComponent.AddDynamicParent(nv, go));
      Assert.DoesNotThrow(() => MoveableBaseRootComponent.AddDynamicParent(nv, go, Vector3.one));
      Assert.That(comp.GetTotalSailArea(), Is.EqualTo(0f));
#pragma warning disable CS0618
      Assert.That(comp.GetSailingForce(), Is.EqualTo(0f));
#pragma warning restore CS0618
      Assert.DoesNotThrow(() => MoveableBaseRootComponent.InitZDO(zdo));
      Assert.DoesNotThrow(() => MoveableBaseRootComponent.RemoveZDO(zdo));
      Assert.That(getParentId.Invoke(null, new object[] { zdo }), Is.EqualTo(0));
      Assert.DoesNotThrow(() => MoveableBaseRootComponent.InitPiece(nv));
      Assert.DoesNotThrow(() => comp.ActivatePiece(nv));
      Assert.DoesNotThrow(() => comp.AddTemporaryPiece(piece));
      Assert.DoesNotThrow(() => comp.AddNewPiece(piece));
      Assert.DoesNotThrow(() => comp.AddNewPiece(nv));
      Assert.DoesNotThrow(() => comp.AddPiece(nv));
      Assert.DoesNotThrow(() => updatePieceCount.Invoke(comp, null));
      Assert.DoesNotThrow(() => comp.EncapsulateBounds(nv));
      Assert.That(getPieceCount.Invoke(comp, null), Is.EqualTo(0));
    });
  }
}

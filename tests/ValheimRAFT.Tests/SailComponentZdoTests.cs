using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Injections;
using ValheimVehicles.Serialization;
using Zolantris.ModUtils;

namespace ValheimRAFT.Tests;

[TestFixture]
[NonParallelizable]
public class SailComponentZdoTests
{
  private SailComponentTestHost _host = null!;

  [SetUp]
  public void SetUp()
  {
    _host = new SailComponentTestHost();
    _host.SeedAllVanillaShipPrefabs();
  }

  [TearDown]
  public void TearDown()
  {
    _host.Dispose();
  }

  [Test]
  public void ColorByteStreamHelpers_RoundTripAndHandleNullOrEmpty()
  {
    var sail = _host.CreateSail();
    var color = new Color(0.25f, 0.5f, 0.75f, 0.8f);
    var bytes = sail.ConvertColorToByteStream(color);
    var decoded = sail.GetColorFromByteStream(bytes);

    Assert.Multiple(() =>
    {
      Assert.That(decoded.r, Is.EqualTo(color.r).Within(0.01f));
      Assert.That(decoded.g, Is.EqualTo(color.g).Within(0.01f));
      Assert.That(decoded.b, Is.EqualTo(color.b).Within(0.01f));
      Assert.That(decoded.a, Is.EqualTo(color.a).Within(0.01f));
      Assert.That(sail.GetColorFromByteStream(null), Is.EqualTo(Color.white));
      Assert.That(sail.GetColorFromByteStream(new byte[4]), Is.EqualTo(Color.white));
    });
  }

  [Test]
  public void SaveZdo_AndLoadZDO_RoundTripAllCustomSailFields_AndStopInitWaiter()
  {
    var zdo = _host.CreateZdo();
    var writer = _host.CreateSail(zdo: zdo, runAwakeAndEnable: false);
    writer.gameObject.SetActive(true); // NUnity runs Awake() and OnEnable() -> Initialize() -> starts _waitForInitRoutine

    var waitHandle = SailComponentTestHost.GetPrivateField<CoroutineHandle>(writer, "_waitForInitRoutine");
    Assert.That(waitHandle.IsRunning, Is.True);

    writer.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    writer.m_lockedSailCorners = SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.D;
    writer.m_lockedSailSides = SailComponent.SailLockedSide.B;
    writer.m_materialVariant = SailComponent.MaterialVariant.Custom;
    writer.m_mainHash = 101;
    writer.m_mainScale = new Vector2(2f, 3f);
    writer.m_mainOffset = new Vector2(0.1f, 0.2f);
    writer.m_mainColor = new Color(0.9f, 0.1f, 0.2f, 1f);
    writer.m_patternHash = 202;
    writer.m_patternScale = new Vector2(4f, 5f);
    writer.m_patternOffset = new Vector2(0.3f, 0.4f);
    writer.m_patternColor = new Color(0.3f, 0.8f, 0.4f, 0.7f);
    writer.m_patternRotation = 35f;
    writer.m_logoHash = 303;
    writer.m_logoScale = new Vector2(6f, 7f);
    writer.m_logoOffset = new Vector2(0.5f, 0.6f);
    writer.m_logoColor = new Color(0.1f, 0.2f, 0.9f, 0.9f);
    writer.m_logoRotation = 70f;
    writer.m_sailFlags = SailComponent.SailFlags.AllowSailShrinking | SailComponent.SailFlags.DisableCloth;

    writer.SaveZdo();

    Assert.Multiple(() =>
    {
      Assert.That(waitHandle.IsRunning, Is.False);
      Assert.That(writer.hasRegisteredRPC, Is.True);
      Assert.That(_host.ZdoBools[(zdo.m_uid, SailComponent.HasInitializedHash)], Is.True);
      Assert.That(_host.ZdoInts[(zdo.m_uid, SailComponent.m_sailCornersCountHash)], Is.EqualTo(4));
    });

    // Read into a fresh SailComponent instance
    var reader = _host.CreateSail(zdo: zdo, runAwakeAndEnable: false);
    reader.gameObject.SetActive(true); // NUnity runs Awake() and OnEnable() -> Initialize() -> LoadZDO()

    Assert.Multiple(() =>
    {
      Assert.That(reader.m_sailCorners, Is.EqualTo(SailComponentTestHost.QuadCorners));
      Assert.That(reader.m_lockedSailCorners, Is.EqualTo(SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.D));
      Assert.That(reader.m_lockedSailSides, Is.EqualTo(SailComponent.SailLockedSide.B));
      Assert.That(reader.m_mainHash, Is.EqualTo(101));
      Assert.That(reader.m_mainScale, Is.EqualTo(new Vector2(2f, 3f)));
      Assert.That(reader.m_mainOffset, Is.EqualTo(new Vector2(0.1f, 0.2f)));
      Assert.That(reader.m_patternHash, Is.EqualTo(202));
      Assert.That(reader.m_patternScale, Is.EqualTo(new Vector2(4f, 5f)));
      Assert.That(reader.m_patternOffset, Is.EqualTo(new Vector2(0.3f, 0.4f)));
      Assert.That(reader.m_patternRotation, Is.EqualTo(35f).Within(0.001f));
      Assert.That(reader.m_logoHash, Is.EqualTo(303));
      Assert.That(reader.m_logoScale, Is.EqualTo(new Vector2(6f, 7f)));
      Assert.That(reader.m_logoOffset, Is.EqualTo(new Vector2(0.5f, 0.6f)));
      Assert.That(reader.m_logoRotation, Is.EqualTo(70f).Within(0.001f));
      Assert.That(reader.m_sailFlags, Is.EqualTo(SailComponent.SailFlags.AllowSailShrinking | SailComponent.SailFlags.DisableCloth));
      Assert.That(reader.GetSailArea(), Is.EqualTo(4f).Within(0.001f));
    });
  }

  [Test]
  public void SaveZdo_AndRequestSyncZDOData_GuardNullNetViewOrZdo()
  {
    var sail = _host.CreateSail(withZNetView: false);
    Assert.DoesNotThrow(() => sail.SaveZdo());
    Assert.DoesNotThrow(() => sail.RequestSyncZDOData());
    Assert.DoesNotThrow(() => sail.LoadZDO());

    var zdo = _host.CreateZdo();
    var valid = _host.CreateSail(zdo: zdo);
    valid.RequestSyncZDOData();
    Assert.That(_host.RpcInvokes, Has.Count.EqualTo(1));
    Assert.That(_host.RpcInvokes[0].TargetId, Is.EqualTo(ZRoutedRpc.Everybody));
    Assert.That(_host.RpcInvokes[0].Method, Is.EqualTo(nameof(SailComponent.RPC_SyncSailData)));
  }

  [Test]
  public void GetIsInitialized_HandlesInvalidStateAndMigratesLegacy4CornerZdo()
  {
    var invalidNv = _host.CreateSail(nviewValid: false);
    Assert.That(SailComponentTestHost.InvokePrivate(invalidNv, "GetIsInitialized"), Is.False);

    var nullZdoGo = new GameObject("NullZdo");
    var nullZdoNv = _host.AttachFakeZNetView(nullZdoGo, valid: true, owner: true, zdo: null);
    var nullZdoSail = _host.CreateSail(withZNetView: false);
    nullZdoSail.m_nview = nullZdoNv;
    Assert.That(SailComponentTestHost.InvokePrivate(nullZdoSail, "GetIsInitialized"), Is.False);

    var zdo = _host.CreateZdo();
    var sail = _host.CreateSail(zdo: zdo);
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetIsInitialized"), Is.False);

    // HasInitialized true, count 0, missing corners -> false
    _host.ZdoBools[(zdo.m_uid, SailComponent.HasInitializedHash)] = true;
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetIsInitialized"), Is.False);

    // Legacy 4-corner migration upgrades count to 4 in place
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner1Hash)] = SailComponentTestHost.QuadCorners[0];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner2Hash)] = SailComponentTestHost.QuadCorners[1];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner3Hash)] = SailComponentTestHost.QuadCorners[2];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner4Hash)] = SailComponentTestHost.QuadCorners[3];
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetIsInitialized"), Is.True);
    Assert.That(_host.ZdoInts[(zdo.m_uid, SailComponent.m_sailCornersCountHash)], Is.EqualTo(4));

    // Invalid count 2 returns false
    _host.ZdoInts[(zdo.m_uid, SailComponent.m_sailCornersCountHash)] = 2;
    Assert.That(SailComponentTestHost.InvokePrivate(sail, "GetIsInitialized"), Is.False);
  }

  [Test]
  public void ApplyLoadedSailData_HandlesNullInvalidTriDefaultsNonCustomAndDeferredParent()
  {
    var sail = _host.CreateSail();

    // Null data logs error
    sail.ApplyLoadedSailData(null!);
    Assert.That(_host.LoggedErrors.Any(e => e.Contains("corrupt")), Is.True);

    // Triangle with D-only locks strips D and defaults to A|B|C
    var triData = new StoredSailData
    {
      SailCorners = SailComponentTestHost.TriangleCorners.Select(c => new SerializableVector3(c)).ToList(),
      LockedCorners = (int)SailComponent.SailLockedSide.D,
      LockedSides = (int)SailComponent.SailLockedSide.D,
      MaterialVariant = (int)SailComponent.MaterialVariant.Karve,
      PatternHash = 999,
      LogoHash = 888,
      SailFlags = (int)SailComponent.SailFlags.AllowSailShrinking
    };
    sail.ApplyLoadedSailData(triData);

    Assert.Multiple(() =>
    {
      Assert.That(sail.m_lockedSailCorners, Is.EqualTo(SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.B | SailComponent.SailLockedSide.C));
      Assert.That(sail.m_lockedSailSides, Is.EqualTo(SailComponent.SailLockedSide.A | SailComponent.SailLockedSide.B | SailComponent.SailLockedSide.C));
      Assert.That(sail.m_materialVariant, Is.EqualTo(SailComponent.MaterialVariant.Karve));
      Assert.That(sail.m_patternHash, Is.EqualTo(0)); // ignored for non-custom
      Assert.That(sail.m_logoHash, Is.EqualTo(0));
      Assert.That(sail.GetComponent<MastComponent>().m_allowSailShrinking, Is.True);
    });

    // Invalid geometry destroys sail
    var invalidSail = _host.CreateSail();
    invalidSail.ApplyLoadedSailData(new StoredSailData
    {
      SailCorners = new List<SerializableVector3>
      {
        new(Vector3.zero), new(Vector3.zero), new(Vector3.zero)
      }
    });
    Assert.That(invalidSail == null, Is.True);
  }

  [Test]
  public void ApplyLoadedSailData_WithParentId_DefersMeshBuildUntilParentResolves()
  {
    _host.EnableZdoWatchController();
    var zdo = _host.CreateZdo();
    _host.ZdoInts[(zdo.m_uid, SailComponent.SailParentIdHash)] = 77;
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.SailParentPositionHash)] = new Vector3(1f, 2f, 3f);
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.SailParentRotationHash)] = new Vector3(0f, 90f, 0f);

    var parentGo = new GameObject("ParentMast");
    var parentMast = parentGo.AddComponent<MastComponent>();
    var rotYard = new GameObject("rotational_yard").transform;
    rotYard.SetParent(parentGo.transform, false);
    parentMast.m_rotationTransform = rotYard;
    _host.ZdoGameObjects[77] = parentGo;

    var sail = _host.CreateSail(zdo: zdo);
    sail.ApplyLoadedSailData(new StoredSailData
    {
      SailCorners = SailComponentTestHost.QuadCorners.Select(c => new SerializableVector3(c)).ToList(),
      MaterialVariant = (int)SailComponent.MaterialVariant.Custom
    });

    Assert.That(sail.sailParentRoutine.IsRunning, Is.True);
    Assert.That(SailComponentTestHost.GetPrivateField<Mesh?>(sail, "_pendingSailMesh"), Is.Null);

    // Calling UpdateSailParent again while running does not restart routine
    sail.UpdateSailParent();
    Assert.That(sail.sailParentRoutine.IsRunning, Is.True);

    // Frame 1 resolves parent & sets transform; frame 2 triggers CreateSailMesh
    _host.AdvanceFrames(3, 0.02f);

    Assert.Multiple(() =>
    {
      Assert.That(sail.transform.parent, Is.SameAs(rotYard));
      Assert.That(sail.transform.localPosition, Is.EqualTo(new Vector3(1f, 2f, 3f)));
      Assert.That(sail.transform.localRotation.eulerAngles.y, Is.EqualTo(90f).Within(0.1f));
      Assert.That(sail.m_mesh.sharedMesh, Is.Not.Null);
    });
  }

  [Test]
  public void WaitForSailParent_HandlesMissingMastAndUnresolvedParent()
  {
    _host.EnableZdoWatchController();
    var zdo = _host.CreateZdo();
    _host.ZdoInts[(zdo.m_uid, SailComponent.SailParentIdHash)] = 88;
    _host.ZdoGameObjects[88] = new GameObject("NoMastParent");

    var sail = _host.CreateSail(zdo: zdo);
    sail.UpdateSailParent();
    _host.AdvanceFrames(2, 0.02f);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("no usable mast rotation transform")), Is.True);

    // Step WaitForSailParent directly across deactivation so OnDisable doesn't stop it before logging the warning
    _host.ZdoGameObjects.Remove(88);
    var waitRoutine = sail.WaitForSailParent(88);
    Assert.That(waitRoutine.MoveNext(), Is.True);
    sail.gameObject.SetActive(false);
    Assert.That(waitRoutine.MoveNext(), Is.False);
    Assert.That(_host.LoggedWarnings.Any(w => w.Contains("Unable to resolve sail parent")), Is.True);

    // Invalid netView returns parentId 0 and UpdateSailParent(true) invokes CreateSailMesh immediately
    var noNv = _host.CreateSail(withZNetView: false);
    noNv.m_sailCorners = new List<Vector3>(SailComponentTestHost.QuadCorners);
    Assert.That(SailComponentTestHost.InvokePrivate(noNv, "GetSailParentId"), Is.EqualTo(0));
    var updateParentBool = typeof(SailComponent).GetMethod("UpdateSailParent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(bool) }, null)!;
    updateParentBool.Invoke(noNv, new object[] { true });
    Assert.That(noNv.m_mesh.sharedMesh, Is.Not.Null);
  }

  [Test]
  public void RPC_SyncSailData_DebouncesRemoteReload_IgnoresSelfAndInactive_AndSwallowsLoadExceptions()
  {
    var zdo = _host.CreateZdo();
    _host.ZdoBools[(zdo.m_uid, SailComponent.HasInitializedHash)] = true;
    _host.ZdoInts[(zdo.m_uid, SailComponent.m_sailCornersCountHash)] = 3;
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner1Hash)] = SailComponentTestHost.TriangleCorners[0];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner2Hash)] = SailComponentTestHost.TriangleCorners[1];
    _host.ZdoVec3s[(zdo.m_uid, SailComponent.m_sailCorner3Hash)] = SailComponentTestHost.TriangleCorners[2];

    var sail = _host.CreateSail(zdo: zdo, runAwakeAndEnable: false);
    sail.gameObject.SetActive(true); // NUnity runs Awake() and OnEnable()

    // Own UID ignored
    sail.RPC_SyncSailData(_host.LocalUid);
    Assert.That(SailComponentTestHost.GetPrivateField<CoroutineHandle>(sail, "_loadZDORoutine").IsRunning, Is.False);

    // Remote UID starts debounced load
    sail.RPC_SyncSailData(_host.LocalUid + 1);
    var routine = SailComponentTestHost.GetPrivateField<CoroutineHandle>(sail, "_loadZDORoutine");
    Assert.That(routine.IsRunning, Is.True);

    // Duplicate call while running is ignored
    sail.RPC_SyncSailData(_host.LocalUid + 2);
    Assert.That(routine.IsRunning, Is.True);

    // Advance past 0.1s WaitForSeconds + 1 FixedUpdate
    _host.Unity.StepUpdate(0.15f);
    _host.Unity.StepFixedUpdate(0.02f);
    Assert.That(sail.m_sailCorners, Has.Count.EqualTo(3));

    // Exception during LoadZDO inside Debounce_LoadZDO is caught cleanly
    _host.OnZdoGetIntThrow = (_, _) => throw new InvalidOperationException("Simulated ZDO error");
    sail.RPC_SyncSailData(_host.LocalUid + 3);
    Assert.DoesNotThrow(() =>
    {
      _host.Unity.StepUpdate(0.15f);
      _host.Unity.StepFixedUpdate(0.02f);
    });

    // Inactive sail ignores RPC
    sail.gameObject.SetActive(false);
    sail.RPC_SyncSailData(_host.LocalUid + 4);
    Assert.That(routine.IsRunning, Is.False);
  }

  [Test]
  public void RegisterAndUnregisterRPC_AreIdempotent()
  {
    var sail = _host.CreateSail();
    sail.RegisterRPC();
    sail.RegisterRPC();
    Assert.That(sail.hasRegisteredRPC, Is.True);
    Assert.That(_host.RegisteredRpcs, Has.Count.EqualTo(1));

    sail.UnregisterRPC();
    Assert.That(sail.hasRegisteredRPC, Is.False);
    Assert.That(_host.RegisteredRpcs, Is.Empty);
  }
}

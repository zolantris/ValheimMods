using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Shared.Constants;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehiclePiecesControllerPortalAndManifestTests
{
  private const BindingFlags AllFields =
    BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo? ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", AllFields)
    ?? typeof(ZDOMan).GetField("m_instance", AllFields);

  private static readonly FieldInfo? ZdoManPortalObjectsField =
    typeof(ZDOMan).GetField("m_portalObjects", AllFields);

  private static readonly FieldInfo? ZdoPositionField =
    typeof(ZDO).GetField("m_position", AllFields);

  private Dictionary<int, HashSet<ZDOID>>? _savedAllPieces;
  private object? _savedZdoMan;
  private ZdoWatchController? _savedWatchController;

  private static void SetZdoMan(ZDOMan? value) => ZdoManInstanceField?.SetValue(null, value);

  private static ZDO CreateZdo(ZDOID uid, Vector3 position = default, long owner = 0)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoPositionField?.SetValue(zdo, position);
    if (owner != 0)
    {
      zdo.SetOwner(owner);
    }

    return zdo;
  }

  private static (ZDOMan Man, Dictionary<ZoneSystem.SectorIndex, List<ZDO>> PortalObjects) CreateZdoMan()
  {
    var zdoMan = (ZDOMan)RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    var portalObjects = new Dictionary<ZoneSystem.SectorIndex, List<ZDO>>();
    ZdoManPortalObjectsField!.SetValue(zdoMan, portalObjects);
    return (zdoMan, portalObjects);
  }

  [SetUp]
  public void SetUp()
  {
    _savedAllPieces = new Dictionary<int, HashSet<ZDOID>>(VehiclePiecesController.m_allPieces);
    VehiclePiecesController.m_allPieces.Clear();
    _savedZdoMan = ZdoManInstanceField?.GetValue(null);
    _savedWatchController = ZdoWatchController.Instance;
  }

  [TearDown]
  public void TearDown()
  {
    VehiclePiecesController.m_allPieces.Clear();
    if (_savedAllPieces != null)
    {
      foreach (var kvp in _savedAllPieces)
      {
        VehiclePiecesController.m_allPieces[kvp.Key] = kvp.Value;
      }
    }

    ZdoManInstanceField?.SetValue(null, _savedZdoMan);
    ZdoWatchController.Instance = _savedWatchController;
  }

  [Test]
  public void SaveAndHydratePieceManifest_GuardsInvalidInputsAndNonOwner()
  {
    var invalidZdo = CreateZdo(ZDOID.None);
    VehiclePiecesController.SavePieceManifestToVehicleZdo(0, invalidZdo);
    VehiclePiecesController.SavePieceManifestToVehicleZdo(1, null);
    VehiclePiecesController.SavePieceManifestToVehicleZdo(1, invalidZdo);

    Assert.That(VehiclePiecesController.HydratePieceManifestFromVehicleZdo(0, invalidZdo), Is.EqualTo(0));
    Assert.That(VehiclePiecesController.HydratePieceManifestFromVehicleZdo(1, null), Is.EqualTo(0));
    Assert.That(VehiclePiecesController.HydratePieceManifestFromVehicleZdo(1, invalidZdo), Is.EqualTo(0));

    var validEmptyZdo = CreateZdo(new ZDOID(5L, 5u));
    Assert.That(VehiclePiecesController.HydratePieceManifestFromVehicleZdo(1, validEmptyZdo), Is.EqualTo(0));
  }

  [Test]
  public void FlushDirtyPieceManifests_GuardsMissingWatchController()
  {
    ZdoWatchController.Instance = null;
    Assert.DoesNotThrow(VehiclePiecesController.FlushDirtyPieceManifests);
  }

  [Test]
  public void Server_SyncAllPortalObjectsToVehicles_ReturnsZeroWhenManagersMissing()
  {
    SetZdoMan(null);
    ZdoWatchController.Instance = null;

    Assert.That(VehiclePiecesController.Server_SyncAllPortalObjectsToVehicles(), Is.EqualTo(0));
  }
}

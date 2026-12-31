using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Helpers;
using ValheimVehicles.Patches;
using ValheimVehicles.Prefabs;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;

namespace ValheimVehicles.Tests.Config;

[TestFixture]
[NonParallelizable]
public class RenderingConfigTests
{
  private UnityTestHarness _harness = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private string _cfgPath = string.Empty;
  private Dictionary<string, ConfigEntryBase?> _prevConfigSnapshot = null!;
  private HashSet<string> _boundKeys = null!;
  private List<string> _prevBoundKeys = null!;
  private Material? _prevBeamMaterial;
  private int _prevMaxCreated;
  private int _prevMaxLoading;
  private bool _prevWorldPos;
  private bool _prevBedsWorldPos;
  private int _prevClusterThreshold;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _rendering = new UnityRenderingHarnessModule();
    _harness.UseModule(_rendering);

    _prevBeamMaterial = LoadValheimVehicleAssets.EitrTransferBeamMaterial;
    _prevMaxCreated = ZNetScene_CreateObjects_Patch.CustomMaxCreatedPerFrame;
    _prevMaxLoading = ZNetScene_CreateObjects_Patch.CustomLoadingScreenMaxCreatedPerFrame;
    _prevWorldPos = VehiclePiecesController.CanUseActualPiecePosition;
    _prevBedsWorldPos = VehiclePiecesController.CanBedsUseActualWorldPosition;
    _prevClusterThreshold = BasePiecesController.clusterThreshold;

    _prevConfigSnapshot = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in typeof(RenderingConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        _prevConfigSnapshot[field.Name] = (ConfigEntryBase?)field.GetValue(null);
      }
    }

    _cfgPath = Path.Combine(Path.GetTempPath(), $"vv_rendering_cfg_{Guid.NewGuid():N}.cfg");
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    _boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    _prevBoundKeys = new List<string>(_boundKeys);
    _boundKeys.Clear();

    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  [TearDown]
  public void TearDown()
  {
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = _prevBeamMaterial;
    ZNetScene_CreateObjects_Patch.CustomMaxCreatedPerFrame = _prevMaxCreated;
    ZNetScene_CreateObjects_Patch.CustomLoadingScreenMaxCreatedPerFrame = _prevMaxLoading;
    VehiclePiecesController.CanUseActualPiecePosition = _prevWorldPos;
    VehiclePiecesController.CanBedsUseActualWorldPosition = _prevBedsWorldPos;
    BasePiecesController.clusterThreshold = _prevClusterThreshold;

    _boundKeys.Clear();
    foreach (var k in _prevBoundKeys) _boundKeys.Add(k);
    foreach (var kvp in _prevConfigSnapshot)
    {
      typeof(RenderingConfig).GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public)?.SetValue(null, kvp.Value);
    }

    if (!string.IsNullOrEmpty(_cfgPath) && File.Exists(_cfgPath))
    {
      File.Delete(_cfgPath);
    }

    _harness.Dispose();
  }

  [Test]
  public void OnBindConfig_DefaultsEitrTransferBeamRenderQueueTo3001_AndUpdatesLive()
  {
    var beamMat = new Material(Shader.Find("Custom/EitrTransferBeam"))
    {
      renderQueue = 3500
    };
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = beamMat;

    var cfg = new ConfigFile(_cfgPath, false) { SaveOnConfigSet = false };
    new RenderingConfig().OnBindConfig(cfg);

    Assert.Multiple(() =>
    {
      Assert.That(RenderingConfig.EitrTransferBeamRenderQueue.Value, Is.EqualTo(3001));
      Assert.That(RenderingConfig.EitrTransferBeamRenderQueue.Value, Is.EqualTo(EitrTransferBeamController.DefaultBeamRenderQueue));
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(3001));
      Assert.That(beamMat.renderQueue, Is.EqualTo(3001));
    });

    RenderingConfig.EitrTransferBeamRenderQueue.Value = 3001;
    Assert.Multiple(() =>
    {
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(3001));
      Assert.That(beamMat.renderQueue, Is.EqualTo(3001));
    });

    RenderingConfig.EitrTransferBeamRenderQueue.Value = 2898;
    Assert.Multiple(() =>
    {
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(2898));
      Assert.That(beamMat.renderQueue, Is.EqualTo(2898));
    });

    RenderingConfig.EitrTransferBeamRenderQueue.Value = 3500;
    Assert.Multiple(() =>
    {
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(3500));
      Assert.That(beamMat.renderQueue, Is.EqualTo(3500));
    });
  }

  [Test]
  public void OnBindConfig_AppliesAndUpdatesAllRenderingSettings()
  {
    LoadValheimVehicleAssets.EitrTransferBeamMaterial = null;
    var cfg = new ConfigFile(_cfgPath, false) { SaveOnConfigSet = false };
    new RenderingConfig().OnBindConfig(cfg);

    Assert.Multiple(() =>
    {
      Assert.That(ZNetScene_CreateObjects_Patch.CustomMaxCreatedPerFrame, Is.EqualTo(100));
      Assert.That(ZNetScene_CreateObjects_Patch.CustomLoadingScreenMaxCreatedPerFrame, Is.EqualTo(100));
    });

    RenderingConfig.Experimental_CustomMaxCreatedObjectsPerFrame.Value = 250;
    Assert.Multiple(() =>
    {
      Assert.That(ZNetScene_CreateObjects_Patch.CustomMaxCreatedPerFrame, Is.EqualTo(250));
      Assert.That(ZNetScene_CreateObjects_Patch.CustomLoadingScreenMaxCreatedPerFrame, Is.EqualTo(250));
    });

    RenderingConfig.Experimental_CustomMaxCreatedObjectsPerFrame_Enabled.Value = false;
    Assert.Multiple(() =>
    {
      Assert.That(ZNetScene_CreateObjects_Patch.CustomMaxCreatedPerFrame, Is.EqualTo(10));
      Assert.That(ZNetScene_CreateObjects_Patch.CustomLoadingScreenMaxCreatedPerFrame, Is.EqualTo(100));
    });

    RenderingConfig.UNSTABLE_VehiclePositionSync_AllowVehiclePiecesToUseWorldPosition.Value = true;
    Assert.That(VehiclePiecesController.CanUseActualPiecePosition, Is.True);

    RenderingConfig.VehiclePositionSync_AllowBedsToSyncToWorldPosition.Value = false;
    Assert.That(VehiclePiecesController.CanBedsUseActualWorldPosition, Is.False);

    RenderingConfig.ClusterRenderingPieceThreshold.Value = 250;
    Assert.That(BasePiecesController.clusterThreshold, Is.EqualTo(250));

    // Guard path when EitrTransferBeamRenderQueue is temporarily null
    var prevEntry = RenderingConfig.EitrTransferBeamRenderQueue;
    try
    {
      RenderingConfig.EitrTransferBeamRenderQueue = null!;
      var applyMethod = typeof(RenderingConfig).GetMethod("ApplyBeamRenderQueueConfig", BindingFlags.Static | BindingFlags.NonPublic)!;
      applyMethod.Invoke(null, null);
      Assert.That(EitrTransferBeamController.RuntimeBeamRenderQueue, Is.EqualTo(EitrTransferBeamController.DefaultBeamRenderQueue));
    }
    finally
    {
      RenderingConfig.EitrTransferBeamRenderQueue = prevEntry;
    }
  }
}

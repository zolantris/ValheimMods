// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using UnityEngine;
using ValheimVehicles.Integrations;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.ValheimVehicles.Components;
using Zolantris.ModUtils.Interfaces;
using Cannons.Integrations;

namespace Cannons.Services
{
  /// <summary>
  /// Production <see cref="ICannonVehicleService"/> registered by <c>CannonsPlugin</c>.
  /// </summary>
  public sealed class CannonVehicleService : ICannonVehicleService
  {
    public static CannonVehicleService Instance { get; } = new CannonVehicleService();

    public bool IsCannonsModuleActive => true;

    public void OnVehicleAwake(GameObject vehiclePiecesObject)
    {
      if (vehiclePiecesObject == null) return;
      var targetController = vehiclePiecesObject.GetComponent<TargetController>();
      if (targetController == null)
      {
        targetController = vehiclePiecesObject.AddComponent<TargetController>();
      }

      targetController.targetingMode = TargetController.TargetingMode.DefendPlayer;
      targetController.autoFire = true;
    }

    public void OnDetectionModeChanged(GameObject vehiclePiecesObject)
    {
      if (vehiclePiecesObject == null) return;
      var targetController = vehiclePiecesObject.GetComponent<TargetController>();
      if (targetController == null) return;
      targetController.OnDetectionModeChange();
    }

    public void AddPlayerToVehicle(GameObject vehiclePiecesObject, Transform playerTransform)
    {
      if (vehiclePiecesObject == null || playerTransform == null) return;
      var targetController = vehiclePiecesObject.GetComponent<TargetController>();
      if (targetController == null) return;
      targetController.AddPlayer(playerTransform);
    }

    public bool TryFireAllCannonGroups(Component sourceComponent)
    {
      if (sourceComponent == null) return false;
      var targetController = sourceComponent.GetComponentInParent<TargetController>();
      if (targetController == null) return false;

      targetController.Request_ManualFireAllCannonGroups(new[]
      {
        CannonDirectionGroup.Forward,
        CannonDirectionGroup.Back,
        CannonDirectionGroup.Left,
        CannonDirectionGroup.Right
      });
      return true;
    }

    public Action? SubscribeSteeringWheelCannonGroup(GameObject vehiclePiecesObject, Action<string> onHoverTextUpdate)
    {
      if (vehiclePiecesObject == null || onHoverTextUpdate == null) return null;
      var targetController = vehiclePiecesObject.GetComponent<TargetController>();
      if (targetController == null) return null;

      void Handler(CannonDirectionGroup group)
      {
        var label = TargetControlsFormatting.ResolveCannonGroupLabel(
          group,
          CannonTranslations.CannonGroup_Forward,
          CannonTranslations.CannonGroup_Right,
          CannonTranslations.CannonGroup_Left,
          CannonTranslations.CannonGroup_Backward);
        var formattedText = TargetControlsFormatting.FormatCannonGroupHoverText(label, targetController.LastGroupSize);
        onHoverTextUpdate(formattedText);
      }

      targetController.OnCannonGroupChange += Handler;
      return () =>
      {
        if (targetController != null)
        {
          targetController.OnCannonGroupChange -= Handler;
        }
      };
    }

    public bool HandleManualCannonControls(GameObject vehiclePiecesObject, Vector3 moveDir, Vector3 lookDir, bool run, bool autoRun, bool block)
    {
      if (vehiclePiecesObject == null) return false;
      var targetController = vehiclePiecesObject.GetComponent<TargetController>();
      if (targetController == null) return false;
      return targetController.HandleManualCannonControls(moveDir, lookDir, run, autoRun, block);
    }

    public void RecalculateCannonGroups(GameObject vehiclePiecesObject)
    {
      if (vehiclePiecesObject == null) return;
      var targetController = vehiclePiecesObject.GetComponent<TargetController>();
      if (targetController == null) return;
      targetController.RecalculateCannonGroups();
    }
  }
}

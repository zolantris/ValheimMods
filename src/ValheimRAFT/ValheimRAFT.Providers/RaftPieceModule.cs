// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Tracks raft/water-vehicle pieces (sails, masts, rudders, anchors, boarding ramps,
  /// hulls, rams, steering wheels) behind the <see cref="IRaftPieceModule"/> seam (Phase 0.3).
  /// </summary>
  public sealed class RaftPieceModule : IRaftPieceModule
  {
    public const string Id = "raft";
    public string ModuleId => Id;

    public HashSet<Piece> TrackedPieces { get; } = new HashSet<Piece>();
    public HashSet<Piece> Sails { get; } = new HashSet<Piece>();
    public HashSet<Piece> Masts { get; } = new HashSet<Piece>();
    public HashSet<Piece> Rudders { get; } = new HashSet<Piece>();
    public HashSet<Piece> Anchors { get; } = new HashSet<Piece>();
    public HashSet<Piece> BoardingRamps { get; } = new HashSet<Piece>();
    public HashSet<Piece> Hulls { get; } = new HashSet<Piece>();
    public HashSet<Piece> Rams { get; } = new HashSet<Piece>();
    public HashSet<Piece> SteeringWheels { get; } = new HashSet<Piece>();

    // Runtime piece collections owned by RaftPieceModule (moved out of VehiclePiecesController).
    public List<Component> SailPieces { get; } = new List<Component>();
    public List<Component> MastPieces { get; } = new List<Component>();
    public List<Component> RudderPieces { get; } = new List<Component>();
    List<Component> IRaftPieceModule.BoardingRamps => _boardingRampsList;
    private readonly List<Component> _boardingRampsList = new List<Component>();
    public List<Component> BoardingRampComponents => _boardingRampsList;
    public List<Component> AnchorMechanismComponents { get; } = new List<Component>();
    public List<ZNetView> AnchorPieces { get; } = new List<ZNetView>();
    public List<ZNetView> HullPieces { get; } = new List<ZNetView>();
    public List<ZNetView> RamPieces { get; } = new List<ZNetView>();

    public bool HasActiveAnchor => Anchors.Count > 0;
    public Bounds LastLocalBounds { get; private set; }
    public bool WasDestroyed { get; private set; }

    public static bool IsRaftPieceName(string? pieceName)
    {
      if (string.IsNullOrEmpty(pieceName)) return false;
      return pieceName!.IndexOf("sail", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("mast", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("rudder", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("anchor", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("boardingramp", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("hull", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("ram", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("steering", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf(PrefabNames.ShipSteeringWheel, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public void OnPieceComponentsAdded(
      VehiclePiecesController controller,
      ZNetView netView,
      Component[] components)
    {
      if (controller == null || netView == null || components == null || components.Length == 0) return;

      var raftAdd = RaftServiceRegistry.Current;
      for (var i = 0; i < components.Length; i++)
      {
        var component = components[i];
        if (component == null) continue;

        if (raftAdd.IsMastComponent(component))
        {
          MastPieces.Add(component);
        }
        else if (raftAdd.IsSailComponent(component))
        {
          SailPieces.Add(component);
        }
        else if (raftAdd.IsBoardingRampComponent(component))
        {
          raftAdd.OnBoardingRampAdded(component);
          _boardingRampsList.Add(component);
        }
        else if (raftAdd.IsAnchorMechanismComponent(component))
        {
          AnchorMechanismComponents.Add(component);
          if (controller.m_anchorMechanismComponents != AnchorMechanismComponents &&
              !controller.m_anchorMechanismComponents.Contains(component))
          {
            controller.m_anchorMechanismComponents.Add(component);
          }

          controller.InitAnchorComponent(component);
          AnchorPieces.Add(netView);
          if (controller.MovementController != null)
          {
            controller.MovementController.UpdateAnchorCapabilities();
            raftAdd.ApplyVehicleAnchorState(
              component,
              (int)controller.MovementController.vehicleAnchorState,
              raftAdd.GetAnchorStateText(
                (int)controller.MovementController.vehicleAnchorState,
                controller.Manager != null && controller.Manager.IsLandVehicle));
          }
        }
        else if (raftAdd.IsRudderComponent(component))
        {
          RudderPieces.Add(component);
          controller.SetShipWakeBounds();
        }
      }
    }

    public void OnPieceComponentsRemoved(
      VehiclePiecesController controller,
      ZNetView netView,
      Component[] components)
    {
      if (controller == null || netView == null || components == null || components.Length == 0) return;

      var raftRemove = RaftServiceRegistry.Current;
      for (var i = 0; i < components.Length; i++)
      {
        var component = components[i];
        if (component == null) continue;

        if (raftRemove.IsSailComponent(component))
        {
          SailPieces.Remove(component);
        }
        else if (raftRemove.IsMastComponent(component))
        {
          MastPieces.Remove(component);
        }
        else if (raftRemove.IsRudderComponent(component))
        {
          RudderPieces.Remove(component);
          if (controller.Manager != null && RudderPieces.Count > 0)
          {
            controller.SetShipWakeBounds();
          }
        }
        else if (raftRemove.IsAnchorMechanismComponent(component))
        {
          AnchorMechanismComponents.Remove(component);
          if (controller.m_anchorMechanismComponents != AnchorMechanismComponents)
          {
            controller.m_anchorMechanismComponents.Remove(component);
          }

          AnchorPieces.Remove(netView);

          if (controller.MovementController != null)
          {
            controller.MovementController.UpdateAnchorCapabilities();
            var removedZdo = netView.GetZDO();
            var isRemovedZdoDestroyed =
              removedZdo == null ||
              !removedZdo.IsValid() ||
              (ZDOMan.instance != null && ZDOMan.instance.GetZDO(removedZdo.m_uid) == null);
            var shouldRelease = AnchorStateHelper.ShouldReleaseAnchorOnLastAnchorRemoved(
              controller.BaseVehicleInitState != InitializationState.Pending,
              ZNetView.m_forceDisableInit,
              isRemovedZdoDestroyed,
              controller.MovementController.isAnchored,
              AnchorMechanismComponents.Count,
              VehiclePiecesController.m_pendingPieces.Count);
            if (shouldRelease)
            {
              controller.MovementController.SendSetAnchor(AnchorState.Recovered);
            }
          }
        }
        else if (raftRemove.IsBoardingRampComponent(component))
        {
          _boardingRampsList.Remove(component);
        }
      }
    }

    public void OnPieceNetViewAdded(ZNetView netView)
    {
      if (netView == null) return;
      if (RamPrefabRegistry.IsRam(netView.name))
      {
        RamPieces.Add(netView);
      }
    }

    public void OnPieceNetViewRemoved(ZNetView netView)
    {
      if (netView == null) return;
      if (netView.gameObject != null && PrefabNames.IsHull(netView.gameObject.name))
      {
        HullPieces.Remove(netView);
      }

      if (RamPrefabRegistry.IsRam(netView.name))
      {
        RamPieces.Remove(netView);
      }
    }

    public void OnPieceAdded(Piece piece, ZNetView? netView)
    {
      if (piece == null) return;
      var name = !string.IsNullOrEmpty(piece.name)
        ? piece.name
        : (netView != null && netView.gameObject != null ? netView.gameObject.name : string.Empty);
      if (!IsRaftPieceName(name)) return;

      TrackedPieces.Add(piece);
      if (name.IndexOf("sail", StringComparison.OrdinalIgnoreCase) >= 0) Sails.Add(piece);
      if (name.IndexOf("mast", StringComparison.OrdinalIgnoreCase) >= 0) Masts.Add(piece);
      if (name.IndexOf("rudder", StringComparison.OrdinalIgnoreCase) >= 0) Rudders.Add(piece);
      if (name.IndexOf("anchor", StringComparison.OrdinalIgnoreCase) >= 0) Anchors.Add(piece);
      if (name.IndexOf("boardingramp", StringComparison.OrdinalIgnoreCase) >= 0) BoardingRamps.Add(piece);
      if (name.IndexOf("hull", StringComparison.OrdinalIgnoreCase) >= 0) Hulls.Add(piece);
      if (name.IndexOf("boardingramp", StringComparison.OrdinalIgnoreCase) < 0 &&
          name.IndexOf("ram", StringComparison.OrdinalIgnoreCase) >= 0)
      {
        Rams.Add(piece);
      }
      if (name.IndexOf("steering", StringComparison.OrdinalIgnoreCase) >= 0 ||
          name.IndexOf(PrefabNames.ShipSteeringWheel, StringComparison.OrdinalIgnoreCase) >= 0)
      {
        SteeringWheels.Add(piece);
      }
    }

    public void OnPieceRemoved(Piece piece, ZNetView? netView)
    {
      if (piece == null) return;
      TrackedPieces.Remove(piece);
      Sails.Remove(piece);
      Masts.Remove(piece);
      Rudders.Remove(piece);
      Anchors.Remove(piece);
      BoardingRamps.Remove(piece);
      Hulls.Remove(piece);
      Rams.Remove(piece);
      SteeringWheels.Remove(piece);
    }

    public void OnVehicleBoundsRecalculated(Bounds localBounds)
    {
      LastLocalBounds = localBounds;
    }

    public void OnVehicleDestroyed()
    {
      TrackedPieces.Clear();
      Sails.Clear();
      Masts.Clear();
      Rudders.Clear();
      Anchors.Clear();
      BoardingRamps.Clear();
      Hulls.Clear();
      Rams.Clear();
      SteeringWheels.Clear();

      SailPieces.Clear();
      MastPieces.Clear();
      RudderPieces.Clear();
      _boardingRampsList.Clear();
      AnchorMechanismComponents.Clear();
      AnchorPieces.Clear();
      HullPieces.Clear();
      RamPieces.Clear();

      WasDestroyed = true;
    }
  }
}

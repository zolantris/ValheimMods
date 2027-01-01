// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.Controllers;
using ValheimVehicles.Interfaces;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Providers
{
  /// <summary>
  /// Tracks tool pieces (dock ropes, rope anchors, ladders, harness mechanisms)
  /// behind the <see cref="IToolsPieceModule"/> seam (Phase 0.3).
  /// </summary>
  public sealed class ToolsPieceModule : IToolsPieceModule
  {
    public const string Id = "tools";
    public string ModuleId => Id;

    public HashSet<Piece> TrackedPieces { get; } = new HashSet<Piece>();
    public HashSet<Piece> Ladders { get; } = new HashSet<Piece>();
    public HashSet<Piece> BoardingRamps { get; } = new HashSet<Piece>();
    public HashSet<Piece> DockAnchors { get; } = new HashSet<Piece>();
    public Piece? PrimaryDockAnchor { get; private set; }

    // Runtime piece collections owned by ToolsPieceModule (moved out of VehiclePiecesController).
    List<Component> IToolsPieceModule.Ladders => _ladderComponents;
    private readonly List<Component> _ladderComponents = new List<Component>();
    public List<Component> LadderComponents => _ladderComponents;

    List<Component> IToolsPieceModule.BoardingRamps => _boardingRampsList;
    private readonly List<Component> _boardingRampsList = new List<Component>();
    public List<Component> BoardingRampComponents => _boardingRampsList;

    public Bounds LastLocalBounds { get; private set; }
    public bool WasDestroyed { get; private set; }

    public static bool IsToolsPieceName(string? pieceName)
    {
      if (string.IsNullOrEmpty(pieceName)) return false;
      return pieceName!.IndexOf("rope", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("boardingramp", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0 ||
             pieceName.IndexOf("harness", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsLadder(GameObject? go)
    {
      return go != null &&
             !string.IsNullOrEmpty(go.name) &&
             go.name.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public void OnPieceComponentsAdded(
      VehiclePiecesController controller,
      ZNetView netView,
      Component[] components)
    {
      if (controller == null || netView == null || components == null || components.Length == 0) return;

      var toolsService = ToolsServiceRegistry.Current;
      for (var i = 0; i < components.Length; i++)
      {
        var component = components[i];
        if (component == null) continue;

        if (toolsService.TryRegisterLadder(component, controller))
        {
          _ladderComponents.Add(component);
        }
        else if (toolsService.IsBoardingRampComponent(component))
        {
          toolsService.OnBoardingRampAdded(component);
          _boardingRampsList.Add(component);
        }
      }
    }

    public void OnPieceComponentsRemoved(
      VehiclePiecesController controller,
      ZNetView netView,
      Component[] components)
    {
      if (controller == null || netView == null || components == null || components.Length == 0) return;

      var toolsService = ToolsServiceRegistry.Current;
      for (var i = 0; i < components.Length; i++)
      {
        var component = components[i];
        if (component == null) continue;

        if (toolsService.TryUnregisterLadder(component, controller))
        {
          _ladderComponents.Remove(component);
        }
        else if (toolsService.IsBoardingRampComponent(component))
        {
          _boardingRampsList.Remove(component);
        }
      }
    }

    public void OnPieceAdded(Piece piece, ZNetView? netView)
    {
      if (piece == null) return;
      var name = !string.IsNullOrEmpty(piece.name)
        ? piece.name
        : (netView != null && netView.gameObject != null ? netView.gameObject.name : string.Empty);
      if (!IsToolsPieceName(name)) return;

      TrackedPieces.Add(piece);
      if (name.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) >= 0)
      {
        Ladders.Add(piece);
      }

      if (name.IndexOf("boardingramp", StringComparison.OrdinalIgnoreCase) >= 0)
      {
        BoardingRamps.Add(piece);
      }

      if (name.IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0)
      {
        DockAnchors.Add(piece);
        if (PrimaryDockAnchor == null)
        {
          PrimaryDockAnchor = piece;
        }
      }
    }

    public void OnPieceRemoved(Piece piece, ZNetView? netView)
    {
      if (piece == null) return;
      TrackedPieces.Remove(piece);
      Ladders.Remove(piece);
      BoardingRamps.Remove(piece);
      if (DockAnchors.Remove(piece) && PrimaryDockAnchor == piece)
      {
        PrimaryDockAnchor = null;
        foreach (var candidate in DockAnchors)
        {
          PrimaryDockAnchor = candidate;
          break;
        }
      }
    }

    public void OnVehicleBoundsRecalculated(Bounds localBounds)
    {
      LastLocalBounds = localBounds;
    }

    public void OnVehicleDestroyed()
    {
      TrackedPieces.Clear();
      Ladders.Clear();
      BoardingRamps.Clear();
      DockAnchors.Clear();
      PrimaryDockAnchor = null;

      _ladderComponents.Clear();
      _boardingRampsList.Clear();

      WasDestroyed = true;
    }
  }
}

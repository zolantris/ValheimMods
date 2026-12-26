// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System.Collections.Generic;
using UnityEngine;

namespace ValheimVehicles.SharedScripts
{
  /// <summary>
  /// Minimal seam decoupling <see cref="ConvexHullAPI"/> from Valheim-specific
  /// piece metadata types such as <c>PrefabPieceData</c>.
  /// </summary>
  public interface IHullColliderSource
  {
    List<Collider> HullColliders { get; }
  }
}

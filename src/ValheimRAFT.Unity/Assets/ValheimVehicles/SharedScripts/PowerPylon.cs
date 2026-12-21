// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;

#endregion

namespace ValheimVehicles.SharedScripts.PowerSystem
{
  public class PowerPylon : MonoBehaviour, IPowerNode
  {
    private const string CoilConnectionPrefix = "coil_connection_";
    private const string TurretPivotName = "turret_pivot";
    private static readonly List<PowerPylon> ActivePylons = new();

    public Transform? wireConnector;
    public Transform? coilTop;
    public Transform? coilBottom;

    private readonly List<Transform> _coilConnections = new();
    private Transform? _turretPivot;

    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform property wrapper." */)]
    public bool HasRailTurret => _turretPivot != null;
    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform property wrapper." */)]
    public Vector3 TurretPoint => _turretPivot != null ? _turretPivot.position : ConnectorPoint;

    [SerializeField] private float maxConnectionDistance = 50f;

    [ExcludeFromCodeCoverage( /* Justification = "Unity serialized field accessor." */)]
    public float MaxConnectionDistance => maxConnectionDistance;

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour constructor." */)]
    public PowerPylon() {}

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour lifecycle." */)]
    protected virtual void Awake()
    {
      coilTop = transform.Find("coil/start");
      coilBottom = transform.Find("coil/end");
      wireConnector = transform.Find("wire_connector");
      CacheCoilConnections();

      // Disable legacy lightning_effects child if present on the prefab;
      // power transfer arcs are now rendered via EitrTransferBeam.
      var legacyLightning = transform.Find("lightning_effects");
      if (legacyLightning != null)
      {
        legacyLightning.gameObject.SetActive(false);
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform hierarchy lookup." */)]
    private void CacheCoilConnections()
    {
      _coilConnections.Clear();
      _turretPivot = null;
      var children = GetComponentsInChildren<Transform>(true);
      for (var i = 0; i < children.Length; i++)
      {
        var child = children[i];
        if (child == null) continue;
        if (child.name.StartsWith(CoilConnectionPrefix))
        {
          _coilConnections.Add(child);
        }
        else if (_turretPivot == null && child.name == TurretPivotName)
        {
          _turretPivot = child;
        }
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour lifecycle." */)]
    protected virtual void OnEnable()
    {
      if (!ActivePylons.Contains(this))
      {
        ActivePylons.Add(this);
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour lifecycle." */)]
    protected virtual void OnDisable()
    {
      ActivePylons.Remove(this);
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour lifecycle." */)]
    protected virtual void Start()
    {
#if !VALHEIM
      // todo make a simplified unity method for registering and testing these consumers with our PowerManager.
#endif
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour lifecycle." */)]
    private void OnDestroy()
    {
      ActivePylons.Remove(this);
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform/Random coil lookup." */)]
    public Vector3 GetRandomCoilConnectionPosition()
    {
      if (_coilConnections.Count > 0)
      {
        var index = Random.Range(0, _coilConnections.Count);
        var chosen = _coilConnections[index];
        if (chosen != null)
        {
          return chosen.position;
        }
      }

      return ConnectorPoint;
    }

    /// <summary>
    /// Picks the target-facing <c>coil_connection_*</c> transform from either the upper ring
    /// (for pylon/spire-to-pylon/spire transfers) or lower ring (for appliance transfers).
    /// </summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform coil lookup." */)]
    public Vector3 GetCoilConnectionPositionToward(Vector3 targetWorldPosition, bool preferUpperRing = true)
    {
      if (_coilConnections.Count == 0) return ConnectorPoint;

      var center = Vector3.zero;
      var validCount = 0;
      for (var i = 0; i < _coilConnections.Count; i++)
      {
        var coil = _coilConnections[i];
        if (coil == null) continue;
        center += coil.position;
        validCount++;
      }

      if (validCount == 0) return ConnectorPoint;
      center /= validCount;

      var toTarget = targetWorldPosition - center;
      toTarget.y = 0f;
      var hasHoriz = toTarget.sqrMagnitude > 0.0001f;
      var targetDir = hasHoriz ? toTarget.normalized : Vector3.forward;

      Transform? best = null;
      var bestScore = float.NegativeInfinity;

      for (var i = 0; i < _coilConnections.Count; i++)
      {
        var coil = _coilConnections[i];
        if (coil == null) continue;

        var isUpper = coil.position.y >= center.y - 0.01f;
        var ringBonus = (isUpper == preferUpperRing) ? 2.0f : 0.0f;

        var offset = coil.position - center;
        var horiz = new Vector3(offset.x, 0f, offset.z);
        var dot = hasHoriz && horiz.sqrMagnitude > 0.0001f
          ? Vector3.Dot(horiz.normalized, targetDir)
          : 0f;

        var score = ringBonus + dot;
        if (score > bestScore)
        {
          bestScore = score;
          best = coil;
        }
      }

      return best != null ? best.position : GetRandomCoilConnectionPosition();
    }

    /// <summary>
    /// If <paramref name="worldPosition"/> matches an active pylon's root position, returns a random
    /// <c>coil_connection_*</c> world position on that pylon; otherwise returns <paramref name="worldPosition"/>.
    /// </summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour registry lookup." */)]
    public static Vector3 ResolveVisualPosition(Vector3 worldPosition, float matchRadius = 1.5f)
    {
      var nearest = FindNearestActivePylon(worldPosition, matchRadius);
      return nearest != null ? nearest.GetRandomCoilConnectionPosition() : worldPosition;
    }

    /// <summary>
    /// If <paramref name="worldPosition"/> matches an active pylon's root position, returns a target-facing
    /// <c>coil_connection_*</c> world position on that pylon; otherwise returns <paramref name="worldPosition"/>.
    /// </summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour registry lookup." */)]
    public static Vector3 ResolveVisualPosition(Vector3 worldPosition, Vector3 towardWorldPosition, float matchRadius = 1.5f)
    {
      var nearest = FindNearestActivePylon(worldPosition, matchRadius);
      return nearest != null ? nearest.GetCoilConnectionPositionToward(towardWorldPosition) : worldPosition;
    }

    /// <summary>
    /// When both endpoints of a transfer arc fall within <c>matchRadius</c> of the same pylon
    /// (for example, a drain/charge pad placed next to a power pylon), keeps the pylon binding
    /// only on the endpoint that is actually closer to the pylon's root so the other endpoint
    /// resolves to the nearby pad/appliance instead of collapsing to a zero-length beam.
    /// </summary>
    public static void DisambiguateSharedPylonEndpoint(
      Vector3 pylonPosition,
      Vector3 fromWorldPosition,
      Vector3 toWorldPosition,
      out bool keepFromPylon,
      out bool keepToPylon)
    {
      var fromSqr = (pylonPosition - fromWorldPosition).sqrMagnitude;
      var toSqr = (pylonPosition - toWorldPosition).sqrMagnitude;
      if (fromSqr <= toSqr)
      {
        keepFromPylon = true;
        keepToPylon = false;
      }
      else
      {
        keepFromPylon = false;
        keepToPylon = true;
      }
    }

    /// <summary>
    /// Resolves a transfer beam's endpoints: if both endpoints are rail turret relays (<c>turret_pivot</c> present),
    /// connects turret-to-turret above; otherwise connects to target-facing <c>coil_connection_*</c> coils.
    /// </summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour visual pair wrapper; disambiguation logic is tested via DisambiguateSharedPylonEndpoint." */)]
    public static void ResolveVisualPair(
      Vector3 fromWorldPosition,
      Vector3 toWorldPosition,
      out Vector3 resolvedFrom,
      out Vector3 resolvedTo,
      float matchRadius = 1.5f)
    {
      ResolveVisualPair(fromWorldPosition, toWorldPosition, out resolvedFrom, out resolvedTo, out _, out _, matchRadius);
    }

    /// <summary>
    /// Resolves a transfer beam's endpoints and launch directions:
    /// - RailTurret ↔ RailTurret: connects turret-to-turret above (<see cref="Vector3.up"/>).
    /// - Pylon/Spire ↔ Pylon/Spire: connects upper coils (<see cref="Vector3.up"/>).
    /// - Pylon/Spire ↔ Appliance: pylon uses its lower coil launching downward (<see cref="Vector3.down"/>),
    ///   while the appliance launches upward (<see cref="Vector3.up"/>).
    /// </summary>
    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour visual pair wrapper; disambiguation logic is tested via DisambiguateSharedPylonEndpoint." */)]
    public static void ResolveVisualPair(
      Vector3 fromWorldPosition,
      Vector3 toWorldPosition,
      out Vector3 resolvedFrom,
      out Vector3 resolvedTo,
      out Vector3 fromDirection,
      out Vector3 toDirection,
      float matchRadius = 1.5f)
    {
      fromDirection = Vector3.up;
      toDirection = Vector3.up;

      var fromPylon = FindNearestActivePylon(fromWorldPosition, matchRadius);
      var toPylon = FindNearestActivePylon(toWorldPosition, matchRadius);

      if (fromPylon != null && fromPylon == toPylon)
      {
        DisambiguateSharedPylonEndpoint(
          fromPylon.transform.position,
          fromWorldPosition,
          toWorldPosition,
          out var keepFromPylon,
          out var keepToPylon);
        if (!keepFromPylon) fromPylon = null;
        if (!keepToPylon) toPylon = null;
      }

      if (fromPylon != null && toPylon != null && fromPylon.HasRailTurret && toPylon.HasRailTurret)
      {
        resolvedFrom = fromPylon.TurretPoint;
        resolvedTo = toPylon.TurretPoint;
        return;
      }

      var isRelayToRelay = fromPylon != null && toPylon != null;
      if (fromPylon != null)
      {
        var useUpper = isRelayToRelay || fromPylon.HasRailTurret;
        resolvedFrom = fromPylon.GetCoilConnectionPositionToward(toWorldPosition, preferUpperRing: useUpper);
        fromDirection = useUpper ? Vector3.up : Vector3.down;
      }
      else
      {
        resolvedFrom = fromWorldPosition;
      }

      if (toPylon != null)
      {
        var useUpper = isRelayToRelay || toPylon.HasRailTurret;
        resolvedTo = toPylon.GetCoilConnectionPositionToward(fromWorldPosition, preferUpperRing: useUpper);
        toDirection = useUpper ? Vector3.up : Vector3.down;
      }
      else
      {
        resolvedTo = toWorldPosition;
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour registry lookup." */)]
    private static PowerPylon? FindNearestActivePylon(Vector3 worldPosition, float matchRadius)
    {
      var maxSqr = matchRadius * matchRadius;
      PowerPylon? nearest = null;
      var bestSqr = maxSqr;

      for (var i = ActivePylons.Count - 1; i >= 0; i--)
      {
        var pylon = ActivePylons[i];
        if (pylon == null)
        {
          ActivePylons.RemoveAt(i);
          continue;
        }

        var sqr = (pylon.transform.position - worldPosition).sqrMagnitude;
        if (sqr <= bestSqr)
        {
          bestSqr = sqr;
          nearest = pylon;
        }
      }

      return nearest;
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour property." */)]
    public string NetworkId
    {
      get;
      private set;
    } = string.Empty;

    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform property." */)]
    public Vector3 Position => transform.position;
    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour property." */)]
    public bool IsActive => true;

    [ExcludeFromCodeCoverage( /* Justification = "Unity Transform property." */)]
    public Vector3 ConnectorPoint
    {
      get
      {
        if (wireConnector != null) return wireConnector.position;
        if (coilTop != null) return coilTop.position;
        return transform.position + Vector3.up * 2f;
      }
    }

    [ExcludeFromCodeCoverage( /* Justification = "Unity MonoBehaviour property setter." */)]
    public void SetNetworkId(string id)
    {
      NetworkId = id;
    }
  }
}
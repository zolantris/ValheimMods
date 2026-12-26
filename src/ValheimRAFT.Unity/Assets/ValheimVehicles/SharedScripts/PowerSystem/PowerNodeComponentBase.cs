using PowerSystem.Interfaces;
// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System.Collections.Generic;
using UnityEngine;
using Zolantris.ModUtils;

#endregion

namespace PowerSystem.SharedScripts
{
  public abstract class PowerNodeComponentBase : MonoBehaviour, IPowerNode
  {
    private static readonly List<PowerNodeComponentBase> ActiveNodes = new();

    [SerializeField] public Transform connectorPointTransform;
    protected string networkId = string.Empty;
    [SerializeField] public bool canSelfRegisterToNetwork = false;

    protected virtual void Awake()
    {
      LoggerProvider.LogInfo($"[PowerNodeComponentBase] Awake on {name} ({gameObject.GetInstanceID()})");
      AssignConnectorPoint();
      if (!ActiveNodes.Contains(this))
      {
        ActiveNodes.Add(this);
      }
    }

    protected virtual void OnDestroy()
    {
      ActiveNodes.Remove(this);
    }

    public Vector3 ConnectorPoint => connectorPointTransform != null ? connectorPointTransform.position : transform.position;

    public string NetworkId
    {
      get => networkId;
      set => networkId = value;
    }

    public virtual Vector3 Position => connectorPointTransform ? ConnectorPoint : transform.position;
    public abstract bool IsActive { get; }

    public virtual void AssignConnectorPoint()
    {
      if (!connectorPointTransform)
      {
        connectorPointTransform = FindCoilConnectorEnd(transform);
      }
      if (!connectorPointTransform)
      {
        connectorPointTransform = transform.Find("power_connection_point");
      }
      if (!connectorPointTransform)
      {
        connectorPointTransform = transform.Find("power_connector");
      }
      if (!connectorPointTransform)
        connectorPointTransform = transform;
    }

    private static Transform? FindCoilConnectorEnd(Transform root)
    {
      var direct = root.Find("coil_connector/end");
      if (direct != null) return direct;

      var transforms = root.GetComponentsInChildren<Transform>(true);
      for (var i = 0; i < transforms.Length; i++)
      {
        var t = transforms[i];
        if (t != null && t.name == "coil_connector")
        {
          var end = t.Find("end");
          return end != null ? end : t;
        }
      }

      return null;
    }

    /// <summary>
    /// If <paramref name="worldPosition"/> matches an active power node's root position, returns its
    /// resolved <see cref="ConnectorPoint"/> (e.g. <c>coil_connector/end</c>); otherwise returns <paramref name="worldPosition"/>.
    /// </summary>
    public static Vector3 ResolveVisualPosition(Vector3 worldPosition, float matchRadius = 1.5f)
    {
      var maxSqr = matchRadius * matchRadius;
      PowerNodeComponentBase? nearest = null;
      var bestSqr = maxSqr;

      for (var i = ActiveNodes.Count - 1; i >= 0; i--)
      {
        var node = ActiveNodes[i];
        if (node == null)
        {
          ActiveNodes.RemoveAt(i);
          continue;
        }

        if (!node.isActiveAndEnabled) continue;

        var sqr = (node.transform.position - worldPosition).sqrMagnitude;
        if (sqr <= bestSqr)
        {
          bestSqr = sqr;
          nearest = node;
        }
      }

      return nearest != null ? nearest.ConnectorPoint : worldPosition;
    }

    public virtual void SetNetworkId(string id)
    {
      networkId = id;
    }
  }
}
using System.Collections.Generic;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.SharedScripts.RailSystem;

namespace ValheimVehicles.Integrations.RailSystem;

/// <summary>
/// Client-side proximity pool that spawns temporary placeholder pole cubes
/// connected by wire LineRenderers near the local player and active rail cars.
/// Keeps long cross-biome lines free of ZDO overhead.
/// </summary>
public class RailVisualPolePool : MonoBehaviour
{
  private const float WireAttachHeight = 3.8f;
  private readonly List<Vector3> _focusBuffer = new();
  private readonly List<RailVisualPoleInstanceData> _visibleBuffer = new();
  private readonly List<GameObject> _pool = new();
  private float _nextRefresh;
  private const float RefreshInterval = 0.5f;

  private void Update()
  {
    if (Time.time < _nextRefresh) return;
    _nextRefresh = Time.time + RefreshInterval;

    var controller = RailNetworkController.Instance;
    if (controller == null)
    {
      DeactivateUnused(0);
      return;
    }

    _focusBuffer.Clear();
    if (Player.m_localPlayer != null)
    {
      _focusBuffer.Add(Player.m_localPlayer.transform.position);
    }

    var renderRadius = RailConfig.VisualPoleRenderRadius?.Value ?? 120f;
    RailVisualPoleSelector.CollectVisiblePoles(controller.Simulation.Graph, _focusBuffer, renderRadius, _visibleBuffer);

    var showWires = RailConfig.EnableGuideBeams?.Value ?? true;
    for (var i = 0; i < _visibleBuffer.Count; i++)
    {
      var data = _visibleBuffer[i];
      var go = GetOrCreatePooledPole(i);
      go.SetActive(true);
      go.transform.position = data.Position;

      var hover = go.GetComponent<RailTempPoleHover>();
      if (hover != null)
      {
        hover.LineId = data.LineId;
      }

      var lr = go.GetComponent<LineRenderer>();
      if (lr != null)
      {
        lr.enabled = showWires && data.HasNextPoint;
        if (lr.enabled)
        {
          if (data.HasPrevPoint)
          {
            // First pole on line: continuous wire StationA -> Pole[0] -> NextPoint
            lr.positionCount = 3;
            lr.SetPosition(0, data.PrevPoint + Vector3.up * WireAttachHeight);
            lr.SetPosition(1, data.Position + Vector3.up * WireAttachHeight);
            lr.SetPosition(2, data.NextPoint + Vector3.up * WireAttachHeight);
          }
          else
          {
            lr.positionCount = 2;
            lr.SetPosition(0, data.Position + Vector3.up * WireAttachHeight);
            lr.SetPosition(1, data.NextPoint + Vector3.up * WireAttachHeight);
          }

          if (ColorUtility.TryParseHtmlString(data.ColorHex, out var lineColor))
          {
            lr.startColor = lineColor;
            lr.endColor = lineColor;
          }
        }
      }
    }

    DeactivateUnused(_visibleBuffer.Count);
  }

  private GameObject GetOrCreatePooledPole(int index)
  {
    while (_pool.Count <= index)
    {
      var root = new GameObject("VV_TempRailGuidePole");
      root.transform.SetParent(transform, false);

      var baseMat = Prefabs.LoadValheimAssets.woodFloorPiece != null
        ? Prefabs.LoadValheimAssets.woodFloorPiece.GetComponentInChildren<MeshRenderer>(true)?.sharedMaterial
        : null;
      var postMat = baseMat != null
        ? new Material(baseMat) { color = new Color(0.32f, 0.32f, 0.36f) }
        : new Material(Shader.Find("Custom/Piece") ?? Shader.Find("Sprites/Default"));
      var capMat = baseMat != null
        ? new Material(baseMat) { color = new Color(0.22f, 0.85f, 0.95f) }
        : new Material(Shader.Find("Custom/Piece") ?? Shader.Find("Sprites/Default"));

      // Placeholder pole post (cube)
      var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
      post.name = "PolePost";
      post.transform.SetParent(root.transform, false);
      post.transform.localPosition = new Vector3(0f, 2f, 0f);
      post.transform.localScale = new Vector3(0.25f, 4f, 0.25f);
      var postRenderer = post.GetComponent<Renderer>();
      if (postRenderer != null) postRenderer.sharedMaterial = postMat;

      // Placeholder top wire insulator cap (cube)
      var cap = GameObject.CreatePrimitive(PrimitiveType.Cube);
      cap.name = "WireCap";
      var capCol = cap.GetComponent<Collider>();
      if (capCol != null) Destroy(capCol);
      cap.transform.SetParent(root.transform, false);
      cap.transform.localPosition = new Vector3(0f, WireAttachHeight, 0f);
      cap.transform.localScale = new Vector3(0.42f, 0.3f, 0.42f);
      var capRenderer = cap.GetComponent<Renderer>();
      if (capRenderer != null) capRenderer.sharedMaterial = capMat;

      root.AddComponent<RailTempPoleHover>();

      var lr = root.AddComponent<LineRenderer>();
      lr.startWidth = 0.08f;
      lr.endWidth = 0.08f;
      lr.useWorldSpace = true;
      lr.material = new Material(Shader.Find("Sprites/Default"));

      root.SetActive(false);
      _pool.Add(root);
    }

    return _pool[index];
  }

  private void DeactivateUnused(int activeCount)
  {
    for (var i = activeCount; i < _pool.Count; i++)
    {
      if (_pool[i] != null && _pool[i].activeSelf)
      {
        _pool[i].SetActive(false);
      }
    }
  }
}

public class RailTempPoleHover : MonoBehaviour, Hoverable
{
  public string LineId = string.Empty;

  public string GetHoverText()
  {
    var routeName = RailNetworkController.Instance != null
      ? RailNetworkController.Instance.Simulation.GetLineDisplayName(LineId)
      : LineId;
    return $"Eitr Guide Pole (Auto-Built)\nRoute: {routeName}\nRemove & refund via either connected Rail Station GUI";
  }

  public string GetHoverName() => "Eitr Guide Pole (Auto-Built)";
  public float GetHoverOffset() => 0f;
}

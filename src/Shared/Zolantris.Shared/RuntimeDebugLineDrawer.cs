// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

#endregion

namespace Zolantris.Shared
{
  public interface IRuntimeDebugLine
  {
    bool IsValid { get; }
    bool Enabled { get; set; }
    void Configure(Vector3 start, Vector3 end, Color color, float width, bool overrideMaterialColor);
  }

  public class RuntimeDebugLineDrawer : SingletonBehaviour<RuntimeDebugLineDrawer>
  {
    private static GameObject _singletonObject;
    public static Material DebugRayMaterial;
    public static Func<float> TimeProvider = () => Time.realtimeSinceStartup;
    public static Func<float, IRuntimeDebugLine>? CreateLineOverride;
    public static Func<RuntimeDebugLineDrawer, bool> IsInstanceActiveCheck = inst => inst != null && inst.isActiveAndEnabled;
#if UNITY_EDITOR
    public static bool IsEnabled = true;
#else
    public static bool IsEnabled = false;
#endif
    public static bool HasMaterialColorOverride = true;
    public static Color TRed = new(1f, 0, 0, 0.75f);
    public static Color TGreen = new(0, 1, 0, 0.75f);
    public static Color TBlue = new(0, 0.5f, 1, 0.75f);
    public static Color TOrange = new(1, 0.5f, 0, 0.75f);
    public static Color TYellow = new(1, 1f, 0, 0.75f);
    private readonly Queue<LineInstance> _linePool = new();
    private readonly List<LineInstance> _lines = new();
    private Material _defaultMat;

    private void Update()
    {
      if (!IsEnabled) return;
      var now = TimeProvider();
      for (var i = 0; i < _lines.Count; ++i)
      {
        var line = _lines[i];
        if (line.active && now > line.expiry)
        {
          if (line.renderer.IsValid)
            line.renderer.Enabled = false;
          line.active = false;
          _linePool.Enqueue(line);
        }
      }
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    public override void OnAwake()
    {
      if (_defaultMat == null)
      {
        if (DebugRayMaterial == null)
        {
          var shader = Shader.Find("Sprites/Default");
          _defaultMat = new Material(shader)
          {
            color = Color.white,
            renderQueue = 3000 // Optional: transparent queue
          };
        }
        else
        {
          _defaultMat = DebugRayMaterial;
          _defaultMat.renderQueue = 3000; // Optional: transparent queue
        }
      }
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static void Init()
    {
      if (!IsEnabled) return;
      _singletonObject = new GameObject("RuntimeDebugLineDrawer_Singleton", typeof(RuntimeDebugLineDrawer));
      Instance = _singletonObject.GetComponent<RuntimeDebugLineDrawer>();
      DontDestroyOnLoad(_singletonObject);
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static IRuntimeDebugLine CreateUnityLine(float width)
    {
      var go = new GameObject("[DebugLine]");
      go.transform.SetParent(Instance!.transform, false);
      var lr = go.AddComponent<LineRenderer>();
      lr.material = Instance._defaultMat;
      lr.positionCount = 2;
      lr.startWidth = width;
      lr.endWidth = width;
      lr.shadowCastingMode = ShadowCastingMode.Off;
      lr.receiveShadows = false;
      lr.useWorldSpace = true;
      return new UnityLineRendererAdapter(lr);
    }

    public static void DrawLine(Vector3 start, Vector3 end, Color color, float duration = 0.1f, float width = 0.04f)
    {
      if (!IsEnabled) return;
      if (ReferenceEquals(Instance, null)) Init();
      if (ReferenceEquals(Instance, null) || !IsInstanceActiveCheck(Instance)) return;

      // Reuse a pooled line or create new
      LineInstance? inst = null;
      while (Instance._linePool.Count > 0 && inst == null)
      {
        var candidate = Instance._linePool.Dequeue();
        if (candidate.renderer.IsValid) inst = candidate;
      }
      if (inst == null)
      {
        var renderer = CreateLineOverride != null ? CreateLineOverride(width) : CreateUnityLine(width);
        inst = new LineInstance { renderer = renderer };
        Instance._lines.Add(inst);
      }

      inst.active = true;
      inst.expiry = TimeProvider() + Mathf.Max(0.016f, duration);
      inst.renderer.Enabled = true;
      inst.renderer.Configure(start, end, color, width, HasMaterialColorOverride);
    }

    public static void ClearAll()
    {
      if (ReferenceEquals(Instance, null)) return;
      if (Instance._lines.Count == 0) return;
      foreach (var l in Instance._lines)
      {
        if (l.renderer.IsValid)
          l.renderer.Enabled = false;
        l.active = false;
        Instance._linePool.Enqueue(l);
      }
    }

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private sealed class UnityLineRendererAdapter : IRuntimeDebugLine
    {
      private readonly LineRenderer _lr;
      public UnityLineRendererAdapter(LineRenderer lr) => _lr = lr;
      public bool IsValid => _lr;
      public bool Enabled { get => _lr.enabled; set => _lr.enabled = value; }
      public void Configure(Vector3 start, Vector3 end, Color color, float width, bool overrideMaterialColor)
      {
        _lr.SetPosition(0, start);
        _lr.SetPosition(1, end);
        if (overrideMaterialColor) _lr.material.color = color;
        _lr.startColor = color;
        _lr.endColor = color;
        _lr.startWidth = width;
        _lr.endWidth = width;
      }
    }

    private class LineInstance
    {
      public bool active;
      public float expiry;
      public IRuntimeDebugLine renderer = null!;
    }
  }
}
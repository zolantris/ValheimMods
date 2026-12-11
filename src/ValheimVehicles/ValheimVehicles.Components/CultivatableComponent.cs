using System;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.Structs;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Utils;
using Logger = Jotunn.Logger;

namespace ValheimVehicles.Components;

public class CultivatableComponent : MonoBehaviour
{
  private ZNetView m_nview;

  private static readonly CultivatableCore ChildRegistry = new();

  private float textureScale = CultivatableCore.DefaultTextureScale;

  public bool isCultivatable { get; set; } = true;

  // A HeightMap was removed here. Heightmap.Awake registers itself in Heightmap.s_heightmaps, but without a material it
  // disables itself and never generates m_heights,. Once the vehicle sails into newly loaded zones it sits ahead of the
  // real terrain in that list, so Heightmap.FindHeightmap/GetHeight near the vehicle resolve to it and throw
  // ArgumentOutOfRangeException (e.g. Fireplace.CheckUnderTerrain every 4s per fire). Planting is handled by Plantable_Patch.

  public void Awake()
  {
    m_nview = GetComponent<ZNetView>();
    var wnt = GetComponent<WearNTear>();
    if ((bool)wnt)
      wnt.m_onDestroyed =
        (Action)Delegate.Combine(wnt.m_onDestroyed, new Action(OnDestroyed));
  }

  public void Start()
  {
    UpdateMaterial();
  }

  public void UpdateMaterial()
  {
    var uvParams = CultivatableCore.ComputeUvParams(
      transform.parent != null,
      transform.position,
      transform.localPosition,
      transform.eulerAngles.y,
      transform.localEulerAngles.y,
      transform.localScale,
      textureScale);

    var renderers = GetComponentsInChildren<MeshRenderer>();
    for (var i = 0; i < renderers.Length; i++)
    {
      var mat = renderers[i].material;
      mat.SetTextureOffset("_MainTex", uvParams.Offset);
      mat.SetTextureScale("_MainTex", uvParams.Scale);
      mat.SetTextureOffset("_MainNormal", uvParams.Offset);
      mat.SetTextureScale("_MainNormal", uvParams.Scale);
      mat.SetFloat("_MainRotation", uvParams.Rotation);
    }
  }

  private void OnDestroyed()
  {
    if (m_nview == null || m_nview.m_zdo == null) return;
    var myid =
      ZdoWatchController.Instance.GetOrCreatePersistentID(m_nview.m_zdo);
    var list = ChildRegistry.TakeChildren(myid);
    if (list == null) return;

    for (var i = 0; i < list.Count; i++)
    {
      var zdo = ZdoWatchController.Instance.GetZdo(list[i]);
      if (zdo == null) continue;

      var obj = ZNetScene.instance.FindInstance(zdo);
      if ((bool)obj)
      {
        if (gameObject == obj || transform.IsChildOf(obj.transform))
        {
          Logger.LogWarning(
            $" gameObject == obj || transform.IsChildOf(obj.transform) {gameObject} == {obj} || {transform.IsChildOf(obj.transform)}");
          continue;
        }

        var wnt = obj.GetComponent<WearNTear>();
        if ((bool)wnt)
        {
          wnt.Destroy();
          continue;
        }

        var netview = obj.GetComponent<ZNetView>();
        if ((bool)netview) netview.Destroy();
      }
      else
      {
        ZDOMan.instance.DestroyZDO(zdo);
      }
    }
  }

  public string GetHoverName()
  {
    return "";
  }

  public string GetHoverText()
  {
    return "";
  }

  public bool Interact(Humanoid user, bool hold, bool alt)
  {
    return true;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    return false;
  }

  public void AddNewChild(ZNetView child)
  {
    AddNewChild(
      ZdoWatchController.Instance.GetOrCreatePersistentID(m_nview.m_zdo),
      child);
  }

  public static void InitPiece(ZNetView netview)
  {
    var id = GetParentID(netview);
    if (id != 0) AddChild(id, netview);
  }

  public static int GetParentID(ZNetView netview)
  {
    var id = netview.m_zdo.GetInt(VehicleZdoVars.MBCultivatableParentIdHash);
    if (id == 0)
    {
      var zdoid = netview.m_zdo.GetZDOID(VehicleZdoVars.MBCultivatableParentHash);
      if (zdoid != ZDOID.None && ZDOMan.instance != null)
      {
        var zdoparent = ZDOMan.instance.GetZDO(zdoid);
        id = zdoparent == null
          ? ZdoUtils.ZdoIdToId(zdoid)
          : ZdoWatchController.Instance.GetOrCreatePersistentID(zdoparent);
        netview.m_zdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, id);
      }
    }

    return id;
  }

  public static void AddNewChild(int parent, ZNetView child)
  {
    child.m_zdo.Set(VehicleZdoVars.MBCultivatableParentIdHash, parent);
    AddChild(parent, child);
  }

  public static void AddChild(int parent, ZNetView child)
  {
    var sp = child.GetComponent<StaticPhysics>();
    if ((bool)sp) Destroy(sp);

    AddChild(parent,
      ZdoWatchController.Instance.GetOrCreatePersistentID(child.m_zdo));
  }

  private static void AddChild(int parent, int child)
  {
    ChildRegistry.AddChild(parent, child);
  }
}
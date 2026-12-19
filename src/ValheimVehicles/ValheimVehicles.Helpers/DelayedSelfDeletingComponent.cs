using System;
using UnityEngine;
namespace ValheimVehicles.Helpers;

public class DelayedSelfDeletingComponent : MonoBehaviour
{
  public float delayTimeInSeconds = 2f;
  protected ZNetView? m_nview;
  protected bool IsGhost { get; private set; }

  private void Start()
  {
    m_nview = GetComponent<ZNetView>();
    if (m_nview == null || !m_nview.IsValid() || m_nview.m_ghost)
    {
      IsGhost = true;
      OnGhostStart();
      return;
    }

    OnPlaced();

    if (delayTimeInSeconds <= 0f)
    {
      DestroySelf();
      return;
    }

    Invoke(nameof(DestroySelf), delayTimeInSeconds);
  }

  protected virtual void OnGhostStart()
  {
  }

  protected virtual void OnPlaced()
  {
  }

  protected void DestroySelf()
  {
    if (ZNetScene.instance == null)
    {
      Destroy(gameObject);
      return;
    }

    ZNetScene.instance.Destroy(gameObject);
  }
}
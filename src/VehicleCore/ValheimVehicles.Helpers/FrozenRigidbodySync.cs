using UnityEngine;
namespace ValheimVehicles.Helpers;

/// <summary>
/// Mostly a Placeholder/Backup for Rigidbody Syncing when parent is a moving or syncing rigidbody and we still need accurate physics when freezing in place (relative to parent).
/// </summary>
public class FrozenRigidbodySync
{
  private Vector3 frozenLocalPos;
  private Quaternion frozenLocalRot = Quaternion.identity;
  public bool isFrozen;
  public bool mustSync = true;


  public Rigidbody m_body;
  public Rigidbody m_targetBody;
  public System.Action<Vector3, Quaternion>? OnLargeJumpSnap;

  public Vector3 FrozenLocalPos => frozenLocalPos;
  public Quaternion FrozenLocalRot => frozenLocalRot;

  public void Init(Rigidbody current, Rigidbody target)
  {
    m_body = current;
    m_targetBody = target;
  }

  public Vector3 GetFrozenSyncPoint()
  {
    return m_targetBody.position + m_targetBody.rotation * frozenLocalPos;
  }
  public Quaternion GetFrozenSyncRotation()
  {
    return m_targetBody.rotation * frozenLocalRot;
  }

  public void SetFrozenLocalPose(Vector3 localPos, Quaternion localRot)
  {
    frozenLocalPos = localPos;
    frozenLocalRot = localRot;
  }

  public void SetFrozenState(bool val)
  {
    SetFrozenState(val, preserveLocalPose: false);
  }

  public void SetFrozenState(bool val, bool preserveLocalPose)
  {
    if (!m_body || !m_body.isKinematic || !m_targetBody)
    {
      isFrozen = false;
      return;
    }

    if (val && !preserveLocalPose)
    {
      SyncFrozenPosition();
    }
    isFrozen = val;
  }

  public void SyncFrozenPosition()
  {
    frozenLocalPos = Quaternion.Inverse(m_targetBody.rotation) * (m_body.position - m_targetBody.position);
    frozenLocalRot = Quaternion.Inverse(m_targetBody.rotation) * m_body.rotation;
  }

  public void FixedUpdate()
  {
    if (!mustSync || !m_body || !m_body.isKinematic || !m_targetBody) return;
    var worldPos = GetFrozenSyncPoint();
    var worldRot = GetFrozenSyncRotation();

    if (Vector3.Distance(worldPos, m_body.position) > 150f)
    {
      if (OnLargeJumpSnap != null)
      {
        OnLargeJumpSnap(worldPos, worldRot);
      }
      else
      {
        m_body.position = worldPos;
        m_body.rotation = worldRot;
        if (m_body.transform != null)
        {
          m_body.transform.SetPositionAndRotation(worldPos, worldRot);
        }
      }
      return;
    }

    m_body.Move(worldPos, worldRot);
  }
}
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using UnityEngine;

namespace PowerSystem.Components;

/// <summary>
/// Attached to the physical shield barrier collider child so Valheim melee attacks,
/// projectiles, and AoE hits strike the shield as an <see cref="IDestructible"/> obstacle.
/// </summary>
public class PowerShieldBarrierReceiver : MonoBehaviour, IDestructible
{
  public PowerShieldEmitterBridge? Emitter { get; set; }

  public DestructibleType GetDestructibleType()
  {
    return DestructibleType.Default;
  }

  public void Damage(HitData hit)
  {
    if (hit == null || Emitter == null) return;
    if (!Emitter.IsBarrierDeployed) return;

    var attacker = hit.GetAttacker();
    var origin = attacker != null ? attacker.transform.position : hit.m_point - hit.m_dir;
    if (Emitter.ShouldAllowAttackFromWorldPoint(origin))
    {
      return;
    }

    var totalDamage = hit.GetTotalDamage();
    if (float.IsNaN(totalDamage) || float.IsInfinity(totalDamage) || totalDamage <= 0f) return;

    var hitPoint = hit.m_point != Vector3.zero ? hit.m_point : transform.position;
    Emitter.ReceiveImpactDamage(totalDamage, hitPoint);
  }
}

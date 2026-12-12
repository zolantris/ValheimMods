using System;
using System.Collections.Generic;
using JetBrains.Annotations;
using UnityEngine;

namespace Zolantris.Shared
{
  public interface IParticleSystemCollisionForwarder
  {
    void OnParticleCollisionEvent(GameObject other, [CanBeNull] List<ParticleCollisionEvent> collisionEvent);
  }

  [RequireComponent(typeof(ParticleSystem))]
  public class ParticleSystem_CollisionForwarder : MonoBehaviour
  {
    public static Action<ParticleSystem, GameObject, List<ParticleCollisionEvent>> CollectCollisionEventsAction =
      (ps, other, events) => ParticlePhysicsExtensions.GetCollisionEvents(ps, other, events);
    public static Func<GameObject, string> GetObjectNameAction =
      other => other != null ? other.name : "null";
    public static Action<ParticleSystem_CollisionForwarder> ResolveComponentsAction = ResolveUnityComponents;

    private ParticleSystem _ps;
    public IParticleSystemCollisionForwarder _forwarder;
    private readonly List<ParticleCollisionEvent> _events = new();
    public bool ShouldCollectEvents;

    [System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    private static void ResolveUnityComponents(ParticleSystem_CollisionForwarder comp)
    {
      comp._ps = comp.GetComponent<ParticleSystem>();
      comp._forwarder = comp.GetComponentInParent<IParticleSystemCollisionForwarder>();
    }

    private void Awake()
    {
      ResolveComponentsAction(this);
    }

    public void SetForwarder(IParticleSystemCollisionForwarder forwarder)
    {
      _forwarder = forwarder;
    }

    private void OnParticleCollision(GameObject other)
    {
      if (ShouldCollectEvents)
      {
        CollectCollisionEventsAction(_ps, other, _events);
      }

      var events = ShouldCollectEvents ? _events : null;

      _forwarder?.OnParticleCollisionEvent(other, events);
      LoggerProvider.LogDebug($"[ParticleSystem_CollisionForwarder] hit {GetObjectNameAction(other)}  events={events}");
    }
  }
}
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Helpers;

namespace ValheimVehicles.Components;

/// <summary>
/// Implemented by parent prefab components (such as <see cref="Integrations.RailSystem.VehicleStationComponent"/>)
/// that delegate player interaction and hover prompts to an embedded <see cref="EmbeddedMechanismSwitch"/> child.
/// </summary>
public interface IEmbeddedSwitchHandler
{
  bool OnSwitchInteract(Humanoid user, bool hold, bool alt);
  bool OnSwitchUseItem(Humanoid user, ItemDrop.ItemData item);
  string GetSwitchHoverText();
  string GetSwitchHoverName();
}

/// <summary>
/// Reusable embedded lever switch component for prefabs that contain a nested
/// <c>mechanism_switch</c> child. Provides the full <see cref="AnimatedLeverMechanism"/>
/// lever/gear animation and player hand IK pull animation without running standalone
/// <see cref="MechanismSwitch"/> config sync, swivel binding, or selector-panel logic.
/// </summary>
[ExcludeFromCodeCoverage]
public class EmbeddedMechanismSwitch : AnimatedLeverMechanism, IAnimatorHandler, Interactable, IHoverableObj
{
  private readonly List<Humanoid> _localAnimatedHumanoids = new();
  private readonly SmoothToggleLerp _handDistanceLerp = new();
  private IEmbeddedSwitchHandler? _handler;

  public float lerpedHandDistance;
  public string FallbackHoverName = string.Empty;
  public string FallbackHoverText = string.Empty;

  /// <summary>
  /// Explicitly binds a parent handler; if not called, the switch automatically
  /// discovers the nearest <see cref="IEmbeddedSwitchHandler"/> in its parent hierarchy.
  /// </summary>
  public void BindHandler(IEmbeddedSwitchHandler? handler)
  {
    _handler = handler;
  }

  /// <summary>
  /// Finds the embedded <c>mechanism_switch</c> child under <paramref name="parent"/>,
  /// strips any standalone switch/network/piece components from the child, and attaches
  /// (or returns an existing) <see cref="EmbeddedMechanismSwitch"/>.
  /// </summary>
  public static EmbeddedMechanismSwitch? AttachToChild(Transform parent, string? childName = null)
  {
    if (parent == null) return null;

    var targetName = EmbeddedMechanismSwitchCore.ResolveSwitchChildName(childName);
    var switchTransform = parent.Find(targetName) ?? FindChildRecursive(parent, targetName);

    if (switchTransform == null) return null;

    var switchGo = switchTransform.gameObject;

    // Ensure standalone MechanismSwitch / nested piece components do not interfere
    var standaloneSwitch = switchGo.GetComponent<MechanismSwitch>();
    if (standaloneSwitch != null) DestroyImmediate(standaloneSwitch);
    var nestedNview = switchGo.GetComponent<ZNetView>();
    if (nestedNview != null) DestroyImmediate(nestedNview);
    var nestedPiece = switchGo.GetComponent<Piece>();
    if (nestedPiece != null) DestroyImmediate(nestedPiece);
    var nestedWnt = switchGo.GetComponent<WearNTear>();
    if (nestedWnt != null) DestroyImmediate(nestedWnt);

    var embeddedSwitch = switchGo.GetComponent<EmbeddedMechanismSwitch>();
    if (embeddedSwitch == null)
    {
      embeddedSwitch = switchGo.AddComponent<EmbeddedMechanismSwitch>();
    }

    return embeddedSwitch;
  }

  private static Transform? FindChildRecursive(Transform parent, string targetName)
  {
    for (var i = 0; i < parent.childCount; i++)
    {
      var child = parent.GetChild(i);
      if (child.name == targetName) return child;
      var found = FindChildRecursive(child, targetName);
      if (found != null) return found;
    }

    return null;
  }

  private IEmbeddedSwitchHandler? ResolveHandler()
  {
    if (_handler != null)
    {
      if (_handler is Object unityObj && unityObj == null)
      {
        _handler = null;
      }
      else
      {
        return _handler;
      }
    }

    _handler = GetComponentInParent<IEmbeddedSwitchHandler>();
    return _handler;
  }

  private void OnEnable()
  {
    OnToggleCompleted += OnAnimationsComplete;
  }

  private void OnDisable()
  {
    OnToggleCompleted -= OnAnimationsComplete;
    RemoveAllAnimatorsFromPullSwitchAnimations();
  }

  public override void FixedUpdate()
  {
    base.FixedUpdate();

    if (_localAnimatedHumanoids.Count == 0) return;

    if (MechanismSwitch.m_forceRunAnimateOnFixedUpdate)
    {
      for (var index = 0; index < _localAnimatedHumanoids.Count; index++)
      {
        var humanoid = _localAnimatedHumanoids[index];
        if (humanoid == null)
        {
          _localAnimatedHumanoids.FastRemoveAt(ref index);
          continue;
        }

        UpdateIK(humanoid.m_animator);
      }
    }

    _handDistanceLerp.Update(IsToggleInProgress, Time.fixedDeltaTime);
    lerpedHandDistance = _handDistanceLerp.Value;
  }

  public void OnAnimationsComplete(bool _)
  {
    RemoveAllAnimatorsFromPullSwitchAnimations();
  }

  public void RemoveAllAnimatorsFromPullSwitchAnimations()
  {
    foreach (var humanoid in _localAnimatedHumanoids.ToList())
    {
      if (humanoid == null || humanoid.m_animator == null) continue;
      if (CharacterAnimEvent_Patch.m_animatedHumanoids.TryGetValue(humanoid.m_animator, out _))
      {
        CharacterAnimEvent_Patch.m_animatedHumanoids.Remove(humanoid.m_animator);
      }
    }

    _localAnimatedHumanoids.Clear();
  }

  public void AddPlayerToPullSwitchAnimations(Humanoid humanoid)
  {
    if (humanoid == null || humanoid.m_animator == null) return;
    if (!CharacterAnimEvent_Patch.m_animatedHumanoids.TryGetValue(humanoid.m_animator, out _))
    {
      CharacterAnimEvent_Patch.m_animatedHumanoids.Add(humanoid.m_animator, this);
    }

    if (!_localAnimatedHumanoids.Contains(humanoid))
    {
      _localAnimatedHumanoids.Add(humanoid);
    }
  }

  public void UpdateIK(Animator animator)
  {
    if (animator == null) return;
    switch (MechanismSwitchCore.EvaluateIkMode(IsToggleInProgress, lerpedHandDistance))
    {
      case MechanismIkMode.ClearAndZeroWeight:
        RemoveAllAnimatorsFromPullSwitchAnimations();
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
        break;
      case MechanismIkMode.WeightOnly:
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, lerpedHandDistance);
        break;
      case MechanismIkMode.AttachAndWeight:
        if (attachPoint != null)
        {
          animator.SetIKPosition(AvatarIKGoal.RightHand, attachPoint.position);
        }
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, lerpedHandDistance);
        break;
    }
  }

  public bool Interact(Humanoid character, bool hold, bool alt)
  {
    var handler = ResolveHandler();
    if (handler == null) return false;

    var handled = handler.OnSwitchInteract(character, hold, alt);
    if (EmbeddedMechanismSwitchCore.ShouldAnimatePull(handled, hold))
    {
      ToggleVisualActivationState();
      AddPlayerToPullSwitchAnimations(character);
    }

    return handled;
  }

  public bool UseItem(Humanoid user, ItemDrop.ItemData item)
  {
    var handler = ResolveHandler();
    if (handler == null) return false;
    return handler.OnSwitchUseItem(user, item);
  }

  public string GetHoverText()
  {
    var handler = ResolveHandler();
    return EmbeddedMechanismSwitchCore.ResolveHoverText(handler?.GetSwitchHoverText(), FallbackHoverText);
  }

  public string GetHoverName()
  {
    var handler = ResolveHandler();
    return EmbeddedMechanismSwitchCore.ResolveHoverName(handler?.GetSwitchHoverName(), FallbackHoverName);
  }

  public float GetHoverOffset()
  {
    return 0f;
  }
}

using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Services;

namespace ValheimVehicles.Components;

using System.Collections.Generic;
using UnityEngine;

public class VehicleShipEffects : MonoBehaviour, IMonoUpdater
{
  public Transform m_shadow;

  public float m_offset = 0.01f;

  public float m_minimumWakeVel = 5f;

  public GameObject m_speedWakeRoot;

  public GameObject m_wakeSoundRoot;

  public GameObject m_inWaterSoundRoot;

  public float m_audioFadeDuration = 2f;

  public AudioSource m_sailSound;

  public float m_sailFadeDuration = 1f;

  public GameObject m_splashEffects;

  private ParticleSystem[] m_wakeParticles;

  private float m_sailBaseVol = 1f;

  private readonly List<KeyValuePair<AudioSource, float>> m_wakeSounds = new();

  private readonly List<KeyValuePair<AudioSource, float>> m_inWaterSounds =
    new();

  private WaterVolume m_previousWaterVolume;

  private Rigidbody m_body;

  private VehicleManager _mManager;

  public static List<VehicleShipEffects> Instances { get; } = [];
  public static List<IMonoUpdater> MonoUpdaters = [];

  public static void CloneShipEffectsToInstance(VehicleShipEffects instance,
    ShipEffects shipEffects)
  {
    instance.m_splashEffects = shipEffects.m_splashEffects;
    instance.m_shadow = shipEffects.m_shadow;
    instance.m_minimumWakeVel = shipEffects.m_minimumWakeVel;
    instance.m_speedWakeRoot = shipEffects.m_speedWakeRoot;
    instance.m_inWaterSoundRoot = shipEffects.m_inWaterSoundRoot;
    instance.m_wakeSoundRoot = shipEffects.m_wakeSoundRoot;
    instance.m_audioFadeDuration = shipEffects.m_audioFadeDuration;
    instance.m_sailSound = shipEffects.m_sailSound;
    instance.m_sailFadeDuration = shipEffects.m_sailFadeDuration;
  }

  private void Awake()
  {
    var componentInParent = GetComponentInParent<ZNetView>();
    if ((bool)componentInParent && componentInParent.GetZDO() == null)
    {
      enabled = false;
      return;
    }

    m_body = GetComponentInParent<Rigidbody>();
    _mManager = GetComponentInParent<VehicleManager>();
    if ((bool)m_speedWakeRoot)
      m_wakeParticles =
        m_speedWakeRoot.GetComponentsInChildren<ParticleSystem>();

    if ((bool)m_wakeSoundRoot)
    {
      var componentsInChildren =
        m_wakeSoundRoot.GetComponentsInChildren<AudioSource>();
      foreach (var audioSource in componentsInChildren)
      {
        audioSource.pitch = Random.Range(0.9f, 1.1f);
        m_wakeSounds.Add(
          new KeyValuePair<AudioSource, float>(audioSource,
            audioSource.volume));
      }
    }

    if ((bool)m_inWaterSoundRoot)
    {
      var componentsInChildren =
        m_inWaterSoundRoot.GetComponentsInChildren<AudioSource>();
      foreach (var audioSource2 in componentsInChildren)
      {
        audioSource2.pitch = Random.Range(0.9f, 1.1f);
        m_inWaterSounds.Add(
          new KeyValuePair<AudioSource, float>(audioSource2,
            audioSource2.volume));
      }
    }

    if ((bool)m_sailSound)
    {
      m_sailBaseVol = m_sailSound.volume;
      m_sailSound.pitch = Random.Range(0.9f, 1.1f);
    }
  }

  private void OnEnable()
  {
    MonoUpdaters.Add(this);
    Instances.Add(this);
  }

  private void OnDisable()
  {
    MonoUpdaters.Remove(this);
    Instances.Remove(this);
  }

  public void CustomFixedUpdate(float deltaTime)
  {
    // throw new System.NotImplementedException();
  }

  public void CustomUpdate(float deltaTime, float time)
  {
    // throw new System.NotImplementedException();
  }

  public void CustomLateUpdate(float deltaTime)
  {
    if (_mManager == null || !_mManager.IsInitialized) return;

    var movement = _mManager.MovementController;
    var onboard = _mManager.OnboardController;
    var input = new ShipEffectsInput
    {
      IsInitialized = _mManager.IsInitialized,
      IsUnderWater = Floating.IsUnderWater(transform.position, ref m_previousWaterVolume),
      BodyVelocity = m_body != null ? m_body.linearVelocity : Vector3.zero,
      MinimumWakeVelocity = m_minimumWakeVel,
      HasMovementController = movement != null,
      IsSubmerged = movement != null && movement.IsSubmerged(),
      IsFlying = movement != null && movement.IsFlying(),
      AverageWaterHeight = movement != null ? movement.ShipFloatationObj.AverageWaterHeight : 0f,
      IsSailUp = movement != null && movement.IsSailUp(),
      SailBaseVolume = m_sailBaseVol,
      HasPlayersOnboard = onboard != null && onboard.HasPlayersOnboard
    };

    var state = VehicleShipEffectsCore.EvaluateFrame(input);
    if (!state.ShouldUpdate) return;

    if (m_shadow != null)
    {
      m_shadow.gameObject.SetActive(state.ShadowActive);
    }

    FadeSounds(m_inWaterSounds, state.InWaterSoundsEnabled, deltaTime);

    if (!input.IsUnderWater)
    {
      SetWake(false, deltaTime);
      return;
    }

    if (m_speedWakeRoot != null)
    {
      if (state.ShouldUpdateWakePositionY)
      {
        var speedWakePos = m_speedWakeRoot.transform.position;
        speedWakePos.y = state.WakePositionY;
        m_speedWakeRoot.transform.position = speedWakePos;
      }

      m_speedWakeRoot.SetActive(state.SpeedWakeRootActive);
    }

    if (state.SpeedWakeRootActive)
    {
      SetWake(state.WakeEnabled, deltaTime);
    }

    if (m_sailSound != null && movement != null)
    {
      FadeSound(m_sailSound, state.SailTargetVolume, m_sailFadeDuration, deltaTime);
    }

    if (m_splashEffects != null && movement != null)
    {
      m_splashEffects.SetActive(state.SplashEffectsActive);
    }
  }

  private void SetWake(bool enabled, float dt)
  {
    var wakeParticles = m_wakeParticles;
    for (var i = 0; i < wakeParticles.Length; i++)
    {
      var emission = wakeParticles[i].emission;
      emission.enabled = enabled;
    }

    FadeSounds(m_wakeSounds, enabled, dt);
  }

  private void FadeSounds(List<KeyValuePair<AudioSource, float>> sources,
    bool enabled, float dt)
  {
    foreach (var source in sources)
      if (enabled)
        FadeSound(source.Key, source.Value, m_audioFadeDuration, dt);
      else
        FadeSound(source.Key, 0f, m_audioFadeDuration, dt);
  }

  private static void FadeSound(AudioSource source, float target,
    float fadeDuration, float dt)
  {
    var result = VehicleShipEffectsCore.StepAudioFade(
      source.volume,
      source.isPlaying,
      target,
      fadeDuration,
      dt);

    if (result.ShouldPlay)
    {
      source.Play();
    }

    source.volume = result.Volume;

    if (result.ShouldStop)
    {
      source.Stop();
    }
  }
}
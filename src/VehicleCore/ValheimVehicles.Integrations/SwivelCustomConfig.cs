// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

#region

using UnityEngine;
using ValheimVehicles.Helpers;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.SharedScripts.UI;
using ValheimVehicles.Serialization;
using Zolantris.ModUtils;

#endregion

namespace ValheimVehicles.SharedScripts
{
  public partial class SwivelCustomConfig : ISerializableConfig<SwivelCustomConfig, ISwivelConfig>, ISwivelConfig
  {
    public const string Key_Mode = "swivel_mode";
    public const string Key_LerpSpeed = "swivel_lerpSpeed";
    public const string Key_TrackMin = "swivel_trackMin";
    public const string Key_TrackMax = "swivel_trackMax";
    public const string Key_HingeAxes = "swivel_hingeAxes";
    public const string Key_MaxX = "swivel_maxX";
    public const string Key_MaxY = "swivel_maxY";
    public const string Key_MaxZ = "swivel_maxZ";
    public const string Key_MotionState = "swivel_motionState";
    public const string Key_OffsetX = "swivel_offsetX";
    public const string Key_OffsetY = "swivel_offsetY";
    public const string Key_OffsetZ = "swivel_offsetZ";
    public const string Key_StartPosition = "ValheimVehicles_Swivel_StartPosition";
    public const string Key_StartEuler = "ValheimVehicles_Swivel_StartEuler";
    public const string Key_ActivationTrigger = "ValheimVehicles_Swivel_ActivationTrigger";
    public const string Key_StationDockedState = "ValheimVehicles_Swivel_StationDockedState";
    public const string Key_LoopMode = "ValheimVehicles_Swivel_LoopMode";
    public const string Key_MaxLoops = "ValheimVehicles_Swivel_MaxLoops";
    public const string Key_LoopDelayMode = "ValheimVehicles_Swivel_LoopDelayMode";
    public const string Key_LoopDelaySeconds = "ValheimVehicles_Swivel_LoopDelaySeconds";
    public const string Key_SwivelName = "ValheimVehicles_Swivel_Name";

    public int GetStableHashCode()
    {
      unchecked
      {
        var hash = 17;
        hash = hash * 31 + Mode.GetHashCode();
        hash = hash * 31 + InterpolationSpeed.GetHashCode();
        hash = hash * 31 + MinTrackingRange.GetHashCode();
        hash = hash * 31 + MaxTrackingRange.GetHashCode();
        hash = hash * 31 + HingeAxes.GetHashCode();
        hash = hash * 31 + MaxEuler.x.GetHashCode();
        hash = hash * 31 + MaxEuler.y.GetHashCode();
        hash = hash * 31 + MaxEuler.z.GetHashCode();
        hash = hash * 31 + MovementOffset.x.GetHashCode();
        hash = hash * 31 + MovementOffset.y.GetHashCode();
        hash = hash * 31 + MovementOffset.z.GetHashCode();
        hash = hash * 31 + StartPosition.x.GetHashCode();
        hash = hash * 31 + StartPosition.y.GetHashCode();
        hash = hash * 31 + StartPosition.z.GetHashCode();
        hash = hash * 31 + StartEuler.x.GetHashCode();
        hash = hash * 31 + StartEuler.y.GetHashCode();
        hash = hash * 31 + StartEuler.z.GetHashCode();
        hash = hash * 31 + MotionState.GetHashCode();
        hash = hash * 31 + ActivationTrigger.GetHashCode();
        hash = hash * 31 + StationDockedState.GetHashCode();
        hash = hash * 31 + LoopMode.GetHashCode();
        hash = hash * 31 + MaxLoops.GetHashCode();
        hash = hash * 31 + LoopDelayMode.GetHashCode();
        hash = hash * 31 + LoopDelaySeconds.GetHashCode();
        hash = hash * 31 + SwivelName.GetHashCode();
        return hash;
      }
    }

    public void Serialize(ZPackage pkg)
    {
      pkg.Write((int)Mode);
      pkg.Write(SwivelInterpolationCore.Normalize(InterpolationSpeed));
      pkg.Write(MinTrackingRange);
      pkg.Write(MaxTrackingRange);
      pkg.Write((int)HingeAxes);
      pkg.Write(SwivelPoseCore.SanitizeVector(MaxEuler));
      pkg.Write(SwivelPoseCore.SanitizeVector(MovementOffset));
      pkg.Write((int)MotionState);
      pkg.Write(SwivelPoseCore.SanitizeVector(StartPosition));
      pkg.Write(SwivelPoseCore.SanitizeVector(StartEuler));
      pkg.Write((int)SwivelStationTriggerCore.NormalizeTrigger(ActivationTrigger));
      pkg.Write((int)SwivelStationTriggerCore.NormalizeDockedState(StationDockedState));
      pkg.Write((int)SwivelLoopCore.NormalizeLoopMode(LoopMode));
      pkg.Write(SwivelLoopCore.NormalizeMaxLoops(MaxLoops));
      pkg.Write((int)SwivelLoopCore.NormalizeDelayMode(LoopDelayMode));
      pkg.Write(SwivelLoopCore.NormalizeDelaySeconds(LoopDelaySeconds));
      pkg.Write(SwivelName);
    }

    public SwivelCustomConfig Deserialize(ZPackage pkg)
    {
      pkg.SetPos(0); // Always reset read pointer otherwise we start at end and fail.

      var config = new SwivelCustomConfig
      {
        Mode = (SwivelMode)pkg.ReadInt(),
        InterpolationSpeed = SwivelInterpolationCore.Normalize(pkg.ReadSingle()),
        MinTrackingRange = pkg.ReadSingle(),
        MaxTrackingRange = pkg.ReadSingle(),
        HingeAxes = (HingeAxis)pkg.ReadInt(),
        MaxEuler = SwivelPoseCore.SanitizeVector(pkg.ReadVector3()),
        MovementOffset = SwivelPoseCore.SanitizeVector(pkg.ReadVector3()),
        MotionState = (MotionState)pkg.ReadInt()
      };

      if (pkg.GetPos() < pkg.Size())
      {
        config.StartPosition = SwivelPoseCore.SanitizeVector(pkg.ReadVector3());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.StartEuler = SwivelPoseCore.SanitizeVector(pkg.ReadVector3());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.ActivationTrigger = SwivelStationTriggerCore.NormalizeTrigger((SwivelActivationTrigger)pkg.ReadInt());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.StationDockedState = SwivelStationTriggerCore.NormalizeDockedState((SwivelStationDockedState)pkg.ReadInt());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.LoopMode = SwivelLoopCore.NormalizeLoopMode((SwivelLoopMode)pkg.ReadInt());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.MaxLoops = SwivelLoopCore.NormalizeMaxLoops(pkg.ReadInt());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.LoopDelayMode = SwivelLoopCore.NormalizeDelayMode((SwivelLoopDelayMode)pkg.ReadInt());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(pkg.ReadSingle());
      }
      if (pkg.GetPos() < pkg.Size())
      {
        config.SwivelName = SwivelPoseCore.NormalizeSwivelName(pkg.ReadString());
      }

      return config;
    }

    public Vector3 CreateVector3(float x, float y, float z)
    {
      return new Vector3(x, y, z);
    }

    public void LoadByKey(ZDO zdo, ISwivelConfig config, string key)
    {
      switch (key)
      {
        case Key_Mode:
          config.Mode = (SwivelMode)zdo.GetInt(Key_Mode, (int)config.Mode);
          break;
        case Key_LerpSpeed:
          config.InterpolationSpeed = SwivelInterpolationCore.Normalize(
            zdo.GetFloat(Key_LerpSpeed, config.InterpolationSpeed));
          break;
        case Key_TrackMin:
          config.MinTrackingRange = zdo.GetFloat(Key_TrackMin, config.MinTrackingRange);
          break;
        case Key_TrackMax:
          config.MaxTrackingRange = zdo.GetFloat(Key_TrackMax, config.MaxTrackingRange);
          break;
        case Key_HingeAxes:
          config.HingeAxes = (HingeAxis)zdo.GetInt(Key_HingeAxes, (int)config.HingeAxes);
          break;
        case Key_MaxX:
          config.MaxEuler = CreateVector3(zdo.GetFloat(Key_MaxX, config.MaxEuler.x), config.MaxEuler.y, config.MaxEuler.z);
          break;
        case Key_MaxY:
          config.MaxEuler = CreateVector3(config.MaxEuler.x, zdo.GetFloat(Key_MaxY, config.MaxEuler.y), config.MaxEuler.z);
          break;
        case Key_MaxZ:
          config.MaxEuler = CreateVector3(config.MaxEuler.x, config.MaxEuler.y, zdo.GetFloat(Key_MaxZ, config.MaxEuler.z));
          break;
        case Key_OffsetX:
          config.MovementOffset = CreateVector3(zdo.GetFloat(Key_OffsetX, config.MovementOffset.x), config.MovementOffset.y, config.MovementOffset.z);
          break;
        case Key_OffsetY:
          config.MovementOffset = CreateVector3(config.MovementOffset.x, zdo.GetFloat(Key_OffsetY, config.MovementOffset.y), config.MovementOffset.z);
          break;
        case Key_OffsetZ:
          config.MovementOffset = CreateVector3(config.MovementOffset.x, config.MovementOffset.y, zdo.GetFloat(Key_OffsetZ, config.MovementOffset.z));
          break;
        case Key_StartPosition:
          config.StartPosition = SwivelPoseCore.SanitizeVector(zdo.GetVec3(Key_StartPosition, config.StartPosition));
          break;
        case Key_StartEuler:
          config.StartEuler = SwivelPoseCore.SanitizeVector(zdo.GetVec3(Key_StartEuler, config.StartEuler));
          break;
        case Key_MotionState:
          config.MotionState = (MotionState)zdo.GetInt(Key_MotionState, (int)config.MotionState);
          break;
        case Key_ActivationTrigger:
          config.ActivationTrigger = SwivelStationTriggerCore.NormalizeTrigger(
            (SwivelActivationTrigger)zdo.GetInt(Key_ActivationTrigger, (int)config.ActivationTrigger));
          break;
        case Key_StationDockedState:
          config.StationDockedState = SwivelStationTriggerCore.NormalizeDockedState(
            (SwivelStationDockedState)zdo.GetInt(Key_StationDockedState, (int)config.StationDockedState));
          break;
        case Key_LoopMode:
          config.LoopMode = SwivelLoopCore.NormalizeLoopMode(
            (SwivelLoopMode)zdo.GetInt(Key_LoopMode, (int)config.LoopMode));
          break;
        case Key_MaxLoops:
          config.MaxLoops = SwivelLoopCore.NormalizeMaxLoops(
            zdo.GetInt(Key_MaxLoops, config.MaxLoops));
          break;
        case Key_LoopDelayMode:
          config.LoopDelayMode = SwivelLoopCore.NormalizeDelayMode(
            (SwivelLoopDelayMode)zdo.GetInt(Key_LoopDelayMode, (int)config.LoopDelayMode));
          break;
        case Key_LoopDelaySeconds:
          config.LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(
            zdo.GetFloat(Key_LoopDelaySeconds, config.LoopDelaySeconds));
          break;
        case Key_SwivelName:
          config.SwivelName = SwivelPoseCore.NormalizeSwivelName(
            zdo.GetString(Key_SwivelName, config.SwivelName));
          break;
        default:
          LoggerProvider.LogDebug($"SwivelConfig: Unknown key: {key}");
          break;
      }
    }

    public void Save(ZDO zdo, SwivelCustomConfig config, string[]? filterKeys)
    {
      if (filterKeys == null || filterKeys.Length == 0)
      {
        SaveAll(zdo, config);
        return;
      }

      foreach (var filterKey in filterKeys)
      {
        SaveByKey(zdo, config, filterKey);
      }
    }

    public void SaveAll(ZDO zdo, SwivelCustomConfig config)
    {
      zdo.Set(Key_Mode, (int)config.Mode);
      zdo.Set(Key_LerpSpeed, SwivelInterpolationCore.Normalize(config.InterpolationSpeed));
      zdo.Set(Key_TrackMin, config.MinTrackingRange);
      zdo.Set(Key_TrackMax, config.MaxTrackingRange);
      zdo.Set(Key_HingeAxes, (int)config.HingeAxes);
      zdo.Set(Key_MaxX, config.MaxEuler.x);
      zdo.Set(Key_MaxY, config.MaxEuler.y);
      zdo.Set(Key_MaxZ, config.MaxEuler.z);
      zdo.Set(Key_OffsetX, config.MovementOffset.x);
      zdo.Set(Key_OffsetY, config.MovementOffset.y);
      zdo.Set(Key_OffsetZ, config.MovementOffset.z);
      zdo.Set(Key_StartPosition, SwivelPoseCore.SanitizeVector(config.StartPosition));
      zdo.Set(Key_StartEuler, SwivelPoseCore.SanitizeVector(config.StartEuler));
      zdo.Set(Key_MotionState, (int)config.MotionState);
      zdo.Set(Key_ActivationTrigger, (int)SwivelStationTriggerCore.NormalizeTrigger(config.ActivationTrigger));
      zdo.Set(Key_StationDockedState, (int)SwivelStationTriggerCore.NormalizeDockedState(config.StationDockedState));
      zdo.Set(Key_LoopMode, (int)SwivelLoopCore.NormalizeLoopMode(config.LoopMode));
      zdo.Set(Key_MaxLoops, SwivelLoopCore.NormalizeMaxLoops(config.MaxLoops));
      zdo.Set(Key_LoopDelayMode, (int)SwivelLoopCore.NormalizeDelayMode(config.LoopDelayMode));
      zdo.Set(Key_LoopDelaySeconds, SwivelLoopCore.NormalizeDelaySeconds(config.LoopDelaySeconds));
      zdo.Set(Key_SwivelName, SwivelPoseCore.NormalizeSwivelName(config.SwivelName));
    }

    public void SaveByKey(ZDO zdo, ISwivelConfig config, string key)
    {
      switch (key)
      {
        case Key_Mode:
          zdo.Set(Key_Mode, (int)config.Mode);
          break;
        case Key_LerpSpeed:
          zdo.Set(Key_LerpSpeed, SwivelInterpolationCore.Normalize(config.InterpolationSpeed));
          break;
        case Key_TrackMin:
          zdo.Set(Key_TrackMin, config.MinTrackingRange);
          break;
        case Key_TrackMax:
          zdo.Set(Key_TrackMax, config.MaxTrackingRange);
          break;
        case Key_HingeAxes:
          zdo.Set(Key_HingeAxes, (int)config.HingeAxes);
          break;
        case Key_MaxX:
          zdo.Set(Key_MaxX, config.MaxEuler.x);
          break;
        case Key_MaxY:
          zdo.Set(Key_MaxY, config.MaxEuler.y);
          break;
        case Key_MaxZ:
          zdo.Set(Key_MaxZ, config.MaxEuler.z);
          break;
        case Key_OffsetX:
          zdo.Set(Key_OffsetX, config.MovementOffset.x);
          break;
        case Key_OffsetY:
          zdo.Set(Key_OffsetY, config.MovementOffset.y);
          break;
        case Key_OffsetZ:
          zdo.Set(Key_OffsetZ, config.MovementOffset.z);
          break;
        case Key_StartPosition:
          zdo.Set(Key_StartPosition, SwivelPoseCore.SanitizeVector(config.StartPosition));
          break;
        case Key_StartEuler:
          zdo.Set(Key_StartEuler, SwivelPoseCore.SanitizeVector(config.StartEuler));
          break;
        case Key_MotionState:
          zdo.Set(Key_MotionState, (int)config.MotionState);
          break;
        case Key_ActivationTrigger:
          zdo.Set(Key_ActivationTrigger, (int)SwivelStationTriggerCore.NormalizeTrigger(config.ActivationTrigger));
          break;
        case Key_StationDockedState:
          zdo.Set(Key_StationDockedState, (int)SwivelStationTriggerCore.NormalizeDockedState(config.StationDockedState));
          break;
        case Key_LoopMode:
          zdo.Set(Key_LoopMode, (int)SwivelLoopCore.NormalizeLoopMode(config.LoopMode));
          break;
        case Key_MaxLoops:
          zdo.Set(Key_MaxLoops, SwivelLoopCore.NormalizeMaxLoops(config.MaxLoops));
          break;
        case Key_LoopDelayMode:
          zdo.Set(Key_LoopDelayMode, (int)SwivelLoopCore.NormalizeDelayMode(config.LoopDelayMode));
          break;
        case Key_LoopDelaySeconds:
          zdo.Set(Key_LoopDelaySeconds, SwivelLoopCore.NormalizeDelaySeconds(config.LoopDelaySeconds));
          break;
        case Key_SwivelName:
          zdo.Set(Key_SwivelName, SwivelPoseCore.NormalizeSwivelName(config.SwivelName));
          break;
        default:
          LoggerProvider.LogDebug($"SwivelConfig: Unknown key: {key}");
          break;
      }
    }

    public SwivelCustomConfig LoadAll(ZDO zdo, ISwivelConfig configFromComponent)
    {
      var newConfig = new SwivelCustomConfig
      {
        Mode = (SwivelMode)zdo.GetInt(Key_Mode, (int)configFromComponent.Mode),
        InterpolationSpeed = SwivelInterpolationCore.Normalize(
          zdo.GetFloat(Key_LerpSpeed, SwivelInterpolationCore.Normalize(configFromComponent.InterpolationSpeed))),
        MinTrackingRange = zdo.GetFloat(Key_TrackMin, configFromComponent.MinTrackingRange),
        MaxTrackingRange = zdo.GetFloat(Key_TrackMax, configFromComponent.MaxTrackingRange),
        HingeAxes = (HingeAxis)zdo.GetInt(Key_HingeAxes, (int)configFromComponent.HingeAxes),
        MaxEuler = new Vector3(
          zdo.GetFloat(Key_MaxX, configFromComponent.MaxEuler.x),
          zdo.GetFloat(Key_MaxY, configFromComponent.MaxEuler.y),
          zdo.GetFloat(Key_MaxZ, configFromComponent.MaxEuler.z)
        ),
        MovementOffset = new Vector3(
          zdo.GetFloat(Key_OffsetX, configFromComponent.MovementOffset.x),
          zdo.GetFloat(Key_OffsetY, configFromComponent.MovementOffset.y),
          zdo.GetFloat(Key_OffsetZ, configFromComponent.MovementOffset.z)
        ),
        StartPosition = SwivelPoseCore.SanitizeVector(
          zdo.GetVec3(Key_StartPosition, configFromComponent.StartPosition)),
        StartEuler = SwivelPoseCore.SanitizeVector(
          zdo.GetVec3(Key_StartEuler, configFromComponent.StartEuler)),
        MotionState = (MotionState)zdo.GetInt(Key_MotionState, (int)configFromComponent.MotionState),
        ActivationTrigger = SwivelStationTriggerCore.NormalizeTrigger(
          (SwivelActivationTrigger)zdo.GetInt(Key_ActivationTrigger, (int)configFromComponent.ActivationTrigger)),
        StationDockedState = SwivelStationTriggerCore.NormalizeDockedState(
          (SwivelStationDockedState)zdo.GetInt(Key_StationDockedState, (int)configFromComponent.StationDockedState)),
        LoopMode = SwivelLoopCore.NormalizeLoopMode(
          (SwivelLoopMode)zdo.GetInt(Key_LoopMode, (int)configFromComponent.LoopMode)),
        MaxLoops = SwivelLoopCore.NormalizeMaxLoops(
          zdo.GetInt(Key_MaxLoops, configFromComponent.MaxLoops)),
        LoopDelayMode = SwivelLoopCore.NormalizeDelayMode(
          (SwivelLoopDelayMode)zdo.GetInt(Key_LoopDelayMode, (int)configFromComponent.LoopDelayMode)),
        LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(
          zdo.GetFloat(Key_LoopDelaySeconds, configFromComponent.LoopDelaySeconds)),
        SwivelName = SwivelPoseCore.NormalizeSwivelName(
          zdo.GetString(Key_SwivelName, configFromComponent.SwivelName))
      };
      return newConfig;
    }

    public SwivelCustomConfig Load(ZDO zdo, ISwivelConfig configFromComponent, string[]? filterKeys = null)
    {
      if (filterKeys == null || filterKeys.Length == 0)
      {
        return LoadAll(zdo, configFromComponent);
      }
      return LoadByKeys(zdo, configFromComponent, filterKeys);
    }

    public SwivelCustomConfig LoadByKeys(ZDO zdo, ISwivelConfig configFromComponent, string[] filterKeys)
    {
      var swivelConfig = new SwivelCustomConfig();
      swivelConfig.ApplyFrom(configFromComponent);

      foreach (var key in filterKeys)
      {
        LoadByKey(zdo, swivelConfig, key);
      }

      return swivelConfig;
    }

    /// <summary>
    /// Serializes fields we allow for persistence when saving.
    /// </summary>
    /// <returns></returns>
    public StoredSwivelCustomConfig SerializeToJson()
    {
      var maxEuler = SwivelPoseCore.SanitizeVector(MaxEuler);
      var offset = SwivelPoseCore.SanitizeVector(MovementOffset);
      var startPos = SwivelPoseCore.SanitizeVector(StartPosition);
      var startEuler = SwivelPoseCore.SanitizeVector(StartEuler);

      var data = new StoredSwivelCustomConfig
      {
        SwivelName = SwivelName,
        Mode = Mode,
        InterpolationSpeed = SwivelInterpolationCore.Normalize(InterpolationSpeed),
        HingeAxes = HingeAxes,
        MaxEuler = new SerializableVector3(maxEuler.x, maxEuler.y, maxEuler.z),
        MovementOffset = new SerializableVector3(offset.x, offset.y, offset.z),
        StartPosition = new SerializableVector3(startPos.x, startPos.y, startPos.z),
        StartEuler = new SerializableVector3(startEuler.x, startEuler.y, startEuler.z),
        ActivationTrigger = SwivelStationTriggerCore.NormalizeTrigger(ActivationTrigger),
        StationDockedState = SwivelStationTriggerCore.NormalizeDockedState(StationDockedState),
        LoopMode = SwivelLoopCore.NormalizeLoopMode(LoopMode),
        MaxLoops = SwivelLoopCore.NormalizeMaxLoops(MaxLoops),
        LoopDelayMode = SwivelLoopCore.NormalizeDelayMode(LoopDelayMode),
        LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(LoopDelaySeconds)
      };

      return data;
    }

    /// <summary>
    /// Deserializes and reads into the Config. Always call SaveAll and Load after deserialization so subscriptions are updated.
    /// </summary>
    /// <param name="data"></param>
    public void DeserializeFromJson(StoredSwivelCustomConfig data)
    {
      SwivelName = SwivelPoseCore.NormalizeSwivelName(data.SwivelName);
      Mode = data.Mode;
      InterpolationSpeed = SwivelInterpolationCore.Normalize(data.InterpolationSpeed);
      HingeAxes = data.HingeAxes;
      MaxEuler = SwivelPoseCore.SanitizeVector(data.MaxEuler.ToVector3());
      MovementOffset = SwivelPoseCore.SanitizeVector(data.MovementOffset.ToVector3());
      StartPosition = SwivelPoseCore.SanitizeVector(data.StartPosition.ToVector3());
      StartEuler = SwivelPoseCore.SanitizeVector(data.StartEuler.ToVector3());
      ActivationTrigger = SwivelStationTriggerCore.NormalizeTrigger(data.ActivationTrigger);
      StationDockedState = SwivelStationTriggerCore.NormalizeDockedState(data.StationDockedState);
      LoopMode = SwivelLoopCore.NormalizeLoopMode(data.LoopMode);
      MaxLoops = SwivelLoopCore.NormalizeMaxLoops(data.MaxLoops);
      LoopDelayMode = SwivelLoopCore.NormalizeDelayMode(data.LoopDelayMode);
      LoopDelaySeconds = SwivelLoopCore.NormalizeDelaySeconds(data.LoopDelaySeconds);
    }
  }
}

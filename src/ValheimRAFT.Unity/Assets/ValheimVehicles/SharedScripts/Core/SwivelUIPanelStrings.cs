// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Diagnostics.CodeAnalysis;

namespace ValheimVehicles.SharedScripts.UI
{
  [Serializable]
  [SuppressMessage("ReSharper", "ConvertToConstant.Global")]
  public static class SwivelUIPanelStrings
  {
    public static string Saved => ModTranslations.Swivel_Saved ?? "Saved";
    public static string Save => ModTranslations.Swivel_Save ?? "Save";
    public static string SwivelConfig => ModTranslations.Swivel_Config ?? "Swivel Config";
    public static string SwivelMode => ModTranslations.Swivel_Mode ?? "Swivel Mode";
    public static string MotionState => ModTranslations.Swivel_MotionState ?? "Motion State";
    public static string InterpolationSpeed => ModTranslations.Swivel_InterpolationSpeed ?? "Interpolation Speed";

    public static string RotationSettings => ModTranslations.Swivel_RotationSettings ?? "Rotation Settings";
    public static string HingeAxes => ModTranslations.Swivel_HingeAxes ?? "Hinge Axes";
    public static string MaxXAngle => ModTranslations.Swivel_MaxXAngle ?? "Max X Angle";
    public static string MaxYAngle => ModTranslations.Swivel_MaxYAngle ?? "Max Y Angle";
    public static string MaxZAngle => ModTranslations.Swivel_MaxZAngle ?? "Max Z Angle";

    public static string MovementSettings => ModTranslations.Swivel_MovementSettings ?? "Movement Settings";
    public static string TargetXOffset => ModTranslations.Swivel_TargetXOffset ?? "Target X Offset";
    public static string TargetYOffset => ModTranslations.Swivel_TargetYOffset ?? "Target Y Offset";
    public static string TargetZOffset => ModTranslations.Swivel_TargetZOffset ?? "Target Z Offset";
    public static string StartXPosition => ModTranslations.Swivel_StartXPosition ?? "Start X Position";
    public static string StartYPosition => ModTranslations.Swivel_StartYPosition ?? "Start Y Position";
    public static string StartZPosition => ModTranslations.Swivel_StartZPosition ?? "Start Z Position";
    public static string StartXRotation => ModTranslations.Swivel_StartXRotation ?? "Start X Rotation";
    public static string StartYRotation => ModTranslations.Swivel_StartYRotation ?? "Start Y Rotation";
    public static string StartZRotation => ModTranslations.Swivel_StartZRotation ?? "Start Z Rotation";
    public static string ActivationTrigger => ModTranslations.Swivel_ActivationTrigger ?? "Activation Trigger";
    public static string TriggerManual => ModTranslations.Swivel_TriggerManual ?? "Manual";
    public static string TriggerVehicleStation => ModTranslations.Swivel_TriggerVehicleStation ?? "Vehicle Station";
    public static string StationDockCondition => ModTranslations.Swivel_StationDockCondition ?? "Dock Condition";
    public static string StationDockedAtTarget => ModTranslations.Swivel_StationDockedAtTarget ?? "Docked = Target (Exit = Start)";
    public static string StationDockedAtStart => ModTranslations.Swivel_StationDockedAtStart ?? "Docked = Start (Exit = Target)";
    public static string LoopSettings => ModTranslations.Swivel_LoopSettings ?? "Loop Settings";
    public static string LoopModeOff => ModTranslations.Swivel_LoopModeOff ?? "Off";
    public static string LoopModeInfinite => ModTranslations.Swivel_LoopModeInfinite ?? "Infinite";
    public static string LoopModeMaxLoops => ModTranslations.Swivel_LoopModeMaxLoops ?? "Max Loops";
    public static string MaxLoops => ModTranslations.Swivel_MaxLoops ?? "Max Loops";
    public static string LoopDelayMode => ModTranslations.Swivel_LoopDelayMode ?? "Loop Turnaround";
    public static string LoopDelayInstant => ModTranslations.Swivel_LoopDelayInstant ?? "Instant";
    public static string LoopDelayDelayed => ModTranslations.Swivel_LoopDelayDelayed ?? "Delayed";
    public static string LoopDelaySeconds => ModTranslations.Swivel_LoopDelaySeconds ?? "Loop Delay";

    public static string SwivelMode_None => ModTranslations.SwivelMode_None ?? "None";
    public static string SwivelMode_Rotate => ModTranslations.SwivelMode_Rotate ?? "Rotate";
    public static string SwivelMode_Move => ModTranslations.SwivelMode_Move ?? "Move";
    public static string SwivelMode_RotateAndMove => ModTranslations.SwivelMode_RotateAndMove ?? "Rotate & Move";
    public static string SwivelMode_TargetEnemy => ModTranslations.SwivelMode_TargetEnemy ?? "Target Enemy";
    public static string SwivelMode_TargetWind => ModTranslations.SwivelMode_TargetWind ?? "Target Wind";
  }
}

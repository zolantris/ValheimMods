using HarmonyLib;

namespace NUnity;

/// <summary>
/// Extension point for registering additional Harmony patches (e.g. UnityEngine.PhysicsModule,
/// AudioModule, or custom game engine types) against an active <see cref="UnityTestHarness"/>.
/// </summary>
public interface IUnityHarnessModule
{
    /// <summary>
    /// Installs Harmony patches for this module using the supplied Harmony instance and registry.
    /// </summary>
    void Apply(Harmony harmony, UnityObjectRegistry registry);

    /// <summary>
    /// Clears any module-owned per-test state when the harness resets or disposes.
    /// </summary>
    void Reset();
}

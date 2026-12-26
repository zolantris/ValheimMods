using System.Runtime.CompilerServices;

// base.props sets GenerateAssemblyInfo=false, so Krafs.Publicizer's generated
// [assembly: IgnoresAccessChecksTo(...)] items are never emitted. Mono (the game) honors the
// "Unsafe" strategy, but CoreCLR (dotnet test) needs these attributes to access publicized
// private/protected game members such as Character.m_nview and GameCamera.m_playerPos.
[assembly: IgnoresAccessChecksTo("assembly_valheim")]
[assembly: IgnoresAccessChecksTo("ComfyGizmo")]
[assembly: IgnoresAccessChecksTo("PlanBuild")]
[assembly: IgnoresAccessChecksTo("Advize_PlantEasily")]

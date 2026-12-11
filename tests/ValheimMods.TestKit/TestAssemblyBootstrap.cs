using System.Runtime.CompilerServices;
using ValheimMods.TestKit;

internal static class TestAssemblyBootstrap
{
  [ModuleInitializer]
  internal static void Initialize()
  {
    GameLibsAssemblyResolver.Initialize();
  }
}

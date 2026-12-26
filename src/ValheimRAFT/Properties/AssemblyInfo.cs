using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ValheimRAFT;
using ValheimVehicles.SharedScripts;

[assembly: AssemblyTitle(ValheimRaftPlugin.ModName)]
[assembly: AssemblyDescription(ValheimRaftPlugin.ModDescription)]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("Virtualize LLC")]
[assembly: AssemblyProduct(ValheimRaftPlugin.ModName)]
[assembly: AssemblyCopyright(ValheimRaftPlugin.CopyRight)]
[assembly: Guid("6015B165-2627-40A7-8CA1-3E6B6CD7CB49")]
[assembly: AssemblyFileVersion(BuildInfo.FileVersion)]
[assembly: AssemblyVersion(BuildInfo.AssemblyVersion)]
[assembly: InternalsVisibleTo("ValheimRAFT.Tests")]
[assembly: InternalsVisibleTo("ValheimVehicles.Tests")]
[assembly: IgnoresAccessChecksTo("assembly_valheim")]
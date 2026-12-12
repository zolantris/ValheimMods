using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ModSync.Config;
using ModSync.Utils;
namespace ModSync.Programs;

internal static class PdbToMdbConverter
{
  internal static void TryConvertDir(ModSyncConfig.SyncTargetShared syncTarget)
  {
    if (syncTarget.outputPath == null || syncTarget.inputPath == null || syncTarget.canGenerateDebugFiles != true || syncTarget.generatedFilesRegexp == null || syncTarget.generatedFilesRegexp.Count == 0)
    {
      return;
    }

    if (!ModSyncConfig.GenerateDebugTargets.TryAdd(syncTarget.inputPath, true)) return;

    var files = Directory.GetFiles(syncTarget.inputPath, "*.dll", SearchOption.AllDirectories).Select(x => x.Replace($"{syncTarget.inputPath}\\", ""));

    // remove previous mdb files.
    var mdbFiles = Directory.GetFiles(syncTarget.inputPath, "*.mdb", SearchOption.AllDirectories);
    foreach (var mdbFile in mdbFiles)
    {
      File.Delete(mdbFile);
    }

    var regexp = RegexGenerator.GenerateRegexFromList(syncTarget.generatedFilesRegexp.ToList());
    foreach (var file in files)
    {
      if (!regexp.IsMatch(file)) continue;
      Console.WriteLine($"Converting file: <{file}>");
      ConvertPdbToMdb(Environment.CurrentDirectory, syncTarget.inputPath, file);
    }
  }
  public static void ConvertPdbToMdb(string solutionDir, string targetPath, string assemblyName)
  {
    var assemblyWithDlcExtension = assemblyName.EndsWith(".dll") ? assemblyName : $"{assemblyName}.dll";
    var targetDll = Path.Combine(targetPath, assemblyWithDlcExtension);
    var pdb2mdbPath = Path.Combine(solutionDir, "pdb2mdb.exe");

    if (!File.Exists(pdb2mdbPath))
    {
      Logger.Warn($"Warning: pdb2mdb.exe not found at {pdb2mdbPath}, skipping conversion");
      return;
    }

    var targetPdb = Path.ChangeExtension(targetDll, ".pdb");
    if (!File.Exists(targetPdb))
    {
      Logger.Debug($"No PDB found at {targetPdb}, skipping pdb2mdb conversion.");
      return;
    }

    if (IsPortablePdb(targetPdb))
    {
      Logger.Warn($"Warning: Skipping pdb2mdb for {assemblyWithDlcExtension} because {targetPdb} is a Portable PDB (BSJB), which pdb2mdb.exe cannot read.");
      return;
    }

    Logger.Debug($"Converting: targetDll {targetDll} ...");

    try
    {
      // Run pdb2mdb.exe
      var psi = new System.Diagnostics.ProcessStartInfo
      {
        FileName = pdb2mdbPath,
        Arguments = $"\"{targetDll}\"",
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true
      };

      using (var process = System.Diagnostics.Process.Start(psi))
      {
        if (process == null)
        {
          Console.WriteLine("Warning: pdb2mdb.exe process is null. It exited way too early.");
          return;
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();

        if (!string.IsNullOrWhiteSpace(stdout))
        {
          Console.WriteLine(stdout);
        }

        if (process.ExitCode != 0)
        {
          Logger.Warn($"Warning: pdb2mdb.exe exited with code {process.ExitCode} for {assemblyWithDlcExtension}. {stderr.Trim()}");
        }
      }

      // Rename the .dll.mdb to .mdb
      var sourceMdb = Path.Combine(targetPath, $"{assemblyName}.dll.mdb");
      var targetMdb = Path.Combine(targetPath, $"{assemblyName}.mdb");

      if (File.Exists(sourceMdb))
      {
        if (File.Exists(targetMdb))
          File.Delete(targetMdb);

        File.Move(sourceMdb, targetMdb);
        Console.WriteLine($"Renamed {sourceMdb} to {targetMdb}");
      }
    }
    catch (Exception ex)
    {
      Console.WriteLine($"Error during PDB to MDB conversion: {ex.Message}");
    }
  }

  /// <summary>
  /// Portable PDBs begin with the 4-byte metadata signature "BSJB" (0x42 0x53 0x4A 0x42),
  /// whereas legacy Windows PDBs required by pdb2mdb.exe begin with "Microsoft C/C++ MSF 7.00".
  /// </summary>
  private static bool IsPortablePdb(string pdbPath)
  {
    try
    {
      Span<byte> header = stackalloc byte[4];
      using var fs = new FileStream(pdbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
      if (fs.Read(header) < 4) return false;
      return header[0] == (byte)'B' && header[1] == (byte)'S' && header[2] == (byte)'J' && header[3] == (byte)'B';
    }
    catch
    {
      return false;
    }
  }
}
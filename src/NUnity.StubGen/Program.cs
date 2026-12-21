using System;
using System.IO;
using NUnity;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: NUnity.StubGen <inputDll> <outputDll>");
    return 1;
}

var inputPath = Path.GetFullPath(args[0]);
var outputPath = Path.GetFullPath(args[1]);

if (!File.Exists(inputPath))
{
    Console.Error.WriteLine($"Input assembly not found: {inputPath}");
    return 1;
}

var outputDir = Path.GetDirectoryName(outputPath);
if (!string.IsNullOrEmpty(outputDir))
{
    Directory.CreateDirectory(outputDir);
}

var bytes = UnityAssemblyRewriter.StripInternalCalls(inputPath);
File.WriteAllBytes(outputPath, bytes);
return 0;

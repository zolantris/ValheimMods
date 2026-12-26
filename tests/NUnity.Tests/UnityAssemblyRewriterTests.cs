using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;
using NUnity;

namespace NUnity.Tests;

[TestFixture]
public sealed class UnityAssemblyRewriterTests
{
    private readonly List<string> _tempDirs = new();

    [TearDown]
    public void TearDown()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup
                }
            }
        }

        _tempDirs.Clear();
    }

    private string CreateTempAssemblyFile(string assemblyName)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"nunity_rewriter_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        var path = Path.Combine(dir, $"{assemblyName}.dll");
        var bytes = BuildSyntheticAssemblyBytes(assemblyName);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] BuildSyntheticAssemblyBytes(string assemblyName)
    {
        var asmDef = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition(assemblyName, new System.Version(1, 0, 0, 0)),
            assemblyName,
            ModuleKind.Dll);

        var module = asmDef.MainModule;

        // Custom value type struct defined inside the synthetic assembly.
        var customStruct = new TypeDefinition(
            "Synthetic",
            "SampleStruct",
            Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.SequentialLayout |
            Mono.Cecil.TypeAttributes.Sealed | Mono.Cecil.TypeAttributes.BeforeFieldInit,
            module.ImportReference(typeof(ValueType)));
        customStruct.Fields.Add(new FieldDefinition(
            "Value",
            Mono.Cecil.FieldAttributes.Public,
            module.TypeSystem.Int32));
        module.Types.Add(customStruct);

        var nullableGenericDef = module.ImportReference(typeof(Nullable<>));
        var nullableIntType = new GenericInstanceType(nullableGenericDef);
        nullableIntType.GenericArguments.Add(module.TypeSystem.Int32);

        var hostType = new TypeDefinition(
            "Synthetic",
            "NativeHost",
            Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed,
            module.TypeSystem.Object);
        module.Types.Add(hostType);

        // Non-InternalCall managed method must be preserved untouched.
        var managedMethod = new MethodDefinition(
            "ManagedReturn42",
            Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static,
            module.TypeSystem.Int32);
        var il = managedMethod.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4, 42);
        il.Emit(OpCodes.Ret);
        hostType.Methods.Add(managedMethod);

        // InternalCall return-value methods covering every EmitDefaultValue branch.
        AddInternalCall(hostType, "RetVoid", module.TypeSystem.Void);
        AddInternalCall(hostType, "RetBool", module.TypeSystem.Boolean);
        AddInternalCall(hostType, "RetByte", module.TypeSystem.Byte);
        AddInternalCall(hostType, "RetSByte", module.TypeSystem.SByte);
        AddInternalCall(hostType, "RetChar", module.TypeSystem.Char);
        AddInternalCall(hostType, "RetInt16", module.TypeSystem.Int16);
        AddInternalCall(hostType, "RetUInt16", module.TypeSystem.UInt16);
        AddInternalCall(hostType, "RetInt32", module.TypeSystem.Int32);
        AddInternalCall(hostType, "RetUInt32", module.TypeSystem.UInt32);
        AddInternalCall(hostType, "RetInt64", module.TypeSystem.Int64);
        AddInternalCall(hostType, "RetUInt64", module.TypeSystem.UInt64);
        AddInternalCall(hostType, "RetSingle", module.TypeSystem.Single);
        AddInternalCall(hostType, "RetDouble", module.TypeSystem.Double);
        AddInternalCall(hostType, "RetIntPtr", module.TypeSystem.IntPtr);
        AddInternalCall(hostType, "RetUIntPtr", module.TypeSystem.UIntPtr);
        AddInternalCall(hostType, "RetStruct", customStruct);
        AddInternalCall(hostType, "RetGenericStruct", nullableIntType);
        AddInternalCall(hostType, "RetString", module.TypeSystem.String);

        // InternalCall out-parameter method covering every EmitDefaultInitIndirect branch
        // plus a regular non-out parameter.
        var outMethod = AddInternalCall(hostType, "FillOuts", module.TypeSystem.Void);
        outMethod.Parameters.Add(new ParameterDefinition("regularInput", Mono.Cecil.ParameterAttributes.None, module.TypeSystem.Int32));
        AddOutParam(outMethod, "outBool", module.TypeSystem.Boolean);
        AddOutParam(outMethod, "outByte", module.TypeSystem.Byte);
        AddOutParam(outMethod, "outSByte", module.TypeSystem.SByte);
        AddOutParam(outMethod, "outChar", module.TypeSystem.Char);
        AddOutParam(outMethod, "outInt16", module.TypeSystem.Int16);
        AddOutParam(outMethod, "outUInt16", module.TypeSystem.UInt16);
        AddOutParam(outMethod, "outInt32", module.TypeSystem.Int32);
        AddOutParam(outMethod, "outUInt32", module.TypeSystem.UInt32);
        AddOutParam(outMethod, "outInt64", module.TypeSystem.Int64);
        AddOutParam(outMethod, "outUInt64", module.TypeSystem.UInt64);
        AddOutParam(outMethod, "outSingle", module.TypeSystem.Single);
        AddOutParam(outMethod, "outDouble", module.TypeSystem.Double);
        AddOutParam(outMethod, "outIntPtr", module.TypeSystem.IntPtr);
        AddOutParam(outMethod, "outUIntPtr", module.TypeSystem.UIntPtr);
        AddOutParam(outMethod, "outStruct", customStruct);
        AddOutParam(outMethod, "outGenericStruct", nullableIntType);
        AddOutParam(outMethod, "outString", module.TypeSystem.String);

        // Nested type with an InternalCall method to cover StripType recursion.
        var nestedType = new TypeDefinition(
            string.Empty,
            "NestedNative",
            Mono.Cecil.TypeAttributes.NestedPublic | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed,
            module.TypeSystem.Object);
        AddInternalCall(nestedType, "NestedRetInt", module.TypeSystem.Int32);
        hostType.NestedTypes.Add(nestedType);

        using var ms = new MemoryStream();
        asmDef.Write(ms);
        return ms.ToArray();
    }

    private static MethodDefinition AddInternalCall(TypeDefinition owner, string name, TypeReference returnType)
    {
        var method = new MethodDefinition(
            name,
            Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static,
            returnType)
        {
            ImplAttributes = Mono.Cecil.MethodImplAttributes.InternalCall,
            Body = null
        };
        owner.Methods.Add(method);
        return method;
    }

    private static void AddOutParam(MethodDefinition method, string name, TypeReference elementType)
    {
        method.Parameters.Add(new ParameterDefinition(
            name,
            Mono.Cecil.ParameterAttributes.Out,
            new ByReferenceType(elementType)));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void StripInternalCalls_String_EmptyOrWhitespace_ThrowsArgumentException(string? path)
    {
        Assert.Throws<ArgumentException>(() => UnityAssemblyRewriter.StripInternalCalls(path!));
    }

    [Test]
    public void StripInternalCalls_Stream_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => UnityAssemblyRewriter.StripInternalCalls((Stream)null!));
    }

    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("System.Core", false)]
    [TestCase("UnityEngine", true)]
    [TestCase("UnityEngine.CoreModule", true)]
    [TestCase("unityengine.physicsmodule", true)]
    public void IsUnityEngineModule_ClassifiesSimpleNames(string? simpleName, bool expected)
    {
        Assert.That(UnityAssemblyRewriter.IsUnityEngineModule(simpleName), Is.EqualTo(expected));
    }

    [Test]
    public void StripInternalCalls_Stream_RewritesTopLevelNestedOutAndReturnStubs()
    {
        var rawBytes = BuildSyntheticAssemblyBytes($"SyntheticStream_{Guid.NewGuid():N}");
        using var input = new MemoryStream(rawBytes);
        var rewritten = UnityAssemblyRewriter.StripInternalCalls(input);

        using (var checkStream = new MemoryStream(rewritten))
        using (var module = ModuleDefinition.ReadModule(checkStream))
        {
            var host = module.GetType("Synthetic.NativeHost");
            Assert.That(host, Is.Not.Null);
            Assert.That(host.Methods.Any(m => m.IsInternalCall), Is.False);
            Assert.That(host.NestedTypes[0].Methods.Any(m => m.IsInternalCall), Is.False);
        }

        var alc = new AssemblyLoadContext($"RewriterStreamCtx_{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            using var loadStream = new MemoryStream(rewritten);
            var asm = alc.LoadFromStream(loadStream);
            VerifyRewrittenAssemblyBehavior(asm);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Test]
    public void StripInternalCalls_Path_And_LoadStubbed_WorkFromDisk()
    {
        var path1 = CreateTempAssemblyFile($"SyntheticDisk_{Guid.NewGuid():N}");
        var bytes = BuildSyntheticAssemblyBytes($"SyntheticDisk_{Guid.NewGuid():N}");
        File.WriteAllBytes(path1, bytes);

        var stripped = UnityAssemblyRewriter.StripInternalCalls(path1);
        Assert.That(stripped, Is.Not.Empty);

        var path2 = CreateTempAssemblyFile($"SyntheticLoadStubbed_{Guid.NewGuid():N}");
        var alc = new AssemblyLoadContext($"RewriterDiskCtx_{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var asm = UnityAssemblyRewriter.LoadStubbed(path2, alc);
            VerifyRewrittenAssemblyBehavior(asm);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static void VerifyRewrittenAssemblyBehavior(Assembly asm)
    {
        var host = asm.GetType("Synthetic.NativeHost", throwOnError: true)!;
        var sampleStructType = asm.GetType("Synthetic.SampleStruct", throwOnError: true)!;
        var nested = host.GetNestedType("NestedNative", BindingFlags.Public)!;

        Assert.Multiple(() =>
        {
            Assert.That(host.GetMethod("ManagedReturn42")!.Invoke(null, null), Is.EqualTo(42));
            Assert.That(host.GetMethod("RetVoid")!.Invoke(null, null), Is.Null);
            Assert.That(host.GetMethod("RetBool")!.Invoke(null, null), Is.EqualTo(false));
            Assert.That(host.GetMethod("RetByte")!.Invoke(null, null), Is.EqualTo((byte)0));
            Assert.That(host.GetMethod("RetSByte")!.Invoke(null, null), Is.EqualTo((sbyte)0));
            Assert.That(host.GetMethod("RetChar")!.Invoke(null, null), Is.EqualTo('\0'));
            Assert.That(host.GetMethod("RetInt16")!.Invoke(null, null), Is.EqualTo((short)0));
            Assert.That(host.GetMethod("RetUInt16")!.Invoke(null, null), Is.EqualTo((ushort)0));
            Assert.That(host.GetMethod("RetInt32")!.Invoke(null, null), Is.EqualTo(0));
            Assert.That(host.GetMethod("RetUInt32")!.Invoke(null, null), Is.EqualTo(0u));
            Assert.That(host.GetMethod("RetInt64")!.Invoke(null, null), Is.EqualTo(0L));
            Assert.That(host.GetMethod("RetUInt64")!.Invoke(null, null), Is.EqualTo(0UL));
            Assert.That(host.GetMethod("RetSingle")!.Invoke(null, null), Is.EqualTo(0f));
            Assert.That(host.GetMethod("RetDouble")!.Invoke(null, null), Is.EqualTo(0d));
            Assert.That(host.GetMethod("RetIntPtr")!.Invoke(null, null), Is.EqualTo(IntPtr.Zero));
            Assert.That(host.GetMethod("RetUIntPtr")!.Invoke(null, null), Is.EqualTo(UIntPtr.Zero));
            var structRet = host.GetMethod("RetStruct")!.Invoke(null, null);
            Assert.That(structRet, Is.Not.Null);
            Assert.That(sampleStructType.GetField("Value")!.GetValue(structRet), Is.EqualTo(0));
            Assert.That(host.GetMethod("RetGenericStruct")!.Invoke(null, null), Is.Null);
            Assert.That(host.GetMethod("RetString")!.Invoke(null, null), Is.Null);
            Assert.That(nested.GetMethod("NestedRetInt")!.Invoke(null, null), Is.EqualTo(0));
        });

        var args = new object?[]
        {
            99,
            true,
            (byte)7,
            (sbyte)-7,
            'Z',
            (short)12,
            (ushort)34,
            123,
            456u,
            789L,
            999UL,
            3.5f,
            6.5d,
            new IntPtr(42),
            new UIntPtr(42),
            Activator.CreateInstance(sampleStructType),
            (int?)55,
            "non-empty"
        };
        sampleStructType.GetField("Value")!.SetValue(args[15], 77);

        host.GetMethod("FillOuts")!.Invoke(null, args);

        Assert.Multiple(() =>
        {
            Assert.That(args[0], Is.EqualTo(99));
            Assert.That(args[1], Is.EqualTo(false));
            Assert.That(args[2], Is.EqualTo((byte)0));
            Assert.That(args[3], Is.EqualTo((sbyte)0));
            Assert.That(args[4], Is.EqualTo('\0'));
            Assert.That(args[5], Is.EqualTo((short)0));
            Assert.That(args[6], Is.EqualTo((ushort)0));
            Assert.That(args[7], Is.EqualTo(0));
            Assert.That(args[8], Is.EqualTo(0u));
            Assert.That(args[9], Is.EqualTo(0L));
            Assert.That(args[10], Is.EqualTo(0UL));
            Assert.That(args[11], Is.EqualTo(0f));
            Assert.That(args[12], Is.EqualTo(0d));
            Assert.That(args[13], Is.EqualTo(IntPtr.Zero));
            Assert.That(args[14], Is.EqualTo(UIntPtr.Zero));
            Assert.That(sampleStructType.GetField("Value")!.GetValue(args[15]), Is.EqualTo(0));
            Assert.That(args[16], Is.Null);
            Assert.That(args[17], Is.Null);
        });
    }
}

using System;
using System.IO;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

#if NET5_0_OR_GREATER
using System.Runtime.Loader;
#endif

namespace NUnity;

/// <summary>
/// Rewrites UnityEngine assemblies in memory via Mono.Cecil to replace native
/// <c>MethodImplAttributes.InternalCall</c> methods with harmless managed stubs.
/// This allows CoreCLR (.NET 5+/8+) and Harmony to load and detour UnityEngine classes
/// headlessly without triggering <c>SecurityException: ECall methods must be packaged into a system module</c>
/// and without redistributing proprietary Unity binaries.
/// </summary>
public static class UnityAssemblyRewriter
{
    /// <summary>
    /// Rewrites all <c>InternalCall</c> methods in the specified assembly file into managed stubs
    /// and returns the resulting PE bytes.
    /// </summary>
    public static byte[] StripInternalCalls(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            throw new ArgumentException("Assembly path cannot be empty.", nameof(assemblyPath));
        }

        var fullPath = Path.GetFullPath(assemblyPath);
        using var stream = File.OpenRead(fullPath);
        return StripInternalCallsCore(stream, Path.GetDirectoryName(fullPath));
    }

    /// <summary>
    /// Rewrites all <c>InternalCall</c> methods in the supplied assembly stream into managed stubs
    /// and returns the resulting PE bytes.
    /// </summary>
    public static byte[] StripInternalCalls(Stream assemblyStream)
        => StripInternalCallsCore(assemblyStream, searchDirectory: null);

    private static byte[] StripInternalCallsCore(Stream assemblyStream, string? searchDirectory)
    {
        if (assemblyStream == null)
        {
            throw new ArgumentNullException(nameof(assemblyStream));
        }

        DefaultAssemblyResolver? resolver = null;
        if (!string.IsNullOrWhiteSpace(searchDirectory) && Directory.Exists(searchDirectory))
        {
            resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(searchDirectory);
        }

        try
        {
            var readerParams = new ReaderParameters
            {
                ReadWrite = false,
                InMemory = true,
                AssemblyResolver = resolver
            };
            using var module = ModuleDefinition.ReadModule(assemblyStream, readerParams);

            foreach (var type in module.Types)
            {
                StripType(type);
            }

            using var output = new MemoryStream();
            module.Write(output);
            return output.ToArray();
        }
        finally
        {
            resolver?.Dispose();
        }
    }

#if NET5_0_OR_GREATER
    /// <summary>
    /// Loads a UnityEngine assembly from disk with all <c>InternalCall</c> methods stripped
    /// into the supplied <see cref="AssemblyLoadContext"/> (or <see cref="AssemblyLoadContext.Default"/>).
    /// </summary>
    public static Assembly LoadStubbed(string assemblyPath, AssemblyLoadContext? loadContext = null)
    {
        var bytes = StripInternalCalls(assemblyPath);
        using var ms = new MemoryStream(bytes);
        var ctx = loadContext ?? AssemblyLoadContext.Default;
        return ctx.LoadFromStream(ms);
    }
#endif

    /// <summary>
    /// Returns true if the given simple assembly name is a UnityEngine module that may contain
    /// native <c>InternalCall</c> methods.
    /// </summary>
    public static bool IsUnityEngineModule(string? simpleName)
        => !string.IsNullOrWhiteSpace(simpleName) &&
           simpleName!.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase);

    private static void StripType(TypeDefinition type)
    {
        foreach (var method in type.Methods)
        {
            if (!method.IsInternalCall)
            {
                continue;
            }

            method.IsInternalCall = false;
            method.ImplAttributes &= ~Mono.Cecil.MethodImplAttributes.InternalCall;
            method.ImplAttributes |= Mono.Cecil.MethodImplAttributes.IL;
            method.Body = BuildStubBody(method);
        }

        foreach (var nested in type.NestedTypes)
        {
            StripType(nested);
        }
    }

    private static Mono.Cecil.Cil.MethodBody BuildStubBody(MethodDefinition method)
    {
        var body = new Mono.Cecil.Cil.MethodBody(method);
        var il = body.GetILProcessor();

        // Zero-initialize any out parameters so callers receive valid defaults.
        foreach (var param in method.Parameters)
        {
            if (param.IsOut && param.ParameterType is ByReferenceType byRef)
            {
                il.Emit(OpCodes.Ldarg, param);
                EmitDefaultInitIndirect(il, byRef.ElementType);
            }
        }

        var returnType = method.ReturnType;
        if (returnType.MetadataType != MetadataType.Void)
        {
            EmitDefaultValue(il, body, returnType);
        }

        il.Emit(OpCodes.Ret);
        return body;
    }

    private static void EmitDefaultInitIndirect(ILProcessor il, TypeReference elementType)
    {
        switch (elementType.MetadataType)
        {
            case MetadataType.Boolean:
            case MetadataType.Byte:
            case MetadataType.SByte:
            case MetadataType.Char:
            case MetadataType.Int16:
            case MetadataType.UInt16:
            case MetadataType.Int32:
            case MetadataType.UInt32:
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Stind_I4);
                break;
            case MetadataType.Int64:
            case MetadataType.UInt64:
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_I8);
                il.Emit(OpCodes.Stind_I8);
                break;
            case MetadataType.Single:
                il.Emit(OpCodes.Ldc_R4, 0f);
                il.Emit(OpCodes.Stind_R4);
                break;
            case MetadataType.Double:
                il.Emit(OpCodes.Ldc_R8, 0d);
                il.Emit(OpCodes.Stind_R8);
                break;
            case MetadataType.IntPtr:
            case MetadataType.UIntPtr:
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Stind_I);
                break;
            case MetadataType.ValueType:
            case MetadataType.GenericInstance:
                il.Emit(OpCodes.Initobj, elementType);
                break;
            default:
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Stind_Ref);
                break;
        }
    }

    private static void EmitDefaultValue(ILProcessor il, Mono.Cecil.Cil.MethodBody body, TypeReference type)
    {
        switch (type.MetadataType)
        {
            case MetadataType.Boolean:
            case MetadataType.Byte:
            case MetadataType.SByte:
            case MetadataType.Char:
            case MetadataType.Int16:
            case MetadataType.UInt16:
            case MetadataType.Int32:
            case MetadataType.UInt32:
                il.Emit(OpCodes.Ldc_I4_0);
                break;
            case MetadataType.Int64:
            case MetadataType.UInt64:
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_I8);
                break;
            case MetadataType.Single:
                il.Emit(OpCodes.Ldc_R4, 0f);
                break;
            case MetadataType.Double:
                il.Emit(OpCodes.Ldc_R8, 0d);
                break;
            case MetadataType.IntPtr:
            case MetadataType.UIntPtr:
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_I);
                break;
            case MetadataType.ValueType:
            case MetadataType.GenericInstance:
                body.InitLocals = true;
                var local = new VariableDefinition(type);
                body.Variables.Add(local);
                il.Emit(OpCodes.Ldloca, local);
                il.Emit(OpCodes.Initobj, type);
                il.Emit(OpCodes.Ldloc, local);
                break;
            default:
                il.Emit(OpCodes.Ldnull);
                break;
        }
    }
}

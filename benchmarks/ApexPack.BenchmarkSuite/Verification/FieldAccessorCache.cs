using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace ApexPack.BenchmarkSuite.Verification;

/// <summary>
/// Caches field getters for structural verification.
/// Uses compiled DynamicMethod IL on JIT runtimes for zero-reflection overhead, and falls back
/// seamlessly to FieldInfo.GetValue on WebAssembly / NativeAOT where dynamic code generation is unavailable.
/// </summary>
internal static class FieldAccessorCache
{
    private static readonly ConcurrentDictionary<FieldInfo, Func<object, object?>> s_getters = new();

    public static Func<object, object?> GetGetter(FieldInfo field)
        => s_getters.GetOrAdd(field, static f => CreateGetter(f, RuntimeFeature.IsDynamicCodeSupported));

    internal static Func<object, object?> CreateGetter(FieldInfo field, bool allowDynamicCode)
    {
        if (!allowDynamicCode)
        {
            return field.GetValue;
        }

        var declaringType = field.DeclaringType
            ?? throw new InvalidOperationException($"Field '{field.Name}' has no declaring type.");

        var dynMethod = new DynamicMethod(
            $"Apex_Get_{declaringType.Name}_{field.Name}",
            typeof(object),
            [typeof(object)],
            field.Module,
            skipVisibility: true);

        var il = dynMethod.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(declaringType.IsValueType ? OpCodes.Unbox : OpCodes.Castclass, declaringType);
        il.Emit(OpCodes.Ldfld, field);
        if (field.FieldType.IsValueType)
        {
            il.Emit(OpCodes.Box, field.FieldType);
        }
        il.Emit(OpCodes.Ret);

        return (Func<object, object?>)dynMethod.CreateDelegate(typeof(Func<object, object?>));
    }
}

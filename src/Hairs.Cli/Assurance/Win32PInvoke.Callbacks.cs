// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;

namespace Hairs.Cli.Assurance;

/// <summary>Compares the functions that Windows calls: what it expects, and what .NET makes of a delegate or a function pointer.</summary>
internal sealed partial class Win32PInvoke
{
    /// <param name="Convention">The calling convention, or null if HAIRS does not know it.</param>
    private sealed record Callback<TParameter>(string? Convention, Abi Result, IReadOnlyList<TParameter> Parameters);

    private static readonly Called FromWindows = new(IsCertain: true, null);

    private bool isInCallback;

    private static bool IsAnyFunction(string name) => name is "FARPROC" or "NEARPROC" or "PROC";

    // The parameters come from Windows, and the result goes there.
    private Comparison CompareCallbacks(MetadataImage image, AbiCallback native, AbiCallback managed, int pointerSize)
    {
        if (IsAnyFunction(native.Name))
            return Same;
        if (isInCallback || native.Native is null || managed.Managed is null)
            return Undecided("HAIRS does not compare a function that another function gets.");
        if (native.Native() is not { Convention: { } convention } wanted)
            return Undecided($"HAIRS cannot read the function {native.Name} of the metadata.");
        if (managed.Managed() is not { Convention: { } stated } found)
            return Undecided($"HAIRS cannot tell how .NET makes a function of {managed.Name}.");
        if (convention != stated)
            return new("failed", $"Windows calls the function with {convention}, and the code says {stated}.");
        if (wanted.Parameters.Count != found.Parameters.Count)
            return new("failed", FormattableString.Invariant($"Windows calls the function with {wanted.Parameters.Count} parameter{(wanted.Parameters.Count == 1 ? "" : "s")}, and the code has {found.Parameters.Count}."));

        isInCallback = true;
        Comparison worst = Same;
        try
        {
            foreach (CalledPart part in PartsOf(wanted, found))
            {
                string place = $"In the function, its {(part.Name == "return" ? "result" : part.Name)}";
                Comparison comparison = part.Comparison ?? (HasHandle(part.Managed) ? new("failed", NoHandles) : CompareField(image, part.Native, part.Managed, pointerSize, part.IsInput));
                if (Severity(comparison) > Severity(worst))
                {
                    worst = new(comparison.Result, Sentences(part.Aspect switch
                    {
                        "direction" => $"{place} goes the wrong way.",
                        "length" => $"{place} is an array.",
                        "name" => $"{place} has the name {part.Actual}.",
                        _ => $"{place} is {part.Managed.Name}, and Windows has {part.Native.Name}.",
                    }, comparison.Reason, part.Aspect is null ? HintOf(part.Managed) : null));
                }
            }
        }
        finally
        {
            isInCallback = false;
        }

        return worst;
    }

    private const string NoHandles = "Windows calls the function, and there .NET cannot make or return an object for a handle.";

    /// <summary>A parameter or the result of a function that Windows calls, or something about it.</summary>
    /// <param name="Aspect">What it is about, or null for the type.</param>
    /// <param name="IsInput">Whether Windows takes what C# has.</param>
    /// <param name="Comparison">What is already clear. Null if the types have to be compared.</param>
    private sealed record CalledPart(string Name, string? Aspect, Abi Native, Abi Managed, bool IsInput, Comparison? Comparison, string? Expected = null, string? Actual = null);

    // The parameters come from Windows, and the result goes there.
    private static IEnumerable<CalledPart> PartsOf(Callback<NativeParameter> wanted, Callback<ManagedParameter> found)
    {
        for (int index = 0; index < wanted.Parameters.Count; index++)
        {
            NativeParameter one = wanted.Parameters[index];
            ManagedParameter other = found.Parameters[index];
            string name = FormattableString.Invariant($"parameter[{index}]");
            yield return new(name, null, one.Type, other.Type, false, null);

            // The metadata has both directions if nobody has stated one.
            string? direction = one.Direction is ParameterAttributes.In && other.IsRead == false ? "Windows hands over a value, but C# does not get it."
                : one.Direction is ParameterAttributes.Out && other.IsWritten == false ? "Windows expects a value, but C# does not hand one back." : null;
            if (direction is not null)
                yield return new(name, "direction", one.Type, other.Type, false, Undecided(direction), Direction(one.Direction is ParameterAttributes.In, one.Direction is ParameterAttributes.Out), Direction(other.IsRead == true, other.IsWritten == true));
            if (CompareLength(one, other, wanted.Parameters, FromWindows) is { } length)
                yield return new(name, "length", one.Type, other.Type, false, length, ParameterAt(one.Count?.Parameter), ParameterAt(other.Length?.Count));
            if (CompareName(wanted.Parameters, found.Parameters, index) is { } exchanged)
                yield return new(name, "name", one.Type, other.Type, false, exchanged, one.Name, other.Name);
        }

        // A number that nobody reads does no harm. But a float stays on the stack of the processor on x86.
        bool isIgnored = wanted.Result is AbiNumber { Code: "void" } && found.Result is AbiNumber { Code: not ("void" or "r4" or "r8"), IsHandle: false };
        yield return new("return", null, wanted.Result, found.Result, true, isIgnored ? Undecided("Windows ignores the result.") : null);
    }

    // Whether there is a class for a handle, also in a struct.
    private static bool HasHandle(Abi abi) => abi switch
    {
        AbiNumber number => number.IsHandle,
        AbiPointer { Target: AbiNumber number } => number.IsHandle,
        AbiStruct structure => HasHandleIn(structure),
        AbiPointer { Target: AbiStruct structure } => HasHandleIn(structure),
        _ => false,
    };

    private static bool HasHandleIn(AbiStruct structure) => structure.Layout(8)?.Types.Any(field => field.Type is AbiNumber { IsHandle: true }) == true;

    private static Callback<NativeParameter>? ReadCallback(MetadataImage image, TypeDefinition type, int processors)
    {
        MetadataReader reader = image.Reader;
        MethodDefinition[] methods = [.. type.GetMethods().Select(reader.GetMethodDefinition).Where(method => reader.StringComparer.Equals(method.Name, "Invoke"))];
        if (methods is not [var invoke] || AttributeValue(reader, type.GetCustomAttributes(), "System.Runtime.InteropServices", "UnmanagedFunctionPointerAttribute") is not { } attribute)
            return null;
        MethodSignature<Abi> signature = invoke.DecodeSignature(new NativeTypes(image, processors), null);
        return new(ConventionOf(attribute.ReadInt32()), signature.ReturnType, ParametersOf(reader, invoke, signature));
    }

    /// <param name="function">What a function pointer leads to, or the method of a delegate.</param>
    private static Callback<ManagedParameter>? ReadCallback(IMethodSymbol function)
    {
        if (function.ReturnsByRef || function.ReturnsByRefReadonly)
            return null;
        if (function.MethodKind is MethodKind.FunctionPointerSignature)
        {
            // Such a function gets exactly what Windows hands over.
            return new(function.CallingConvention switch
            {
                SignatureCallingConvention.CDecl => "Cdecl",
                SignatureCallingConvention.StdCall => "StdCall",
                SignatureCallingConvention.ThisCall => "ThisCall",
                SignatureCallingConvention.FastCall => "FastCall",
                SignatureCallingConvention.Unmanaged => ConventionOf(function.UnmanagedCallingConventionTypes),
                _ => "the convention of C#",
            }, ManagedType(function.ReturnType, [], Untouched), [.. function.Parameters.Select(parameter => ParameterOf(parameter, Untouched, isCalled: true))]);
        }

        // The default that a module can have for text does not count for a delegate.
        var (convention, marshalling, _) = ReadDelegate(function.ContainingType);
        return new(convention, ResultOf(function, marshalling, isPreserved: true, isCalled: true), [.. function.Parameters.Select(parameter => ParameterOf(parameter, marshalling, isCalled: true))]);
    }

    // What the attribute of a delegate says, which can be missing.
    private static (string? Convention, Marshalling Marshalling, bool SavesError) ReadDelegate(INamedTypeSymbol type)
    {
        AttributeData? attribute = InteropAttribute(type.GetAttributes(), "UnmanagedFunctionPointerAttribute");
        return (attribute is not null && LostValue(attribute) is not null ? null : attribute?.ConstructorArguments is [var convention] ? ConventionOf(NumberOf(convention)) : "StdCall",
            FunctionRules(type.ContainingAssembly, NumberOf(attribute, "CharSet")) with { IsDelegate = true },
            attribute?.NamedArguments.Any(argument => argument is { Key: "SetLastError", Value.Value: true }) == true);
    }
}

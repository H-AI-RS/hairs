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

    // The parameters come from Windows, and the result goes there.
    private Comparison CompareCallbacks(MetadataImage image, AbiCallback native, AbiCallback managed, int pointerSize)
    {
        // These names stand for any function.
        if (native.Name is "FARPROC" or "NEARPROC" or "PROC")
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
            for (int index = 0; index < wanted.Parameters.Count; index++)
            {
                NativeParameter one = wanted.Parameters[index];
                ManagedParameter other = found.Parameters[index];
                string part = FormattableString.Invariant($"parameter[{index}]");
                Keep(part, one.Type, other.Type, isInput: false);
                // The metadata has both directions if nobody has stated one.
                if (one.Direction is ParameterAttributes.In && other.IsRead == false)
                    Worse(Undecided($"In the function, Windows hands over a value in its {part}, but C# does not get it."));
                if (one.Direction is ParameterAttributes.Out && other.IsWritten == false)
                    Worse(Undecided($"In the function, Windows expects a value in its {part}, but C# does not hand one back."));
                if (CompareLength(one, other, wanted.Parameters, FromWindows) is { } length)
                    Worse(length, $"In the function, its {part} is an array.");
                if (CompareName(wanted.Parameters, found.Parameters, index) is { } name)
                    Worse(name, $"In the function, its {part} has the name {other.Name}.");
            }

            // A number that nobody reads does no harm. But a float stays on the stack of the processor on x86.
            if (wanted.Result is AbiNumber { Code: "void" } && found.Result is AbiNumber { Code: not ("void" or "r4" or "r8"), IsHandle: false })
                Worse(Undecided($"In the function, the result is {found.Result.Name}, and Windows ignores it."));
            else
                Keep("result", wanted.Result, found.Result, isInput: true);
        }
        finally
        {
            isInCallback = false;
        }

        return worst;

        void Keep(string part, Abi one, Abi other, bool isInput) => Worse(HasHandle(other)
            ? new("failed", "Windows calls the function, and there .NET cannot make or return an object for a handle.") : CompareField(image, one, other, pointerSize, isInput),
            $"In the function, its {part} is {other.Name}, and Windows has {one.Name}.", HintOf(other));

        void Worse(Comparison comparison, string? place = null, string? hint = null)
        {
            if (Severity(comparison) > Severity(worst))
                worst = new(comparison.Result, Sentences(place, comparison.Reason, hint));
        }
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
        AttributeData? attribute = InteropAttribute(function.ContainingType.GetAttributes(), "UnmanagedFunctionPointerAttribute");
        Marshalling marshalling = FunctionRules(function.ContainingAssembly, NumberOf(attribute, "CharSet")) with { IsDelegate = true };
        return new(attribute?.ConstructorArguments is [var convention] ? ConventionOf(NumberOf(convention)) : "StdCall",
            ResultOf(function, marshalling, isPreserved: true), [.. function.Parameters.Select(parameter => ParameterOf(parameter, marshalling, isCalled: true))]);
    }
}

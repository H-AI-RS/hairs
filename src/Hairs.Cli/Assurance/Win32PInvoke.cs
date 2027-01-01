// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke(string root) : IDisposable
{
    private readonly Dictionary<string, (byte[] Bytes, string[] Pins)> snapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MetadataImage> images = new(StringComparer.Ordinal);

    internal sealed record Snapshot(string? File, string? Version, string? Fingerprint);
    internal sealed record Documentation(string? File, string? Version, string? Fingerprint,
        string? Locator, bool? SetLastError,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReleaseMethod = null);
    /// <param name="Member">For a constant or a GUID: its name in the metadata type. None for a GUID of the type itself.</param>
    /// <param name="Members">For an enum or an interface: the names in the metadata of the members that are called differently.</param>
    internal sealed record Reference(Snapshot? Metadata, string? MetadataType, string? EntryPoint,
        Documentation? Documentation,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Member = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Members = null);
    /// <param name="Reason">What a person has to know about a result that is not clear.</param>
    internal sealed record Property(string Name, string Result, string? Expected, string? Actual,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null);
    internal sealed record Evidence(string Result, Reference Reference, IReadOnlyList<Property> Properties, string? Problem,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LayoutInputs? LayoutInputs = null)
    {
        /// <summary>
        /// Whether a value matches in every way: the same type and the whole name, on every processor that the
        /// metadata describes. Otherwise a person has to look at it, even if it passes.
        /// </summary>
        internal bool IsExact { get; init; }

        /// <summary>For an interface: which of the methods that a person reviews is in which slot.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<MethodSlot>? Slots { get; init; }
    }

    /// <summary>One contradiction decides. Otherwise one property that could not be judged does.</summary>
    internal static string Overall(IReadOnlyCollection<Property> properties) =>
        properties.Any(property => property.Result == "failed") ? "failed"
        : properties.Any(property => property.Result == "incomplete") ? "incomplete" : "passed";

    /// <summary>
    /// Whether two numbers or pointers take up the same bytes. An integer may have the other sign, and a native integer can
    /// hold any pointer. Two of them contradict each other only if their bytes cannot be the same.
    /// </summary>
    /// <param name="pointerSize">The size of a pointer in the selected build, or 0 if no build is selected.</param>
    private static string CompareStorage(string expected, string actual, int pointerSize)
    {
        if (Unsigned(expected) == Unsigned(actual))
            return "passed";

        // A long can hold a pointer wherever pointers have eight bytes, and an int only in a build for x86.
        string other = IsPointerSized(expected) ? actual : expected;
        return (IsPointerSized(expected) || IsPointerSized(actual)) &&
            (Unsigned(other), pointerSize) is ("u4", 4) or ("u8", not 4) ? "incomplete" : "failed";

        static bool IsPointerSized(string type) => type is "intptr" or "uintptr";
    }

    /// <param name="Name">x86, x64 or ARM64, or null if the code can run on each of them.</param>
    private readonly record struct Platform(string? Name)
    {
        /// <summary>1 for x86, 2 for x64 and 4 for ARM64, as in the metadata.</summary>
        internal int Processors => Name?.ToUpperInvariant() switch { "X86" => 1, "X64" => 2, "ARM64" => 4, _ => EveryProcessor };

        /// <summary>The size of a pointer, or 0 if it is open.</summary>
        internal int PointerSize => Processors switch { EveryProcessor => 0, 1 => 4, _ => 8 };
    }

    // The platform of the build usually decides, but a project can also be for a single one. Without any platform, the SDK takes
    // it from win-x64.
    private static Platform PlatformOf(LayoutProject project) =>
        new[] { project.References.PlatformTarget, project.References.Build.Platform }.Concat(project.References.RuntimeIdentifier?.Split('-') ?? [])
            .Select(name => new Platform(name)).FirstOrDefault(platform => platform.PointerSize != 0);

    /// <summary>A code for storage, or several in a layout, as C# writes it: <c>u4*</c> is <c>uint*</c>.</summary>
    internal static string InCSharp(string storage) => StorageCode.Replace(storage, match => match.Value switch
    {
        "i1" => "sbyte",
        "u1" => "byte",
        "i2" => "short",
        "u2" => "ushort",
        "i4" => "int",
        "u4" => "uint",
        "i8" => "long",
        "u8" => "ulong",
        "r4" => "float",
        "r8" => "double",
        "intptr" => "nint",
        _ => "nuint",
    });

    private static readonly Regex StorageCode = new(@"\b(?:[iu][1248]|r[48]|u?intptr)\b", RegexOptions.CultureInvariant);

    private static string Unsigned(string code) => code == "intptr" ? "uintptr" : code[0] == 'i' ? "u" + code[1..] : code;

    private MetadataImage Open(Snapshot metadata)
    {
        byte[] binary = ReadSnapshot(metadata.File, metadata.Version, metadata.Fingerprint);
        if (!images.TryGetValue(metadata.File!, out MetadataImage? image))
        {
            image = new MetadataImage(binary);
            images.Add(metadata.File!, image);
        }

        return image;
    }

    /// <summary>Why the files that an entry pins are no longer the approved ones, one reason for each.</summary>
    internal IEnumerable<string> ChangedSnapshots(Reference reference)
    {
        foreach (var (file, version, fingerprint) in new[]
        {
            (reference.Metadata?.File, reference.Metadata?.Version, reference.Metadata?.Fingerprint),
            (reference.Documentation?.File, reference.Documentation?.Version, reference.Documentation?.Fingerprint),
        })
        {
            string? problem = null;
            try
            {
                ReadSnapshot(file, version, fingerprint);
            }
            catch (ChangedSnapshotException exception)
            {
                problem = exception.Message;
            }
            catch (ArgumentException)
            {
                // The entry itself is incomplete, and its result says so.
            }

            if (problem is not null)
                yield return problem;
        }
    }

    private byte[] ReadSnapshot(string? path, string? version, string? expected)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(expected))
            throw new ArgumentException("Each Win32 snapshot requires a path, version and SHA-256 pin.");

        if (!snapshots.TryGetValue(path, out var snapshot))
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(DeterministicVerification.LocalSnapshot(root, path));
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new ChangedSnapshotException($"The pinned file '{path}' does not exist.");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                throw new ChangedSnapshotException($"The pinned file '{path}' cannot be read. {exception.Message}");
            }

            snapshot = (bytes, DeterministicVerification.Pins(bytes));
            snapshots.Add(path, snapshot);
        }

        if (!snapshot.Pins.Contains(expected))
            throw new ChangedSnapshotException($"The pinned file '{path}' differs from its pin. Its fingerprint is {snapshot.Pins[0]}, and the pin is {expected}.");

        return snapshot.Bytes;
    }

    private sealed class ChangedSnapshotException(string message) : IOException(message);

    public void Dispose()
    {
        foreach (MetadataImage image in images.Values)
            image.Dispose();
    }

    private sealed class MetadataImage : IDisposable
    {
        private readonly PEReader image;
        private readonly ILookup<string, TypeDefinition> types;

        internal MetadataImage(byte[] bytes)
        {
            image = new PEReader(new MemoryStream(bytes, writable: false));
            try
            {
                if (!image.HasMetadata)
                    throw new BadImageFormatException("The pinned image has no ECMA-335 metadata.");

                Reader = image.GetMetadataReader(MetadataReaderOptions.None);
                types = Reader.TypeDefinitions.Select(Reader.GetTypeDefinition)
                    .ToLookup(type => FullName(Reader, type), StringComparer.Ordinal);
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        internal MetadataReader Reader { get; }

        /// <summary>Every type of this name. The metadata repeats some for other processors.</summary>
        internal IEnumerable<TypeDefinition> TypesNamed(string name) => types[name];

        /// <summary>The constants of all Windows types, by their names in the form of <see cref="Plain"/>.</summary>
        internal ILookup<string, (string Type, FieldDefinition Field)> ConstantsByName => constants ??= types
            .Where(named => !named.Key.StartsWith(Annotations + ".", StringComparison.Ordinal))
            .SelectMany(named => named.SelectMany(type => type.GetFields()).Select(handle => (named.Key, Reader.GetFieldDefinition(handle))))
            .Where(constant => constant.Item2.Attributes.HasFlag(FieldAttributes.Static))
            .ToLookup(constant => Plain(Reader.GetString(constant.Item2.Name)), StringComparer.Ordinal);

        /// <summary>The constants whose names are or end with a name in the form of <see cref="Plain"/>.</summary>
        internal IEnumerable<(string Type, FieldDefinition Field)> ConstantsEndingWith(string plain)
        {
            const int few = 4;
            endings ??= ConstantsByName.ToLookup(group => group.Key[^Math.Min(few, group.Key.Length)..], StringComparer.Ordinal);
            return (plain.Length < few ? ConstantsByName : endings[plain[^few..]])
                .Where(group => group.Key.EndsWith(plain, StringComparison.Ordinal)).SelectMany(group => group);
        }

        /// <summary>The full names of all Windows types, by their simple names in the form of <see cref="Plain"/>.</summary>
        internal ILookup<string, string> TypesByName => typeNames ??= types.Select(named => named.Key)
            .Where(name => !name.StartsWith(Annotations + ".", StringComparison.Ordinal))
            .ToLookup(name => Plain(SimpleName(name)), StringComparer.Ordinal);

        /// <summary>The interfaces whose names are or end with a name. IDirect3DSwapChain9 also counts for SwapChain, but IMFPresentationClock
        /// does not count for OnClock.</summary>
        internal IEnumerable<string> InterfacesEndingWith(string name)
        {
            const int few = 3;
            string wanted = Plain(name);
            interfaceEndings ??= types.Where(named => named.Any(type => type.Attributes.HasFlag(TypeAttributes.Interface))).Select(named => (Type: named.Key, Name: SimpleName(named.Key).Replace("_", "", StringComparison.Ordinal)))
                .SelectMany(named => new[] { named, (named.Type, Name: VersionAtEnd.Replace(named.Name, "")) }).Distinct().ToLookup(named => Plain(named.Name[^Math.Min(few, named.Name.Length)..]), StringComparer.Ordinal);
            return (wanted.Length == 0 ? [] : wanted.Length < few ? interfaceEndings.SelectMany(group => group) : interfaceEndings[wanted[^few..]])
                .Where(named => named.Name.EndsWith(wanted, StringComparison.OrdinalIgnoreCase) && !char.IsLower(named.Name[^wanted.Length])).Select(named => named.Type).Distinct();
        }

        /// <summary>The full names of all interfaces by their IDs. A few IDs belong to two of them.</summary>
        internal ILookup<Guid, string> InterfacesById => interfaces ??= types.SelectMany(named => named, (named, type) => (Name: named.Key, Type: type))
            .Where(found => found.Type.Attributes.HasFlag(TypeAttributes.Interface))
            .Select(found => (found.Name, Id: ReadGuid(Reader, found.Type.GetCustomAttributes())))
            .Where(found => found.Id is not null).ToLookup(found => found.Id!.Value, found => found.Name);

        /// <summary>All functions by the names under which their libraries export them.</summary>
        internal ILookup<string, (string Type, MethodDefinition Function)> FunctionsByName => functions ??= types
            .SelectMany(named => named.SelectMany(type => type.GetMethods()).Select(handle => (Type: named.Key, Function: Reader.GetMethodDefinition(handle))))
            .Where(found => (found.Function.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .ToLookup(found => Reader.GetString(found.Function.GetImport().Name), StringComparer.Ordinal);

        /// <summary>The methods that interfaces declare, by their names in the form of <see cref="Plain"/>.</summary>
        internal ILookup<string, (string Type, string Method)> MethodsByName => methods ??= types
            .SelectMany(named => named.Where(type => type.Attributes.HasFlag(TypeAttributes.Interface)).SelectMany(type => type.GetMethods())
                .Select(handle => (Type: named.Key, Method: Reader.GetString(Reader.GetMethodDefinition(handle).Name)))).Distinct()
            .ToLookup(found => Plain(found.Method), StringComparer.Ordinal);

        /// <summary>The libraries of these functions.</summary>
        internal IReadOnlySet<string> Libraries => libraries ??= Enumerable.Range(1, Reader.GetTableRowCount(TableIndex.ModuleRef))
            .Select(row => Reader.GetString(Reader.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        internal bool IsGuid(EntityHandle handle) => handle.Kind == HandleKind.TypeReference && Reader.GetTypeReference((TypeReferenceHandle)handle) is var reference &&
            reference.ResolutionScope.Kind == HandleKind.AssemblyReference &&
            Reader.StringComparer.Equals(reference.Namespace, "System") && Reader.StringComparer.Equals(reference.Name, "Guid");

        private ILookup<Guid, string>? interfaces;
        private ILookup<string, (string Type, string Name)>? interfaceEndings;
        private ILookup<string, (string Type, MethodDefinition Function)>? functions;
        private ILookup<string, (string Type, string Method)>? methods;
        private HashSet<string>? libraries;
        private ILookup<string, (string Type, FieldDefinition Field)>? constants;
        private ILookup<string, IGrouping<string, (string Type, FieldDefinition Field)>>? endings;
        private ILookup<string, string>? typeNames;

        internal TypeDefinition? ResolveLocalType(EntityHandle handle, int depth = 0)
        {
            if (handle.Kind == HandleKind.TypeDefinition)
                return Reader.GetTypeDefinition((TypeDefinitionHandle)handle);

            if (handle.Kind != HandleKind.TypeReference || depth >= 16)
                return null;

            TypeReference reference = Reader.GetTypeReference((TypeReferenceHandle)handle);
            if (reference.ResolutionScope.Kind == HandleKind.TypeReference &&
                ResolveLocalType(reference.ResolutionScope, depth + 1) is { } enclosing)
            {
                TypeDefinition[] nested = enclosing.GetNestedTypes().Select(Reader.GetTypeDefinition)
                    .Where(type => Reader.StringComparer.Equals(type.Name, Reader.GetString(reference.Name)))
                    .Take(2).ToArray();
                return nested.Length == 1 ? nested[0] : null;
            }

            if (reference.ResolutionScope.Kind != HandleKind.ModuleDefinition || reference.ResolutionScope.IsNil)
                return null;

            // Published Win32Metadata uses module-scoped TypeRefs for its own typedefs.
            string name = Reader.GetString(reference.Namespace) + "." + Reader.GetString(reference.Name);
            TypeDefinition[] matches = types[name].Where(type => !type.IsNested).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        /// <summary>All definitions that a reference can mean, because some types have one for each processor.</summary>
        /// <param name="around">The type whose field has the reference. It can mean only a type nested in this one.</param>
        internal TypeDefinition[] Resolve(TypeReferenceHandle handle, TypeDefinition? around, int depth = 0)
        {
            TypeReference reference = Reader.GetTypeReference(handle);
            if (reference.ResolutionScope.Kind == HandleKind.ModuleDefinition)
                return [.. types[Reader.GetString(reference.Namespace) + "." + Reader.GetString(reference.Name)].Where(type => !type.IsNested)];
            if (reference.ResolutionScope.Kind != HandleKind.TypeReference || depth >= 16)
                return [];

            TypeDefinition[] parents = Resolve((TypeReferenceHandle)reference.ResolutionScope, around, depth + 1);
            for (TypeDefinition? current = around; current is { } type; current = type.IsNested ? Reader.GetTypeDefinition(type.GetDeclaringType()) : null)
            {
                if (parents.Contains(type))
                    parents = [type];
            }

            return [.. parents.SelectMany(parent => parent.GetNestedTypes()).Select(Reader.GetTypeDefinition).Where(type => Reader.StringComparer.Equals(type.Name, Reader.GetString(reference.Name)))];
        }

        internal TypeDefinition? FindType(string fullName)
        {
            TypeDefinition[] matches = types[fullName].Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        public void Dispose() => image.Dispose();
    }

    private static string FullName(MetadataReader reader, TypeDefinition type) =>
        type.IsNested ? FullName(reader, reader.GetTypeDefinition(type.GetDeclaringType())) + "+" + reader.GetString(type.Name)
        : type.Namespace.IsNil ? reader.GetString(type.Name)
        : reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);

    private static bool IsBasedOn(MetadataReader reader, TypeDefinition type, string name)
    {
        if (type.BaseType.Kind != HandleKind.TypeReference)
            return false;

        TypeReference reference = reader.GetTypeReference((TypeReferenceHandle)type.BaseType);
        return reader.StringComparer.Equals(reference.Namespace, "System") &&
            reader.StringComparer.Equals(reference.Name, name);
    }

    private static string? EnumStorage(MetadataReader reader, TypeDefinition type)
    {
        var storage = type.GetFields().Select(reader.GetFieldDefinition)
            .Where(field => !field.Attributes.HasFlag(FieldAttributes.Static)).Take(2).ToArray();
        if (storage.Length != 1 || !reader.StringComparer.Equals(storage[0].Name, "value__") ||
            !storage[0].Attributes.HasFlag(FieldAttributes.RTSpecialName))
            return null;

        BlobReader signature = reader.GetBlobReader(storage[0].Signature);
        if (signature.ReadSignatureHeader().Kind != SignatureKind.Field)
            return null;

        string? typeCode = Scalar(signature.ReadSignatureTypeCode());
        return signature.RemainingBytes == 0 && typeCode is "i1" or "u1" or "i2" or "u2" or "i4" or "u4" or "i8" or "u8"
            ? typeCode : null;
    }

    private static string? Scalar(SignatureTypeCode code) => code switch
    {
        SignatureTypeCode.Void => "void",
        SignatureTypeCode.SByte => "i1",
        SignatureTypeCode.Byte => "u1",
        SignatureTypeCode.Int16 => "i2",
        SignatureTypeCode.UInt16 => "u2",
        SignatureTypeCode.Int32 => "i4",
        SignatureTypeCode.UInt32 => "u4",
        SignatureTypeCode.Int64 => "i8",
        SignatureTypeCode.UInt64 => "u8",
        SignatureTypeCode.IntPtr => "intptr",
        SignatureTypeCode.UIntPtr => "uintptr",
        SignatureTypeCode.Single => "r4",
        SignatureTypeCode.Double => "r8",
        _ => null,
    };

    private static string BooleanText(bool value) => value ? "true" : "false";
}

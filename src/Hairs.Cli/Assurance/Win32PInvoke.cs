// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke(string root) : IDisposable
{
    private const string Interop = "global::System.Runtime.InteropServices.";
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
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null)
    {
        /// <summary>Whether <see cref="Actual"/> is a type name from the code. It can look like a code for storage.</summary>
        internal bool IsNamed { get; init; }
    }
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

    /// <param name="missing">Why there is no <paramref name="method"/>, if there is none.</param>
    internal Evidence Check(MethodDeclarationSyntax? method, Reference reference, LayoutProject? project = null, string? missing = null)
    {
        var properties = new List<Property>();
        LayoutInputs? layoutInputs = null;
        string? layoutProblem = null;
        try
        {
            if (reference.Metadata is not { } metadata || reference.Documentation is not { SetLastError: { } documented } docs ||
                string.IsNullOrWhiteSpace(reference.MetadataType) || string.IsNullOrWhiteSpace(reference.EntryPoint) ||
                string.IsNullOrWhiteSpace(docs.Locator))
                return Incomplete("A metadata type, export and reviewed documentation fact are required.");

            MetadataImage image = Open(metadata);
            ReadSnapshot(docs.File, docs.Version, docs.Fingerprint);
            MetadataReader reader = image.Reader;
            var matches = image.FindImports(reference.MetadataType, reference.EntryPoint).Take(2).ToArray();
            if (matches.Length != 1)
                return new Evidence(matches.Length == 0 ? "incomplete" : "ambiguous", reference, properties,
                    matches.Length == 0 ? "The export was absent from the pinned metadata type." : "Multiple metadata imports match the export.");

            MethodDefinition native = matches[0];
            MethodImport import = native.GetImport();
            bool metadataLastError = import.Attributes.HasFlag(MethodImportAttributes.SetLastError);
            if (metadataLastError != documented)
            {
                properties.Add(new Property("setLastError.referenceAgreement", "incomplete",
                    BooleanText(documented), BooleanText(metadataLastError)));
                return Incomplete("The SDK import flag and reviewed documentation fact disagree on SetLastError.");
            }

            if (method is null)
                return Incomplete(project?.References.Problem ?? missing ?? "The declaration was not found.");
            if (ReadImport(method, out string? unsupported) is not { } managed)
                return Incomplete(unsupported!);
            if (managed.Parameters.Append(managed.Return).Any(IsConverted) && project?.MarshallingDoubt is { } doubt)
            {
                layoutProblem = doubt;
                managed = managed with { Return = WithoutForm(managed.Return), Parameters = [.. managed.Parameters.Select(WithoutForm)] };
            }

            string module = reader.GetString(reader.GetModuleReference(import.Module).Name);
            Add("library", module, managed.Library, IsLibrary(module, managed.Library));
            string export = reader.GetString(import.Name);
            // Without exact spelling, .NET also looks for the name with an A. An ordinal is no name.
            Add("entryPoint", export, managed.EntryPoint.StartsWith('#') ? null : managed.EntryPoint,
                export == managed.EntryPoint || !managed.ExactSpelling && export == managed.EntryPoint + "A");
            string? convention = (import.Attributes & MethodImportAttributes.CallingConventionMask) switch
            {
                MethodImportAttributes.CallingConventionWinApi or MethodImportAttributes.CallingConventionStdCall => "StdCall",
                MethodImportAttributes.CallingConventionCDecl => "Cdecl",
                MethodImportAttributes.CallingConventionThisCall => "ThisCall",
                MethodImportAttributes.CallingConventionFastCall => "FastCall",
                _ => null,
            };
            Add("callingConvention", convention, managed.Convention);
            Add("setLastError", BooleanText(documented), BooleanText(managed.SetLastError));

            BlobReader signature = reader.GetBlobReader(native.Signature);
            SignatureHeader header = signature.ReadSignatureHeader();
            if (header.Kind != SignatureKind.Method || header.CallingConvention != SignatureCallingConvention.Default ||
                header.IsGeneric || header.IsInstance)
                return Incomplete("The metadata signature has an unsupported calling form.");

            int count = signature.ReadCompressedInteger();
            Add("signature.parameterCount", count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                managed.Parameters.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var nativeParameters = native.GetParameters().Select(reader.GetParameter)
                .ToLookup(parameter => parameter.SequenceNumber);
            if (docs.ReleaseMethod is { } reviewedRelease)
            {
                string? nativeRelease = ReadReleaseMethod(reader, nativeParameters[0]);
                properties.Add(new Property("ownership.referenceAgreement", nativeRelease == reviewedRelease ? "passed" : "incomplete",
                    nativeRelease, reviewedRelease));
                if (nativeRelease != reviewedRelease)
                    return Incomplete("The SDK return ownership attribute and reviewed documentation release method disagree.");
            }

            CompareSlot(image, "return", nativeParameters[0], NativeType(image, ref signature), managed.Return);
            for (int index = 0; index < count && index < managed.Parameters.Length; index++)
                CompareSlot(image, FormattableString.Invariant($"parameter[{index}]"), nativeParameters[index + 1],
                    NativeType(image, ref signature), managed.Parameters[index]);

            string result = Overall(properties);
            return new Evidence(result, reference, properties,
                layoutProblem ?? (result == "incomplete" ? "HAIRS cannot judge every difference." : null), layoutInputs);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException)
        {
            return Incomplete(exception.Message);
        }

        Evidence Incomplete(string problem) => new("incomplete", reference, properties, problem, layoutInputs);

        // .NET converts text and bool, so what crosses the border is not what the code has.
        static bool IsConverted(Slot slot) => slot.Type is "bool" or "string";
        static Slot WithoutForm(Slot slot) => IsConverted(slot) ? slot with { Type = null, Marshalling = null } : slot;

        // What a compiled result depends on, whether it passes or not.
        void CaptureInputs()
        {
            if (project is not null)
                layoutInputs ??= CaptureLayoutInputs(project, ReferencesFor(project.References.Build.TargetFramework).Pack);
        }

        void Add(string name, string? expected, string? actual, bool? equal = null) =>
            properties.Add(new Property(name, expected is null || actual is null ? "incomplete"
                : (equal ?? expected == actual) ? "passed" : "failed", expected, actual));

        void CompareSlot(MetadataImage image, string name, IEnumerable<Parameter> metadataParameters, string? expected, Slot slot)
        {
            string? managedType = slot.Type;
            bool ownedReturn = name == "return" && expected == "HANDLE" &&
                reference.Documentation?.ReleaseMethod is not null;
            if (ownedReturn && managedType is null && slot.Syntax is NameSyntax handleType)
            {
                CaptureInputs();
                string? release = ReadSafeHandleRelease(project, handleType, out string? handleProblem);
                managedType = release is null ? null : "SafeHandle";
                layoutProblem ??= handleProblem;
                Add("ownership.release", reference.Documentation!.ReleaseMethod, release);
            }
            else if (ownedReturn)
            {
                properties.Add(new Property("ownership.release", "incomplete", reference.Documentation!.ReleaseMethod, "raw handle"));
                layoutProblem ??= "A raw handle does not say who releases it.";
            }

            int? byteCountIndex = expected == "u1*" && managedType == "u1[]"
                ? ReadByteCountIndex(image.Reader, metadataParameters) : null;
            bool typedPointer = expected is SecurityAttributesPointer or OverlappedPointer && slot.Pointee is not null;
            bool ownedHandle = ownedReturn && managedType == "SafeHandle";
            // What a bool takes up depends on how it is passed.
            string? storage = managedType != "bool" ? managedType : slot.Marshalling switch
            {
                null or "Bool" => "BOOL",
                "U1" or "I1" => "u1",
                "VariantBool" => "u2",
                _ => null,
            };
            string signature = typedPointer || ownedHandle ? "passed" : CompareStorage(expected, storage, PointerSize(project));
            properties.Add(new Property($"signature.{name}", signature, expected, slot.Shown) { IsNamed = slot.Pointee is not null });
            if (signature == "incomplete" && expected is not null && slot.Pointee is not null)
                layoutProblem ??= $"HAIRS cannot tell what {slot.Shown} leads to, because other code defines the type.";

            bool output = metadataParameters.Any(parameter => parameter.Attributes.HasFlag(ParameterAttributes.Out));
            bool documentedInput = metadataParameters.Any(parameter => parameter.Attributes.HasFlag(ParameterAttributes.In));
            bool rawPointer = managedType?.EndsWith('*') == true || IsPointer(expected) && managedType is "intptr" or "uintptr";
            string? marshalling = ownedHandle && !slot.HasAttributes ? "SafeHandle" : slot.Marshalling;
            // Null if the metadata does not say how .NET has to pass such a type.
            string? expectedMarshal = ownedHandle ? "SafeHandle"
                : byteCountIndex is { } index ? documentedInput && !output && marshalling != DefaultArray ? ByteArrayMarshalling("In", "U1", index) : null
                : metadataParameters.Any(parameter => !parameter.GetMarshallingDescriptor().IsNil) || output && !rawPointer ? null
                : (expected, managedType) switch
                {
                    (null, _) => null,
                    ("BOOL", "bool") => "Bool",
                    ("PWSTR", "string") => documentedInput ? "LPWStr" : null,
                    (_, "bool" or "string" or "u1[]") => null,
                    _ => "blittable",
                };
            // .NET passes an array to the function unless told otherwise, and a signed byte is still a byte.
            string? passed = byteCountIndex is null ? marshalling
                : marshalling?.Replace("(implicit,", "(In,", StringComparison.Ordinal).Replace(" I1,", " U1,", StringComparison.Ordinal);
            if (expectedMarshal is not null && passed != expectedMarshal &&
                passed?.Replace("(In, Out,", "(In,", StringComparison.Ordinal) == expectedMarshal)
                // Copying an input array back as well does no harm, but it may not be what was meant.
                properties.Add(new Property($"marshalling.{name}", "incomplete", expectedMarshal, marshalling));
            else
                Add($"marshalling.{name}", expectedMarshal, marshalling, expectedMarshal == passed ||
                    expectedMarshal == "blittable" && IsDefaultMarshalling(managedType, marshalling) ||
                    (expectedMarshal, marshalling) is ("LPWStr", "LPTStr"));
            if (typedPointer)
            {
                CaptureInputs();
                string? problem = CompareLayouts(image, expected![..^1], slot.Pointee!, project, $"layout.{name}", out Property layout);
                layoutProblem ??= problem;
                properties.Add(layout);
            }
        }
    }

    /// <summary>One contradiction decides. Otherwise one property that could not be judged does.</summary>
    internal static string Overall(IReadOnlyCollection<Property> properties) =>
        properties.Any(property => property.Result == "failed") ? "failed"
        : properties.Any(property => property.Result == "incomplete") ? "incomplete" : "passed";

    /// <summary>
    /// Whether a C# type can hold what the metadata has. A match needs the same bytes in the same place: an integer
    /// may have the other sign, and an untyped pointer or a native integer can stand for any pointer. Two types
    /// contradict each other only if their bytes cannot be the same. Everything else is for a person to judge.
    /// </summary>
    /// <param name="pointerSize">The size of a pointer in the selected build, or 0 if no build is selected.</param>
    private static string CompareStorage(string? expected, string? actual, int pointerSize)
    {
        if (expected is null || actual is null)
            return "incomplete";
        if (Unsigned(expected) == Unsigned(actual) || (expected, actual) is ("BOOL", "i4" or "u4") or ("i4" or "u4", "BOOL"))
            return "passed";

        if (IsPointerSized(expected) && IsPointerSized(actual))
        {
            if (IsUntyped(actual) || expected == "void*" || (expected, actual) is ("PWSTR", "string"))
                return "passed";
            if (IsCallback(expected) && IsCallback(actual))
                return "failed";
            return (Pointee(expected), Pointee(actual)) switch
            {
                (null, _) or (_, null) => "incomplete",
                // A pointer to bytes often stands for memory of any content.
                ("u1", not "u1") or (not "u1", "u1") => "incomplete",
                var (wanted, found) => CompareStorage(wanted, found, pointerSize),
            };
        }

        // A long can hold a pointer wherever pointers have eight bytes, and an int only in a build for x86.
        string other = IsPointerSized(expected) ? actual : expected;
        return (IsPointerSized(expected) || IsPointerSized(actual)) &&
            (Unsigned(other), pointerSize) is ("u4", 4) or ("u8", not 4) ? "incomplete" : "failed";
    }

    // The platform of the build usually decides, but a project can also be for a single one. Without any platform, the SDK takes
    // it from win-x64.
    private static int PointerSize(LayoutProject? project) => project is null ? 0
        : new[] { project.References.PlatformTarget, project.References.Build.Platform }.Concat(project.References.RuntimeIdentifier?.Split('-') ?? [])
            .Select(PointerSize).FirstOrDefault(size => size != 0);

    private static int PointerSize(string? platform) => platform?.ToUpperInvariant() switch
    {
        "X86" => 4,
        "X64" or "ARM64" => 8,
        _ => 0,
    };

    private static bool IsPointer(string? native) =>
        native is not null && (native == "PWSTR" || native.EndsWith('*') || IsCallback(native));

    private static bool IsCallback(string type) => type.StartsWith("unmanaged[", StringComparison.Ordinal);

    private static bool IsPointerSized(string type) => IsUntyped(type) || IsPointer(type) || type is "string" or "u1[]";

    private static bool IsUntyped(string type) => type is "intptr" or "uintptr" or "void*" or "HANDLE";

    // What a pointer leads to, if it is a number. A character is two bytes, as a string and behind a pointer.
    private static string? Pointee(string type) => type switch
    {
        "PWSTR" or "char*" => "u2",
        "u1[]" => "u1",
        "void*" or UnknownPointer => null,
        _ when type.EndsWith('*') && !type.Contains('.') => Unsigned(type[..^1]),
        _ => null,
    };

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

    // Also inside the signature of a callback.
    private static string Unsigned(string type) => SignedInteger.Replace(type, match => match.Value == "intptr" ? "uintptr" : "u" + match.Value[1..]);

    private static readonly Regex SignedInteger = new(@"\b(?:i[1248]|intptr)\b", RegexOptions.CultureInvariant);

    // Windows adds the extension to a name that has none.
    private static bool IsLibrary(string expected, string actual) =>
        string.Equals(expected, actual.Contains('.') ? actual : actual + ".dll", StringComparison.OrdinalIgnoreCase);

    // Stating what .NET does anyway changes nothing.
    private static bool IsDefaultMarshalling(string? type, string? marshalling) => (type, marshalling) is
        ("i1" or "u1", "I1" or "U1") or ("i2" or "u2", "I2" or "U2") or ("i4" or "u4", "I4" or "U4") or ("i8" or "u8", "I8" or "U8") or
        ("intptr" or "uintptr", "SysInt" or "SysUInt") or ("r4", "R4") or ("r8", "R8");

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
        foreach (var (layout, _) in managedLayouts.Values)
            layout?.Image?.Dispose();
    }

    private sealed class MetadataImage : IDisposable
    {
        private readonly PEReader image;
        private readonly ILookup<string, TypeDefinition> types;
        private readonly IReadOnlyDictionary<string, MetadataImage>? dependencies;
        private readonly Dictionary<string, ILookup<string, MethodDefinition>> imports = new(StringComparer.Ordinal);

        internal MetadataImage(byte[] bytes, IReadOnlyDictionary<string, MetadataImage>? dependencies = null)
        {
            this.dependencies = dependencies;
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

        /// <summary>The full names of all interfaces by their IDs. A few IDs belong to two of them.</summary>
        internal ILookup<Guid, string> InterfacesById => interfaces ??= types.SelectMany(named => named, (named, type) => (Name: named.Key, Type: type))
            .Where(found => found.Type.Attributes.HasFlag(TypeAttributes.Interface))
            .Select(found => (found.Name, Id: ReadGuid(Reader, found.Type.GetCustomAttributes())))
            .Where(found => found.Id is not null).ToLookup(found => found.Id!.Value, found => found.Name);

        /// <summary>Whether this is the metadata of Windows, and not a project that HAIRS has compiled.</summary>
        internal bool IsWindows => dependencies is null;

        internal bool IsGuid(EntityHandle handle) => handle.Kind == HandleKind.TypeReference && Reader.GetTypeReference((TypeReferenceHandle)handle) is var reference &&
            reference.ResolutionScope.Kind == HandleKind.AssemblyReference &&
            Reader.StringComparer.Equals(reference.Namespace, "System") && Reader.StringComparer.Equals(reference.Name, "Guid");

        private ILookup<Guid, string>? interfaces;
        private ILookup<string, (string Type, FieldDefinition Field)>? constants;
        private ILookup<string, IGrouping<string, (string Type, FieldDefinition Field)>>? endings;
        private ILookup<string, string>? typeNames;

        internal (MetadataImage Image, TypeDefinition Type)? ResolveLayoutType(EntityHandle handle, int depth = 0)
        {
            if (depth >= 16)
                return null;
            if (ResolveLocalType(handle) is { } local)
                return (this, local);
            if (handle.Kind != HandleKind.TypeReference || dependencies is null)
                return null;

            TypeReference reference = Reader.GetTypeReference((TypeReferenceHandle)handle);
            if (reference.ResolutionScope.Kind == HandleKind.AssemblyReference)
            {
                AssemblyReference assembly = Reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope);
                string assemblyName = Reader.GetString(assembly.Name);
                string name = Reader.GetString(reference.Name);
                if (!reference.Namespace.IsNil)
                    name = Reader.GetString(reference.Namespace) + "." + name;
                return dependencies.TryGetValue(assemblyName, out MetadataImage? dependency) &&
                    dependency.FindType(name) is { } definition ? (dependency, definition) : null;
            }

            if (reference.ResolutionScope.Kind == HandleKind.TypeReference &&
                ResolveLayoutType(reference.ResolutionScope, depth + 1) is { } enclosing)
            {
                string name = FullName(enclosing.Image.Reader, enclosing.Type) + "+" + Reader.GetString(reference.Name);
                return enclosing.Image.FindType(name) is { } nested ? (enclosing.Image, nested) : null;
            }

            return null;
        }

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

        internal TypeDefinition? FindType(string fullName)
        {
            TypeDefinition[] matches = types[fullName].Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        internal IEnumerable<MethodDefinition> FindImports(string typeName, string export)
        {
            if (!imports.TryGetValue(typeName, out var byExport))
            {
                byExport = types[typeName].SelectMany(type => type.GetMethods())
                    .Select(Reader.GetMethodDefinition)
                    .Where(method => (method.Attributes & MethodAttributes.PinvokeImpl) != 0)
                    .ToLookup(method => Reader.GetString(method.GetImport().Name), StringComparer.Ordinal);
                imports.Add(typeName, byExport);
            }

            return byExport[export];
        }

        public void Dispose() => image.Dispose();
    }

    private static string FullName(MetadataReader reader, TypeDefinition type) =>
        type.IsNested ? FullName(reader, reader.GetTypeDefinition(type.GetDeclaringType())) + "+" + reader.GetString(type.Name)
        : type.Namespace.IsNil ? reader.GetString(type.Name)
        : reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);

    private static string? NativeType(MetadataImage image, ref BlobReader signature, bool allowCallback = true)
    {
        if (signature.RemainingBytes == 0)
            return null;

        SignatureTypeCode code = signature.ReadSignatureTypeCode();
        if (code != SignatureTypeCode.TypeHandle)
        {
            if (code == SignatureTypeCode.Pointer && signature.RemainingBytes > 0)
            {
                SignatureTypeCode pointed = signature.ReadSignatureTypeCode();
                if (pointed == SignatureTypeCode.TypeHandle)
                {
                    if (image.ResolveLocalType(signature.ReadTypeHandle()) is { } pointee &&
                        IsBasedOn(image.Reader, pointee, "ValueType") &&
                        FullName(image.Reader, pointee) + "*" is SecurityAttributesPointer or OverlappedPointer)
                        return FullName(image.Reader, pointee) + "*";
                    return null;
                }

                if (pointed == SignatureTypeCode.Char)
                    return "char*";
                if (Scalar(pointed) is { } scalarPointer)
                    return scalarPointer + "*";
            }

            // Stop decoding after an unsupported type. Its payload may contain more type codes.
            string? scalar = Scalar(code);
            if (scalar is null)
                signature.Offset = signature.Length;
            return scalar;
        }

        if (image.ResolveLocalType(signature.ReadTypeHandle()) is not { } type)
            return null;

        MetadataReader reader = image.Reader;
        if (IsBasedOn(reader, type, "Enum"))
            return EnumStorage(reader, type);

        string fullName = FullName(reader, type);
        if (allowCallback && fullName == "Windows.Win32.UI.WindowsAndMessaging.WNDENUMPROC")
            return ReadNativeCallback(image, type);

        string? alias = fullName switch
        {
            "Windows.Win32.Foundation.BOOL" => "BOOL",
            "Windows.Win32.Foundation.HANDLE" => "HANDLE",
            "Windows.Win32.Foundation.HWND" => "HWND",
            "Windows.Win32.Foundation.LPARAM" => "LPARAM",
            "Windows.Win32.Foundation.PWSTR" => "PWSTR",
            _ => null,
        };
        if (alias is null || (type.Attributes & TypeAttributes.LayoutMask) != TypeAttributes.SequentialLayout ||
            !IsBasedOn(reader, type, "ValueType") || !type.GetLayout().IsDefault)
            return null;

        var fields = type.GetFields().Select(reader.GetFieldDefinition)
            .Where(field => (field.Attributes & FieldAttributes.Static) == 0).Take(2).ToArray();
        if (fields.Length != 1)
            return null;

        BlobReader storage = reader.GetBlobReader(fields[0].Signature);
        if (storage.ReadSignatureHeader().Kind != SignatureKind.Field)
            return null;

        SignatureTypeCode underlying = storage.ReadSignatureTypeCode();
        bool matches = alias switch
        {
            "BOOL" => underlying == SignatureTypeCode.Int32,
            "HANDLE" or "HWND" => underlying == SignatureTypeCode.IntPtr ||
                (underlying == SignatureTypeCode.Pointer && storage.ReadSignatureTypeCode() == SignatureTypeCode.Void),
            "LPARAM" => underlying == SignatureTypeCode.IntPtr,
            "PWSTR" => underlying == SignatureTypeCode.Pointer && storage.ReadSignatureTypeCode() == SignatureTypeCode.Char,
            _ => false,
        };
        if (!matches || storage.RemainingBytes != 0)
            return null;
        return alias is "HWND" or "LPARAM" ? "intptr" : alias;
    }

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

    // A pointer to a type that other code defines. Its name says nothing, even if it looks like one of the codes here.
    private const string UnknownPointer = "?*";
    private const string DefaultArray = "default array";

    /// <param name="Type">A code for the storage, such as u4, intptr or u4*. Null if HAIRS does not know the type.</param>
    /// <param name="Pointee">What a pointer leads to, if other code defines it.</param>
    private sealed record Slot(string? Type, string? Marshalling, TypeSyntax? Pointee = null,
        TypeSyntax? Syntax = null, bool HasAttributes = false)
    {
        internal string? Shown => Pointee is null ? Type : DeclarationFacts.Join(Pointee) + "*";
    }

    private sealed record ManagedImport(string Library, string EntryPoint, bool ExactSpelling, string Convention,
        bool SetLastError, Slot Return, Slot[] Parameters);

    private static ManagedImport? ReadImport(MethodDeclarationSyntax method, out string? problem)
    {
        var attributes = method.AttributeLists.Where(list => list.Target is null)
            .SelectMany(list => list.Attributes).ToArray();
        if (attributes.Any(candidate => DeclarationFacts.AttributeName(candidate) == "LibraryImport"))
            return Unsupported("LibraryImport cannot be compared yet.", out problem);
        if (method is not { Body: null, ExpressionBody: null, TypeParameterList: null } ||
            !method.Modifiers.Any(SyntaxKind.StaticKeyword) || !method.Modifiers.Any(SyntaxKind.ExternKeyword) ||
            attributes.FirstOrDefault(candidate => DeclarationFacts.AttributeName(candidate) == "DllImport") is not { } attribute)
            return Unsupported("Only a static extern method with a DllImport attribute can be compared.", out problem);
        if (!AttributeName(attribute, "DllImport"))
            return Unsupported($"DllImport has to be written as {Interop}DllImport.", out problem);
        if (attributes.FirstOrDefault(candidate => candidate != attribute) is { } other)
            return Unsupported($"The attribute {DeclarationFacts.Quote(other.Name)} cannot be compared yet.", out problem);
        if (attribute.ArgumentList?.Arguments is not { Count: > 0 } arguments ||
            arguments[0] is not { NameEquals: null, NameColon: null } ||
            arguments[0].Expression is not LiteralExpressionSyntax library || !library.IsKind(SyntaxKind.StringLiteralExpression))
            return Unsupported("The library name has to be a string literal.", out problem);

        string entryPoint = method.Identifier.ValueText;
        string convention = "StdCall";
        bool lastError = false;
        bool exactSpelling = false;
        var options = new HashSet<string>(StringComparer.Ordinal);
        foreach (AttributeArgumentSyntax argument in arguments.Skip(1))
        {
            if (argument.NameEquals?.Name.Identifier.ValueText is not { } name || !options.Add(name))
                return Unsupported("The arguments of DllImport cannot be read.", out problem);

            switch (name, argument.Expression)
            {
                case ("EntryPoint", LiteralExpressionSyntax text) when text.IsKind(SyntaxKind.StringLiteralExpression):
                    entryPoint = text.Token.ValueText;
                    break;
                case ("CallingConvention", var value) when EnumMember(value, "CallingConvention") is
                    "Winapi" or "StdCall" or "Cdecl" or "ThisCall" or "FastCall":
                    convention = EnumMember(value, "CallingConvention")!;
                    if (convention == "Winapi")
                        convention = "StdCall";
                    break;
                case ("SetLastError", var value) when IsBoolean(value):
                    lastError = value.IsKind(SyntaxKind.TrueLiteralExpression);
                    break;
                case ("ExactSpelling", var value) when IsBoolean(value):
                    exactSpelling = value.IsKind(SyntaxKind.TrueLiteralExpression);
                    break;
                case ("PreserveSig", var value) when value.IsKind(SyntaxKind.TrueLiteralExpression):
                    break;
                default:
                    return Unsupported($"The DllImport argument {DeclarationFacts.Quote(argument)} cannot be compared yet.", out problem);
            }
        }

        var returns = method.AttributeLists.Where(list => list.Target?.Identifier.ValueText == "return");
        if (method.AttributeLists.FirstOrDefault(list => list.Target is not null && list.Target.Identifier.ValueText != "return") is { } target)
            return Unsupported($"The attribute {DeclarationFacts.Quote(target)} cannot be compared yet.", out problem);

        problem = null;
        return new ManagedImport(library.Token.ValueText, entryPoint, exactSpelling, convention, lastError,
            ReadSlot(method.ReturnType, returns),
            method.ParameterList.Parameters.Select(parameter =>
                parameter.Modifiers.Count == 0 && parameter.Default is null
                    ? ReadSlot(parameter.Type, parameter.AttributeLists)
                    : new Slot(null, null)).ToArray());

        static ManagedImport? Unsupported(string reason, out string? problem)
        {
            problem = reason;
            return null;
        }
    }

    private static Slot ReadSlot(TypeSyntax? type, IEnumerable<AttributeListSyntax> lists)
    {
        type = type is null ? null : DeclarationFacts.WithoutAnnotation(type);
        string? scalar = type switch
        {
            FunctionPointerTypeSyntax callback => ReadManagedCallback(callback),
            ArrayTypeSyntax { ElementType: PredefinedTypeSyntax element, RankSpecifiers: [var rank] }
                when element.Keyword.IsKind(SyntaxKind.ByteKeyword) && rank.Rank == 1 => "u1[]",
            PointerTypeSyntax pointer when pointer.ElementType.IsKind(SyntaxKind.PredefinedType) &&
                pointer.ElementType.ToString() == "char" => "char*",
            PointerTypeSyntax pointer when Scalar(pointer.ElementType) is { } pointed and not ("bool" or "string") => pointed + "*",
            _ => Scalar(type),
        };
        var attributes = lists.SelectMany(list => list.Attributes).ToArray();
        TypeSyntax? pointee = null;
        if (scalar is null && type is PointerTypeSyntax { ElementType: NameSyntax named })
        {
            scalar = UnknownPointer;
            pointee = named;
        }

        string? marshalling = attributes switch
        {
            // What .NET does without an attribute. A CharSet would change it for text, and is not supported here.
            [] when scalar is not null => scalar switch { "bool" => "Bool", "string" => "LPStr", _ => "blittable" },
            [var attribute] when AttributeName(attribute, "MarshalAs") &&
                attribute.ArgumentList?.Arguments is [{ NameEquals: null, NameColon: null } argument] =>
                EnumMember(argument.Expression, "UnmanagedType"),
            _ => null,
        };
        if (scalar == "u1[]")
            marshalling = ReadByteArrayMarshalling(attributes);
        return new Slot(scalar, marshalling, pointee, type, attributes.Length != 0);
    }

    private static string? Scalar(TypeSyntax? type) => type?.WithoutTrivia().ToString() switch
    {
        "void" => "void",
        "bool" or "global::System.Boolean" => "bool",
        "string" or "global::System.String" => "string",
        "sbyte" or "global::System.SByte" => "i1",
        "byte" or "global::System.Byte" => "u1",
        "short" or "global::System.Int16" => "i2",
        "ushort" or "global::System.UInt16" => "u2",
        "int" or "global::System.Int32" => "i4",
        "uint" or "global::System.UInt32" => "u4",
        "long" or "global::System.Int64" => "i8",
        "ulong" or "global::System.UInt64" => "u8",
        "nint" or "global::System.IntPtr" => "intptr",
        "nuint" or "global::System.UIntPtr" => "uintptr",
        "float" or "global::System.Single" => "r4",
        "double" or "global::System.Double" => "r8",
        _ => null,
    };

    private static bool AttributeName(AttributeSyntax attribute, string name) =>
        attribute.Name.WithoutTrivia().ToString() is { } actual &&
        (actual == Interop + name || actual == Interop + name + "Attribute");

    private static string? EnumMember(ExpressionSyntax value, string type) =>
        value is MemberAccessExpressionSyntax member && member.Expression.WithoutTrivia().ToString() == Interop + type
            ? member.Name.Identifier.ValueText : null;

    private static bool IsBoolean(ExpressionSyntax value) =>
        value.IsKind(SyntaxKind.TrueLiteralExpression) || value.IsKind(SyntaxKind.FalseLiteralExpression);

    private static string BooleanText(bool value) => value ? "true" : "false";
}

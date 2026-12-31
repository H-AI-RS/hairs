// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private static BlobReader? AttributeValue(MetadataReader reader, IEnumerable<CustomAttributeHandle> attributes,
        string @namespace, string name)
    {
        BlobReader? value = null;
        foreach (CustomAttributeHandle handle in attributes)
        {
            CustomAttribute attr = reader.GetCustomAttribute(handle);
            EntityHandle type = attr.Constructor.Kind switch
            {
                HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)attr.Constructor).GetDeclaringType(),
                HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent,
                _ => default
            };
            (StringHandle ns, StringHandle label) = type.Kind switch
            {
                HandleKind.TypeDefinition => (reader.GetTypeDefinition((TypeDefinitionHandle)type).Namespace,
                    reader.GetTypeDefinition((TypeDefinitionHandle)type).Name),
                HandleKind.TypeReference => (reader.GetTypeReference((TypeReferenceHandle)type).Namespace,
                    reader.GetTypeReference((TypeReferenceHandle)type).Name),
                _ => default
            };
            if (ns.IsNil || !reader.StringComparer.Equals(ns, @namespace) || !reader.StringComparer.Equals(label, name))
                continue;
            BlobReader blob = reader.GetBlobReader(attr.Value);
            if (value is not null || blob.ReadUInt16() != 1)
                return null;
            value = blob;
        }
        return value;
    }

    private static string? ReadReleaseMethod(MetadataReader reader, IEnumerable<Parameter> parameters)
    {
        if (AttributeValue(reader, parameters.SelectMany(parameter => parameter.GetCustomAttributes()),
            "Windows.Win32.Foundation.Metadata", "RAIIFreeAttribute") is not { } value)
            return null;
        string? release = value.ReadSerializedString();
        return value.ReadUInt16() == 0 && value.RemainingBytes == 0 ? release : null;
    }

    private static int? ReadByteCountIndex(MetadataReader reader, IEnumerable<Parameter> parameters)
    {
        if (AttributeValue(reader, parameters.SelectMany(parameter => parameter.GetCustomAttributes()),
            "Windows.Win32.Foundation.Metadata", "MemorySizeAttribute") is not { } value ||
            value.ReadUInt16() != 1 || value.ReadByte() != 0x53 ||
            value.ReadSerializationTypeCode() != SerializationTypeCode.Int16 ||
            value.ReadSerializedString() != "BytesParamIndex")
            return null;
        int index = value.ReadInt16();
        return index >= 0 && value.RemainingBytes == 0 ? index : null;
    }

    private static string ByteArrayMarshalling(string direction, string subtype, int index) =>
        FormattableString.Invariant($"LPArray({direction}, {subtype}, SizeParamIndex={index})");

    private static string? ReadByteArrayMarshalling(AttributeSyntax[] attributes)
    {
        var marshalling = attributes.Where(attribute => AttributeName(attribute, "MarshalAs")).Take(2).ToArray();
        if (marshalling is not [var marshal] || marshal.ArgumentList?.Arguments is not [var kind, _, _] || kind.NameEquals is not null ||
            EnumMember(kind.Expression, "UnmanagedType") != "LPArray" ||
            attributes.Any(attribute => attribute != marshal && !AttributeName(attribute, "In") && !AttributeName(attribute, "Out")))
            return attributes.Length == 0 ? DefaultArray : null;
        var options = marshal.ArgumentList.Arguments.Skip(1).ToArray();
        if (options.FirstOrDefault(arg => arg.NameEquals?.Name.Identifier.ValueText == "ArraySubType") is not { } subtype ||
            EnumMember(subtype.Expression, "UnmanagedType") is not { } element ||
            options.FirstOrDefault(arg => arg.NameEquals?.Name.Identifier.ValueText == "SizeParamIndex")?.Expression
                is not LiteralExpressionSyntax { Token.Value: int index })
            return null;
        string direction = (attributes.Any(attribute => AttributeName(attribute, "In")),
            attributes.Any(attribute => AttributeName(attribute, "Out"))) switch
        {
            (true, false) => "In",
            (false, true) => "Out",
            (true, true) => "In, Out",
            _ => "implicit"
        };
        return ByteArrayMarshalling(direction, element, index);
    }

    private static string? ReadNativeCallback(MetadataImage image, TypeDefinition callback)
    {
        MetadataReader reader = image.Reader;
        if (!IsBasedOn(reader, callback, "MulticastDelegate") ||
            AttributeValue(reader, callback.GetCustomAttributes(), "System.Runtime.InteropServices",
                "UnmanagedFunctionPointerAttribute") is not { } attribute)
            return null;
        string? convention = attribute.ReadInt32() switch { 1 or 3 => "Stdcall", 2 => "Cdecl", _ => null };
        if (convention is null || attribute.ReadUInt16() != 0 || attribute.RemainingBytes != 0)
            return null;

        var methods = callback.GetMethods().Select(reader.GetMethodDefinition)
            .Where(method => reader.StringComparer.Equals(method.Name, "Invoke")).Take(2).ToArray();
        if (methods is not [var invoke])
            return null;
        BlobReader blob = reader.GetBlobReader(invoke.Signature);
        SignatureHeader header = blob.ReadSignatureHeader();
        if (header.Kind != SignatureKind.Method || header.CallingConvention != SignatureCallingConvention.Default ||
            !header.IsInstance || header.IsGeneric)
            return null;
        int count = blob.ReadCompressedInteger();
        if (count < 0 || count >= blob.RemainingBytes)
            return null;
        string? result = NativeType(image, ref blob, allowCallback: false);
        var parameters = new string?[count];
        for (int i = 0; i < parameters.Length; i++)
            parameters[i] = NativeType(image, ref blob, allowCallback: false);
        return blob.RemainingBytes == 0 ? CallbackSignature(convention, result == "BOOL" ? "i4" : result, parameters) : null;
    }

    private static string? ReadManagedCallback(FunctionPointerTypeSyntax callback)
    {
        if (callback.CallingConvention is not { ManagedOrUnmanagedKeyword.RawKind: (int)SyntaxKind.UnmanagedKeyword,
            UnmanagedCallingConventionList.CallingConventions: [var convention] } ||
            callback.ParameterList.Parameters.Any(parameter => parameter.Modifiers.Count != 0))
            return null;
        var types = callback.ParameterList.Parameters.Select(parameter => Scalar(parameter.Type)).ToArray();
        return types.Length == 0 ? null : CallbackSignature(convention.Name.ValueText, types[^1], types[..^1]);
    }

    private static string? CallbackSignature(string convention, string? result, string?[] parameters) =>
        result is null || parameters.Any(parameter => parameter is null)
            ? null : $"unmanaged[{convention}]({string.Join(", ", parameters)}) -> {result}";

    private string? ReadSafeHandleRelease(LayoutProject? project, NameSyntax type, out string? problem)
    {
        problem = project?.References.Problem;
        if (project is null || project.TreeFor(type.SyntaxTree.FilePath) != type.SyntaxTree ||
            CompileLayout(project, new HashSet<string>(StringComparer.OrdinalIgnoreCase), out problem) is not { } layout)
            return null;

        problem = $"The class {type.WithoutTrivia()} cannot be compared. It has to be sealed, derive from SafeHandleMinusOneIsInvalid, " +
            "pass true to its base constructor, and release the handle with a single call to an import from kernel32.dll.";
        SemanticModel model = layout.Compilation.GetSemanticModel(type.SyntaxTree);
        if (model.GetTypeInfo(type).Type is not INamedTypeSymbol handle ||
            handle.BaseType?.ToDisplayString() != "Microsoft.Win32.SafeHandles.SafeHandleMinusOneIsInvalid" ||
            !handle.IsSealed || handle.InstanceConstructors is not [var constructor] ||
            constructor.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is not ConstructorDeclarationSyntax
            {
                ParameterList.Parameters.Count: 0,
                Initializer.ArgumentList.Arguments: [var owns],
                Body.Statements.Count: 0
            } || !owns.Expression.IsKind(SyntaxKind.TrueLiteralExpression))
            return null;

        if (handle.GetMembers("ReleaseHandle").OfType<IMethodSymbol>().SingleOrDefault(method => method.IsOverride) is not { } release ||
            release.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is not MethodDeclarationSyntax
            {
                ExpressionBody.Expression: InvocationExpressionSyntax invocation
            } || invocation.ArgumentList.Arguments is not [var argument])
            return null;

        if (!layout.Compilation.ContainsSyntaxTree(invocation.SyntaxTree))
            return null;
        SemanticModel releaseModel = layout.Compilation.GetSemanticModel(invocation.SyntaxTree);
        if (releaseModel.GetSymbolInfo(argument.Expression).Symbol is not IFieldSymbol { Name: "handle" } field ||
            field.ContainingType.ToDisplayString() != "System.Runtime.InteropServices.SafeHandle" ||
            releaseModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol target ||
            target.DeclaringSyntaxReferences.SingleOrDefault()?.GetSyntax() is not MethodDeclarationSyntax declaration ||
            ReadImport(declaration, out _) is not { Convention: "StdCall", Return: { Type: "bool", Marshalling: "Bool" },
                Parameters: [{ Type: "intptr", Marshalling: "blittable" }] } releaseImport ||
            !IsLibrary("kernel32.dll", releaseImport.Library))
            return null;
        problem = project.DoubtAbout(handle) ?? project.DoubtAbout(target);
        return problem is null ? releaseImport.EntryPoint : null;
    }
}

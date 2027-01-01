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

    // The function with which a class releases its handle. Null if HAIRS cannot tell it.
    private static string? ReadSafeHandleRelease(LayoutProject project, INamedTypeSymbol handle, Compilation compilation, out string? problem)
    {
        problem = $"The class {handle.Name} cannot be compared. It has to be sealed, derive from SafeHandleMinusOneIsInvalid, " +
            "pass true to its base constructor, and release the handle with a single call to an import from kernel32.dll.";
        if (handle.BaseType?.ToDisplayString() != "Microsoft.Win32.SafeHandles.SafeHandleMinusOneIsInvalid" ||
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
            } || invocation.ArgumentList.Arguments is not [var argument] || !compilation.ContainsSyntaxTree(invocation.SyntaxTree))
            return null;

        SemanticModel model = compilation.GetSemanticModel(invocation.SyntaxTree);
        if (model.GetSymbolInfo(argument.Expression).Symbol is not IFieldSymbol { Name: "handle" } field ||
            field.ContainingType.ToDisplayString() != "System.Runtime.InteropServices.SafeHandle" ||
            model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol { Parameters: [{ RefKind: RefKind.None } parameter] } target ||
            ReadFunction(target, out _) is not { Convention: "StdCall" } import || !IsLibrary("kernel32.dll", import.Library) ||
            ManagedType(target.ReturnType, target.GetReturnTypeAttributes(), import.Marshalling) is not AbiNumber { Name: "BOOL", IsConverted: true } ||
            ManagedType(parameter.Type, parameter.GetAttributes(), import.Marshalling) is not AbiNumber { Code: "intptr" })
            return null;
        problem = project.DoubtAbout(handle) ?? project.DoubtAbout(target);
        return problem is null ? import.Names[0] : null;
    }
}

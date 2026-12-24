using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace WeakEnemiesIgnoreYou.Tests;

internal sealed record ParameterData(string Name, string Type);

internal sealed record MethodData(
    string DeclaringType,
    string Name,
    string ReturnType,
    IReadOnlyList<ParameterData> Parameters,
    MethodAttributes Attributes,
    int RelativeVirtualAddress
)
{
    public override string ToString()
    {
        return $"{ReturnType} {Name}({string.Join(", ", Parameters.Select(p => $"{p.Type} {p.Name}"))})";
    }
}

internal sealed record FieldData(string Name, string Type, FieldAttributes Attributes);

internal sealed record TypeData(
    string FullName,
    string BaseType,
    TypeAttributes Attributes,
    IReadOnlyList<MethodData> Methods,
    IReadOnlyList<FieldData> Fields
);

internal sealed record HarmonyPatchData(string PatchType, string DeclaringType, string MethodName);

internal sealed record AssemblyReferenceData(
    string Name,
    string Version,
    string Culture,
    string PublicKeyToken
);

internal sealed record PluginAttributeData(
    string TypeName,
    string BaseType,
    string Guid,
    string Name,
    string Version
);

internal sealed record AssemblyIdentityData(string Name, string Version);

internal sealed record IlInstruction(
    int Offset,
    string OpCode,
    string Operand,
    int? IntValue = null,
    string StringValue = null,
    string TargetType = null,
    string TargetMember = null,
    double? FloatValue = null
);

/// <summary>
/// Reads .NET metadata and IL bytes without loading or executing the assembly,
/// so the game DLL (which needs Unity at runtime) and the mod DLL can both be
/// inspected from a plain command line test process.
/// </summary>
internal sealed class AssemblyMetadata : IDisposable
{
    private readonly FileStream _stream;
    private readonly PEReader _pe;
    private readonly MetadataReader _reader;
    private readonly TypeNameProvider _provider = new TypeNameProvider();
    private readonly Dictionary<string, TypeDefinitionHandle> _types =
        new Dictionary<string, TypeDefinitionHandle>();

    public AssemblyMetadata(string path)
    {
        Path = path;
        _stream = File.OpenRead(path);
        _pe = new PEReader(_stream);
        _reader = _pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in _reader.TypeDefinitions)
            _types[GetTypeFullName(handle)] = handle;
    }

    public string Path { get; }

    public bool HasType(string fullName)
    {
        return _types.ContainsKey(fullName);
    }

    public TypeData GetType(string fullName)
    {
        if (!_types.TryGetValue(fullName, out TypeDefinitionHandle handle))
            throw new InvalidOperationException($"Type '{fullName}' not found in {Path}.");
        return BuildTypeData(handle);
    }

    public IEnumerable<string> AllTypeNames()
    {
        return _types.Keys;
    }

    /// <summary>
    /// Returns the simple name and version declared by this assembly.
    /// </summary>
    public AssemblyIdentityData GetAssemblyIdentity()
    {
        AssemblyDefinition definition = _reader.GetAssemblyDefinition();
        return new AssemblyIdentityData(
            _reader.GetString(definition.Name),
            definition.Version?.ToString() ?? ""
        );
    }

    /// <summary>
    /// Returns the assembly references declared by this assembly, without
    /// loading it.
    /// </summary>
    /// <summary>
    /// Returns the names of all manifest resources declared by this assembly.
    /// </summary>
    public IReadOnlyList<string> GetManifestResourceNames()
    {
        List<string> names = new List<string>();
        foreach (ManifestResourceHandle handle in _reader.ManifestResources)
        {
            ManifestResource resource = _reader.GetManifestResource(handle);
            names.Add(_reader.GetString(resource.Name));
        }
        return names;
    }

    public IReadOnlyList<AssemblyReferenceData> GetAssemblyReferences()
    {
        List<AssemblyReferenceData> result = new List<AssemblyReferenceData>();
        foreach (AssemblyReferenceHandle handle in _reader.AssemblyReferences)
        {
            AssemblyReference reference = _reader.GetAssemblyReference(handle);
            string culture = _reader.GetString(reference.Culture);
            string token = reference.PublicKeyOrToken.IsNil
                ? ""
                : string.Concat(
                    _reader.GetBlobBytes(reference.PublicKeyOrToken).Select(b => b.ToString("x2"))
                );
            result.Add(
                new AssemblyReferenceData(
                    _reader.GetString(reference.Name),
                    reference.Version?.ToString() ?? "",
                    culture,
                    token
                )
            );
        }
        return result;
    }

    /// <summary>
    /// Scans every type of this assembly for a BepInEx BepInPlugin attribute
    /// and decodes its GUID, name and version.
    /// </summary>
    public IReadOnlyList<PluginAttributeData> GetAllBepInPluginAttributes()
    {
        List<PluginAttributeData> result = new List<PluginAttributeData>();
        foreach (KeyValuePair<string, TypeDefinitionHandle> entry in _types)
        {
            TypeDefinition type = _reader.GetTypeDefinition(entry.Value);
            string baseType = type.BaseType.IsNil ? null : DecodeHandleType(type.BaseType);
            foreach (CustomAttributeHandle attributeHandle in type.GetCustomAttributes())
            {
                CustomAttribute attribute = _reader.GetCustomAttribute(attributeHandle);
                string attributeType = GetCustomAttributeTypeName(attribute);
                if (
                    attributeType != "BepInEx.BepInPlugin"
                    && attributeType != "BepInEx.BepInPluginAttribute"
                )
                    continue;

                CustomAttributeValue<string> value = attribute.DecodeValue(_provider);
                List<string> fixedValues = value
                    .FixedArguments.Select(argument => argument.Value as string ?? "")
                    .ToList();
                result.Add(
                    new PluginAttributeData(
                        entry.Key,
                        baseType,
                        fixedValues.Count > 0 ? fixedValues[0] : null,
                        fixedValues.Count > 1 ? fixedValues[1] : null,
                        fixedValues.Count > 2 ? fixedValues[2] : null
                    )
                );
            }
        }
        return result;
    }

    private string GetTypeFullName(TypeDefinitionHandle handle)
    {
        TypeDefinition type = _reader.GetTypeDefinition(handle);
        string name = _reader.GetString(type.Name);
        string ns = _reader.GetString(type.Namespace);
        TypeDefinitionHandle declaring = type.GetDeclaringType();
        if (!declaring.IsNil)
            return GetTypeFullName(declaring) + "/" + name;
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    private TypeData BuildTypeData(TypeDefinitionHandle handle)
    {
        TypeDefinition type = _reader.GetTypeDefinition(handle);
        string fullName = GetTypeFullName(handle);
        string baseType = type.BaseType.IsNil ? null : DecodeHandleType(type.BaseType);

        List<MethodData> methods = new List<MethodData>();
        foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
        {
            MethodDefinition method = _reader.GetMethodDefinition(methodHandle);
            MethodSignature<string> signature = method.DecodeSignature(_provider, null);

            Dictionary<int, string> parameterNames = new Dictionary<int, string>();
            foreach (ParameterHandle parameterHandle in method.GetParameters())
            {
                Parameter parameter = _reader.GetParameter(parameterHandle);
                parameterNames[parameter.SequenceNumber] = _reader.GetString(parameter.Name);
            }

            List<ParameterData> parameters = new List<ParameterData>();
            for (int i = 0; i < signature.ParameterTypes.Length; i++)
            {
                string parameterName = parameterNames.TryGetValue(i + 1, out string stored)
                    ? stored
                    : $"arg{i}";
                parameters.Add(new ParameterData(parameterName, signature.ParameterTypes[i]));
            }

            methods.Add(
                new MethodData(
                    fullName,
                    _reader.GetString(method.Name),
                    signature.ReturnType,
                    parameters,
                    method.Attributes,
                    method.RelativeVirtualAddress
                )
            );
        }

        List<FieldData> fields = new List<FieldData>();
        foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
        {
            FieldDefinition field = _reader.GetFieldDefinition(fieldHandle);
            fields.Add(
                new FieldData(
                    _reader.GetString(field.Name),
                    field.DecodeSignature(_provider, null),
                    field.Attributes
                )
            );
        }

        return new TypeData(fullName, baseType, type.Attributes, methods, fields);
    }

    private string DecodeHandleType(EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return _provider.GetTypeFromDefinition(_reader, (TypeDefinitionHandle)handle, 0);
            case HandleKind.TypeReference:
                return _provider.GetTypeFromReference(_reader, (TypeReferenceHandle)handle, 0);
            case HandleKind.TypeSpecification:
                return _provider.GetTypeFromSpecification(
                    _reader,
                    null,
                    (TypeSpecificationHandle)handle,
                    0
                );
            default:
                return handle.Kind.ToString();
        }
    }

    /// <summary>
    /// Returns every HarmonyPatch attribute found on the types of this
    /// assembly, decoded from the custom attribute blob.
    /// </summary>
    public IReadOnlyList<HarmonyPatchData> GetAllHarmonyPatches()
    {
        List<HarmonyPatchData> result = new List<HarmonyPatchData>();
        foreach (KeyValuePair<string, TypeDefinitionHandle> entry in _types)
        {
            TypeDefinition type = _reader.GetTypeDefinition(entry.Value);
            foreach (CustomAttributeHandle attributeHandle in type.GetCustomAttributes())
            {
                CustomAttribute attribute = _reader.GetCustomAttribute(attributeHandle);
                string attributeType = GetCustomAttributeTypeName(attribute);
                if (
                    attributeType != "HarmonyLib.HarmonyPatch"
                    && attributeType != "HarmonyLib.HarmonyPatchAttribute"
                )
                    continue;

                string declaringType = null;
                string methodName = null;
                try
                {
                    CustomAttributeValue<string> value = attribute.DecodeValue(_provider);
                    foreach (CustomAttributeTypedArgument<string> argument in value.FixedArguments)
                    {
                        if (argument.Type == "System.Type")
                        {
                            declaringType = ExtractTypeName(argument.Value as string);
                        }
                        else if (argument.Value is string text)
                        {
                            if (declaringType == null && methodName == null)
                                declaringType = ExtractTypeName(text);
                            else if (methodName == null)
                                methodName = text;
                        }
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"Cannot decode HarmonyPatch attribute on {entry.Key}: {ex.Message}"
                    );
                }

                result.Add(new HarmonyPatchData(entry.Key, declaringType, methodName));
            }
        }
        return result;
    }

    private static string ExtractTypeName(string serialized)
    {
        if (serialized == null)
            return null;
        int comma = serialized.IndexOf(',');
        string name = comma >= 0 ? serialized.Substring(0, comma) : serialized;
        return name.Trim().Replace('+', '/');
    }

    private string GetCustomAttributeTypeName(CustomAttribute attribute)
    {
        EntityHandle constructor = attribute.Constructor;
        if (constructor.Kind == HandleKind.MemberReference)
        {
            MemberReference reference = _reader.GetMemberReference(
                (MemberReferenceHandle)constructor
            );
            return DecodeHandleType(reference.Parent);
        }
        if (constructor.Kind == HandleKind.MethodDefinition)
        {
            MethodDefinition method = _reader.GetMethodDefinition(
                (MethodDefinitionHandle)constructor
            );
            return GetTypeFullName(method.GetDeclaringType());
        }
        return string.Empty;
    }

    /// <summary>
    /// Returns the IL bytes of a method declared on a type. Throws when the
    /// method does not exist.
    /// </summary>
    public byte[] GetIlBytes(string typeFullName, string methodName, int parameterCount = -1)
    {
        MethodData method = GetType(typeFullName)
            .Methods.FirstOrDefault(m =>
                m.Name == methodName && (parameterCount < 0 || m.Parameters.Count == parameterCount)
            );
        if (method == null)
            throw new InvalidOperationException($"Method {typeFullName}.{methodName} not found.");
        if (method.RelativeVirtualAddress == 0)
            return Array.Empty<byte>();
        return _pe.GetMethodBody(method.RelativeVirtualAddress).GetILContent().ToArray();
    }

    private bool TryResolveToken(int token, out string declaringType, out string memberName)
    {
        declaringType = null;
        memberName = null;
        try
        {
            EntityHandle handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind == HandleKind.MemberReference)
            {
                MemberReference reference = _reader.GetMemberReference(
                    (MemberReferenceHandle)handle
                );
                declaringType = DecodeHandleType(reference.Parent);
                memberName = _reader.GetString(reference.Name);
                return true;
            }
            if (handle.Kind == HandleKind.MethodDefinition)
            {
                MethodDefinition method = _reader.GetMethodDefinition(
                    (MethodDefinitionHandle)handle
                );
                declaringType = GetTypeFullName(method.GetDeclaringType());
                memberName = _reader.GetString(method.Name);
                return true;
            }
            if (handle.Kind == HandleKind.FieldDefinition)
            {
                FieldDefinition field = _reader.GetFieldDefinition((FieldDefinitionHandle)handle);
                declaringType = GetTypeFullName(field.GetDeclaringType());
                memberName = _reader.GetString(field.Name);
                return true;
            }
            if (
                handle.Kind == HandleKind.TypeDefinition
                || handle.Kind == HandleKind.TypeReference
                || handle.Kind == HandleKind.TypeSpecification
            )
            {
                declaringType = ResolveTypeToken(token);
                return declaringType != null;
            }
            if (handle.Kind == HandleKind.MethodSpecification)
            {
                MethodSpecification specification = _reader.GetMethodSpecification(
                    (MethodSpecificationHandle)handle
                );
                if (specification.Method.Kind == HandleKind.MemberReference)
                {
                    MemberReference reference = _reader.GetMemberReference(
                        (MemberReferenceHandle)specification.Method
                    );
                    declaringType = DecodeHandleType(reference.Parent);
                    memberName = _reader.GetString(reference.Name);
                    return true;
                }
                if (specification.Method.Kind == HandleKind.MethodDefinition)
                {
                    MethodDefinition method = _reader.GetMethodDefinition(
                        (MethodDefinitionHandle)specification.Method
                    );
                    declaringType = GetTypeFullName(method.GetDeclaringType());
                    memberName = _reader.GetString(method.Name);
                    return true;
                }
            }
        }
        catch (BadImageFormatException) { }
        catch (ArgumentOutOfRangeException) { }
        return false;
    }

    private static readonly Dictionary<ushort, OpCode> OpCodeMap = BuildOpCodeMap();

    private static Dictionary<ushort, OpCode> BuildOpCodeMap()
    {
        Dictionary<ushort, OpCode> map = new Dictionary<ushort, OpCode>();
        foreach (
            FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        )
        {
            if (field.GetValue(null) is OpCode op)
                map[(ushort)op.Value] = op;
        }
        return map;
    }

    private static int ReadInt32(byte[] bytes, int offset)
    {
        return BitConverter.ToInt32(bytes, offset);
    }

    /// <summary>
    /// Decodes the IL of a method into instructions with resolved call targets,
    /// field names, string literals and integer constants. Used to verify the
    /// actual hook code and configuration defaults stored in the mod DLL.
    /// </summary>
    public IReadOnlyList<IlInstruction> DecodeIl(
        string typeFullName,
        string methodName,
        int parameterCount = -1
    )
    {
        byte[] il = GetIlBytes(typeFullName, methodName, parameterCount);
        List<IlInstruction> result = new List<IlInstruction>();
        int position = 0;
        while (position < il.Length)
        {
            int offset = position;
            byte first = il[position++];
            ushort key;
            if (first == 0xFE)
            {
                if (position >= il.Length)
                    break;
                key = (ushort)(0xFE00 | il[position++]);
            }
            else
            {
                key = first;
            }

            if (!OpCodeMap.TryGetValue(key, out OpCode op))
            {
                result.Add(new IlInstruction(offset, $"unknown_{key:X4}", ""));
                break;
            }

            int? intValue = null;
            string stringValue = null;
            string targetType = null;
            string targetMember = null;
            string operand = "";
            double? floatValue = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                {
                    sbyte delta = (sbyte)il[position++];
                    operand = $"IL_{position + delta:X4}";
                    break;
                }
                case OperandType.InlineBrTarget:
                {
                    int delta = ReadInt32(il, position);
                    position += 4;
                    operand = $"IL_{position + delta:X4}";
                    break;
                }
                case OperandType.InlineI:
                {
                    int value = ReadInt32(il, position);
                    position += 4;
                    intValue = value;
                    operand = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case OperandType.ShortInlineI:
                {
                    if (op == OpCodes.Ldc_I4_S)
                    {
                        sbyte value = (sbyte)il[position++];
                        intValue = value;
                        operand = value.ToString(CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        byte value = il[position++];
                        intValue = value;
                        operand = value.ToString(CultureInfo.InvariantCulture);
                    }
                    break;
                }
                case OperandType.InlineI8:
                {
                    long value = BitConverter.ToInt64(il, position);
                    position += 8;
                    operand = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case OperandType.ShortInlineR:
                {
                    float value = BitConverter.ToSingle(il, position);
                    position += 4;
                    floatValue = value;
                    operand = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case OperandType.InlineR:
                {
                    double value = BitConverter.ToDouble(il, position);
                    position += 8;
                    floatValue = value;
                    operand = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case OperandType.ShortInlineVar:
                {
                    byte value = il[position++];
                    intValue = value;
                    operand = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case OperandType.InlineVar:
                {
                    ushort value = BitConverter.ToUInt16(il, position);
                    position += 2;
                    intValue = value;
                    operand = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case OperandType.InlineString:
                {
                    int token = ReadInt32(il, position);
                    position += 4;
                    try
                    {
                        stringValue = _reader.GetUserString(
                            MetadataTokens.UserStringHandle(token & 0xFFFFFF)
                        );
                    }
                    catch (BadImageFormatException) { }
                    operand = "\"" + stringValue + "\"";
                    break;
                }
                case OperandType.InlineSwitch:
                {
                    int count = ReadInt32(il, position);
                    position += 4;
                    int basePosition = position + count * 4;
                    List<string> targets = new List<string>();
                    for (int i = 0; i < count; i++)
                    {
                        int delta = ReadInt32(il, position);
                        position += 4;
                        targets.Add($"IL_{basePosition + delta:X4}");
                    }
                    operand = string.Join(", ", targets);
                    break;
                }
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                {
                    int token = ReadInt32(il, position);
                    position += 4;
                    if (TryResolveToken(token, out string declaring, out string member))
                    {
                        targetType = declaring;
                        targetMember = member;
                        operand = member == null ? declaring : declaring + "." + member;
                    }
                    else
                    {
                        operand = $"token 0x{token:X8}";
                    }
                    break;
                }
                case OperandType.InlineType:
                {
                    int token = ReadInt32(il, position);
                    position += 4;
                    string typeName = ResolveTypeToken(token);
                    targetType = typeName;
                    operand = typeName ?? $"token 0x{token:X8}";
                    break;
                }
                default:
                    operand = "<unhandled>";
                    break;
            }

            if (intValue == null && op.Name.StartsWith("ldc.i4."))
            {
                string suffix = op.Name.Substring("ldc.i4.".Length);
                intValue = suffix == "m1" ? -1 : int.Parse(suffix, CultureInfo.InvariantCulture);
                operand = intValue.Value.ToString(CultureInfo.InvariantCulture);
            }

            result.Add(
                new IlInstruction(
                    offset,
                    op.Name,
                    operand,
                    intValue,
                    stringValue,
                    targetType,
                    targetMember,
                    floatValue
                )
            );
        }
        return result;
    }

    private string ResolveTypeToken(int token)
    {
        try
        {
            EntityHandle handle = MetadataTokens.EntityHandle(token);
            switch (handle.Kind)
            {
                case HandleKind.TypeDefinition:
                    return GetTypeFullName((TypeDefinitionHandle)handle);
                case HandleKind.TypeReference:
                    return DecodeHandleType(handle);
                case HandleKind.TypeSpecification:
                    return DecodeHandleType(handle);
                default:
                    return null;
            }
        }
        catch (BadImageFormatException)
        {
            return null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Scans the IL bytes of a method for call-like opcodes (call, callvirt,
    /// ldftn, ldvirtftn) and field access, and returns the resolved targets.
    /// Used to check which method a call instruction really points to.
    /// </summary>
    public IReadOnlyList<(string Op, string DeclaringType, string Member)> FindReferenceOps(
        string typeFullName,
        string methodName,
        int parameterCount = -1
    )
    {
        byte[] il = GetIlBytes(typeFullName, methodName, parameterCount);
        List<(string, string, string)> result = new List<(string, string, string)>();
        for (int i = 0; i < il.Length; i++)
        {
            if (il[i] == 0xFE && i + 5 < il.Length && (il[i + 1] == 0x06 || il[i + 1] == 0x07))
            {
                int token = BitConverter.ToInt32(il, i + 2);
                if (TryResolveToken(token, out string declaring, out string member))
                    result.Add((il[i + 1] == 0x07 ? "ldvirtftn" : "ldftn", declaring, member));
                i += 5;
            }
            else if ((il[i] == 0x28 || il[i] == 0x6F) && i + 4 < il.Length)
            {
                int token = BitConverter.ToInt32(il, i + 1);
                if (TryResolveToken(token, out string declaring, out string member))
                    result.Add((il[i] == 0x28 ? "call" : "callvirt", declaring, member));
                i += 4;
            }
            else if (
                (il[i] == 0x7B || il[i] == 0x7C || il[i] == 0x7D || il[i] == 0x7E || il[i] == 0x80)
                && i + 4 < il.Length
            )
            {
                int token = BitConverter.ToInt32(il, i + 1);
                if (TryResolveToken(token, out string declaring, out string member))
                    result.Add(("field", declaring, member));
                i += 4;
            }
        }
        return result;
    }

    /// <summary>
    /// Lists member references (calls and fields) with the supplied name,
    /// including the decoded signature, to diagnose cross-assembly calls.
    /// </summary>
    public IEnumerable<string> FindMemberReferences(string memberName)
    {
        foreach (MemberReferenceHandle handle in _reader.MemberReferences)
        {
            MemberReference reference = _reader.GetMemberReference(handle);
            if (_reader.GetString(reference.Name) != memberName)
                continue;
            string parent = DecodeHandleType(reference.Parent);
            if (reference.GetKind() == MemberReferenceKind.Method)
            {
                MethodSignature<string> signature = reference.DecodeMethodSignature(
                    _provider,
                    null
                );
                yield return $"{parent}.{memberName}({string.Join(", ", signature.ParameterTypes)}) : {signature.ReturnType}";
            }
            else
            {
                yield return $"{parent}.{memberName} (field)";
            }
        }
    }

    public void Dispose()
    {
        _pe.Dispose();
        _stream.Dispose();
    }
}

internal sealed class TypeNameProvider
    : ISignatureTypeProvider<string, object>,
        ICustomAttributeTypeProvider<string>
{
    public string GetPrimitiveType(PrimitiveTypeCode typeCode)
    {
        return typeCode switch
        {
            PrimitiveTypeCode.Void => "void",
            PrimitiveTypeCode.Boolean => "bool",
            PrimitiveTypeCode.Char => "char",
            PrimitiveTypeCode.SByte => "sbyte",
            PrimitiveTypeCode.Byte => "byte",
            PrimitiveTypeCode.Int16 => "short",
            PrimitiveTypeCode.UInt16 => "ushort",
            PrimitiveTypeCode.Int32 => "int",
            PrimitiveTypeCode.UInt32 => "uint",
            PrimitiveTypeCode.Int64 => "long",
            PrimitiveTypeCode.UInt64 => "ulong",
            PrimitiveTypeCode.Single => "float",
            PrimitiveTypeCode.Double => "double",
            PrimitiveTypeCode.String => "string",
            PrimitiveTypeCode.IntPtr => "nint",
            PrimitiveTypeCode.UIntPtr => "nuint",
            PrimitiveTypeCode.Object => "object",
            PrimitiveTypeCode.TypedReference => "TypedReference",
            _ => typeCode.ToString(),
        };
    }

    public string GetTypeFromDefinition(
        MetadataReader reader,
        TypeDefinitionHandle handle,
        byte rawTypeKind
    )
    {
        TypeDefinition type = reader.GetTypeDefinition(handle);
        string name = reader.GetString(type.Name);
        string ns = reader.GetString(type.Namespace);
        TypeDefinitionHandle declaring = type.GetDeclaringType();
        if (!declaring.IsNil)
            return GetTypeFromDefinition(reader, declaring, rawTypeKind) + "/" + name;
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public string GetTypeFromReference(
        MetadataReader reader,
        TypeReferenceHandle handle,
        byte rawTypeKind
    )
    {
        TypeReference type = reader.GetTypeReference(handle);
        string name = reader.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return GetTypeFromReference(
                    reader,
                    (TypeReferenceHandle)type.ResolutionScope,
                    rawTypeKind
                )
                + "/"
                + name;
        }
        string ns = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public string GetTypeFromSpecification(
        MetadataReader reader,
        object genericContext,
        TypeSpecificationHandle handle,
        byte rawTypeKind
    )
    {
        return reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }

    public string GetSZArrayType(string elementType)
    {
        return elementType + "[]";
    }

    public string GetArrayType(string elementType, ArrayShape shape)
    {
        return elementType + "[" + new string(',', Math.Max(0, shape.Rank - 1)) + "]";
    }

    public string GetByReferenceType(string elementType)
    {
        return elementType + "&";
    }

    public string GetPointerType(string elementType)
    {
        return elementType + "*";
    }

    public string GetPinnedType(string elementType)
    {
        return elementType;
    }

    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired)
    {
        return unmodifiedType;
    }

    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
    {
        return genericType + "<" + string.Join(", ", typeArguments) + ">";
    }

    public string GetGenericMethodParameter(object genericContext, int index)
    {
        return "!!" + index;
    }

    public string GetGenericTypeParameter(object genericContext, int index)
    {
        return "!" + index;
    }

    public string GetFunctionPointerType(MethodSignature<string> signature)
    {
        return "fnptr";
    }

    public string GetSystemType()
    {
        return "System.Type";
    }

    public bool IsSystemType(string type)
    {
        return type == "System.Type";
    }

    public string GetTypeFromSerializedName(string name)
    {
        return name;
    }

    public PrimitiveTypeCode GetUnderlyingEnumType(string type)
    {
        return PrimitiveTypeCode.Int32;
    }
}

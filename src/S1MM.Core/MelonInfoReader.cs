using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace S1MM.Core;

/// <summary>Metadata pulled from a mod assembly without loading it.</summary>
public sealed record MelonMetadata(
    bool IsDotNetAssembly,
    bool IsMelon,
    string? AssemblyName,
    string? AssemblyVersion,
    string? Name,
    string? Version,
    string? Author,
    string? DownloadLink,
    string? TargetRuntime,
    IReadOnlyList<string> References,
    bool IsPlugin = false);

/// <summary>
/// Reads MelonLoader attributes ([MelonInfo], [MelonPlatformDomain]) by parsing
/// ECMA-335 metadata directly. Never executes or loads the assembly.
/// </summary>
public static class MelonInfoReader
{
    public static MelonMetadata Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(fs);
            if (!pe.HasMetadata) return Empty();
            var md = pe.GetMetadataReader();
            if (!md.IsAssembly) return Empty(isDotNet: true);

            var asmDef = md.GetAssemblyDefinition();
            string asmName = md.GetString(asmDef.Name);
            string asmVersion = asmDef.Version.ToString();
            var refs = md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name)).ToList();

            string? name = null, version = null, author = null, link = null, runtime = null;
            bool isMelon = false;
            var provider = new StringTypeProvider();

            foreach (var caHandle in asmDef.GetCustomAttributes())
            {
                var ca = md.GetCustomAttribute(caHandle);
                var attrName = GetAttributeTypeName(md, ca);
                if (attrName == null) continue;
                try
                {
                    if (attrName is "MelonLoader.MelonInfoAttribute" or "MelonLoader.MelonModInfoAttribute" or "MelonLoader.MelonPluginInfoAttribute")
                    {
                        isMelon = true;
                        var val = ca.DecodeValue(provider);
                        var args = val.FixedArguments;
                        // MelonInfo(Type type, string name, string version, string author, string downloadLink = null)
                        // Legacy MelonModInfo(string name, string version, string author, string downloadLink = null)
                        int offset = args.Length > 0 && args[0].Type == "System.Type" ? 1 : 0;
                        name = ArgString(args, offset);
                        version = ArgString(args, offset + 1);
                        author = ArgString(args, offset + 2);
                        link = ArgString(args, offset + 3);
                        // Newer overloads take (Type, string name, int major, int minor, int revision,
                        //   [string versionIdentifier,] string author, string downloadLink = null)
                        if (version == null && args.Length > offset + 3 && args[offset + 1].Value is int maj)
                        {
                            version = $"{maj}.{args[offset + 2].Value}.{args[offset + 3].Value}";
                            bool hasIdentifier = args.Length - offset >= 7;
                            if (hasIdentifier)
                            {
                                var ident = ArgString(args, offset + 4);
                                if (ident != null) version += "-" + ident;
                                author = ArgString(args, offset + 5);
                                link = ArgString(args, offset + 6);
                            }
                            else
                            {
                                author = ArgString(args, offset + 4);
                                link = ArgString(args, offset + 5);
                            }
                        }
                    }
                    else if (attrName == "MelonLoader.MelonPlatformDomainAttribute")
                    {
                        var val = ca.DecodeValue(provider);
                        if (val.FixedArguments.Length > 0 && val.FixedArguments[0].Value is int dom)
                            runtime = dom switch { 1 => "Mono", 2 => "IL2CPP", _ => "Both" };
                    }
                }
                catch (BadImageFormatException) { }
                catch (NotSupportedException) { }
            }

            if (runtime == null)
            {
                if (refs.Any(r => r.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase))) runtime = "IL2CPP";
                else if (refs.Contains("Assembly-CSharp")) runtime = "Mono";
            }

            bool isPlugin = false;
            if (isMelon)
            {
                bool hasMod = false, hasPlugin = false;
                foreach (var tdh in md.TypeDefinitions)
                {
                    var bt = md.GetTypeDefinition(tdh).BaseType;
                    if (bt.Kind != HandleKind.TypeReference) continue;
                    var tr = md.GetTypeReference((TypeReferenceHandle)bt);
                    if (md.GetString(tr.Namespace) != "MelonLoader") continue;
                    var n = md.GetString(tr.Name);
                    if (n == "MelonMod") hasMod = true;
                    else if (n == "MelonPlugin") hasPlugin = true;
                }
                isPlugin = hasPlugin && !hasMod;
            }

            return new MelonMetadata(true, isMelon, asmName, asmVersion, name, version, author, link, runtime, refs, isPlugin);
        }
        catch (BadImageFormatException) { return Empty(); }
        catch (IOException) { return Empty(); }
        catch (UnauthorizedAccessException) { return Empty(); }
    }

    private static MelonMetadata Empty(bool isDotNet = false) =>
        new(isDotNet, false, null, null, null, null, null, null, null, Array.Empty<string>());

    private static string? ArgString(ImmutableArray<CustomAttributeTypedArgument<string>> args, int i) =>
        i < args.Length && args[i].Value is string s && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static string? GetAttributeTypeName(MetadataReader md, CustomAttribute ca)
    {
        EntityHandle typeHandle;
        if (ca.Constructor.Kind == HandleKind.MemberReference)
            typeHandle = md.GetMemberReference((MemberReferenceHandle)ca.Constructor).Parent;
        else if (ca.Constructor.Kind == HandleKind.MethodDefinition)
            typeHandle = md.GetMethodDefinition((MethodDefinitionHandle)ca.Constructor).GetDeclaringType();
        else return null;

        switch (typeHandle.Kind)
        {
            case HandleKind.TypeReference:
                var tr = md.GetTypeReference((TypeReferenceHandle)typeHandle);
                return $"{md.GetString(tr.Namespace)}.{md.GetString(tr.Name)}";
            case HandleKind.TypeDefinition:
                var td = md.GetTypeDefinition((TypeDefinitionHandle)typeHandle);
                return $"{md.GetString(td.Namespace)}.{md.GetString(td.Name)}";
            default:
                return null;
        }
    }

    /// <summary>Represents every type as its name; treats unknown enums as Int32.</summary>
    private sealed class StringTypeProvider : ICustomAttributeTypeProvider<string>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetSystemType() => "System.Type";
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var td = reader.GetTypeDefinition(handle);
            return $"{reader.GetString(td.Namespace)}.{reader.GetString(td.Name)}";
        }
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var tr = reader.GetTypeReference(handle);
            return $"{reader.GetString(tr.Namespace)}.{reader.GetString(tr.Name)}";
        }
        public string GetTypeFromSerializedName(string name) => name;
        public PrimitiveTypeCode GetUnderlyingEnumType(string type) => PrimitiveTypeCode.Int32;
        public bool IsSystemType(string type) => type is "System.Type" or "[System.Runtime]System.Type";
    }
}

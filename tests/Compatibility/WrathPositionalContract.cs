using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

// Only inspect PE metadata. Do not initialize the provider, call IPC, or load WrathCombo.API.
internal static class WrathPositionalContract
{
    internal static IEnumerable<(string Name, bool Match)> Check(string pluginPath)
    {
        using var plugin = new PEReader(File.OpenRead(pluginPath));
        var main = plugin.GetMetadataReader();
        var provider = Find(main, "WrathCombo.Services.IPC", "Provider");
        yield return ("Provider.GetUpcomingPositionalHint() -> uint[]",
            HasMethod(main, provider, "GetUpcomingPositionalHint", false, SignatureTypeCode.SZArray, SignatureTypeCode.UInt32));
        yield return ("Provider.GetAutoRotationState() -> bool",
            HasMethod(main, provider, "GetAutoRotationState", false, SignatureTypeCode.Boolean));
        foreach (var job in new[] { "DRG", "MNK", "NIN", "RPR", "SAM", "VPR" })
        {
            var type = Find(main, "WrathCombo.Combos.PvE", job);
            yield return ($"{job}.TickPositionalHints() -> void",
                HasMethod(main, type, "TickPositionalHints", true, SignatureTypeCode.Void));
        }

        using var api = new PEReader(File.OpenRead(Path.Combine(Path.GetDirectoryName(pluginPath)!, "WrathCombo.API.dll")));
        var metadata = api.GetMetadataReader();
        var snapshot = Find(metadata, "WrathCombo.API", "PositionalHintSnapshot");
        string[] fields = ["Direction", "ActionId", "GcdsUntil", "TargetObjectId", "ExpiresInMs", "CurrentAngle", "IsSatisfied"];
        yield return ("PositionalHintSnapshot.FieldCount", HasConstant(metadata, snapshot, "FieldCount", fields.Length));
        for (int i = 0; i < fields.Length; i++)
            yield return ($"PositionalHintSnapshot.Index{fields[i]} = {i}", HasConstant(metadata, snapshot, "Index" + fields[i], i));

        // Wire direction codes differ from the live angle codes (Rear = 2, Flank = 1).
        var direction = Find(metadata, "WrathCombo.API.Enum", "PositionalDirection");
        string[] names = ["None", "Rear", "Flank", "Unknown"];
        for (int i = 0; i < names.Length; i++)
            yield return ($"PositionalDirection.{names[i]} = {i}", HasConstant(metadata, direction, names[i], (byte)i));
    }

    private static TypeDefinition Find(MetadataReader reader, string ns, string name)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (reader.StringComparer.Equals(type.Name, name) && reader.StringComparer.Equals(type.Namespace, ns))
                return type;
        }
        throw new TypeLoadException($"Missing {ns}.{name}");
    }

    private static bool HasMethod(MetadataReader reader, TypeDefinition type, string name, bool isStatic,
        params SignatureTypeCode[] result)
    {
        foreach (var handle in type.GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (!reader.StringComparer.Equals(method.Name, name)) continue;
            if (!isStatic && (method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public) continue;
            var signature = reader.GetBlobReader(method.Signature);
            var header = signature.ReadSignatureHeader();
            if (header.IsInstance == isStatic || header.IsGeneric ||
                header.CallingConvention != SignatureCallingConvention.Default || signature.ReadCompressedInteger() != 0)
                continue;
            foreach (var code in result)
                if (signature.ReadSignatureTypeCode() != code) return false;
            return signature.RemainingBytes == 0;
        }
        return false;
    }

    private static bool HasConstant(MetadataReader reader, TypeDefinition type, string name, object expected)
    {
        foreach (var handle in type.GetFields())
        {
            var field = reader.GetFieldDefinition(handle);
            if (!reader.StringComparer.Equals(field.Name, name)) continue;
            var value = field.GetDefaultValue();
            if (value.IsNil || (field.Attributes & FieldAttributes.Literal) == 0) return false;
            var constant = reader.GetConstant(value);
            return expected.Equals(reader.GetBlobReader(constant.Value).ReadConstant(constant.TypeCode));
        }
        return false;
    }
}

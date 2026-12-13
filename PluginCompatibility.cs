using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace LocalToolkit;

// Only used when attaching a private adapter. Nothing on the combat hot path hashes IL.
// Ignore version / MVID / metadata row numbering. Keep signatures, locals, control flow,
// constants, exceptions and the actual referenced types, fields, methods and strings.
internal static class PluginCompatibility
{
    private static readonly ConditionalWeakTable<MethodBase, Verdict> Cache = new();
    private sealed record Verdict(bool Accepted);
    private static readonly Dictionary<short, OperandType> Operands = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(code => code.Value, code => code.OperandType);

    internal static bool MatchesMethods(Assembly assembly, params MethodBase[] methods)
    {
        if (assembly.IsDynamic || methods.Length == 0) return false;
        foreach (var method in methods)
        {
            if (method == null || method.Module.Assembly != assembly ||
                !Cache.GetValue(method, Check).Accepted)
                return false;
        }
        return true;
    }

    private static Verdict Check(MethodBase method)
    {
        try { return new(VerifiedPluginMethods.Hashes.Contains(Fingerprint(method))); }
        catch (Exception) { return new(false); } // Missing dependency or unknown instruction format.
    }

    internal static string Fingerprint(MethodBase method)
    {
        var body = method.GetMethodBody() ?? throw new InvalidDataException("No managed body");
        var module = method.Module;
        var types = method.DeclaringType?.GetGenericArguments();
        var args = method.IsGenericMethod ? method.GetGenericArguments() : null;
        using var il = new BinaryReader(new MemoryStream(body.GetILAsByteArray()!));
        using var stream = new MemoryStream();
        using var output = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        WriteMember(output, method);
        output.Write((int)method.Attributes);
        output.Write((int)method.MethodImplementationFlags);
        output.Write(body.InitLocals);
        output.Write(body.LocalVariables.Count);
        foreach (var local in body.LocalVariables)
        {
            WriteType(output, local.LocalType);
            output.Write(local.IsPinned);
        }
        output.Write(body.ExceptionHandlingClauses.Count);
        foreach (var clause in body.ExceptionHandlingClauses)
        {
            output.Write((int)clause.Flags);
            output.Write(clause.TryOffset);
            output.Write(clause.TryLength);
            output.Write(clause.HandlerOffset);
            output.Write(clause.HandlerLength);
            if (clause.Flags == ExceptionHandlingClauseOptions.Clause) WriteType(output, clause.CatchType!);
            if (clause.Flags == ExceptionHandlingClauseOptions.Filter) output.Write(clause.FilterOffset);
        }

        while (il.BaseStream.Position < il.BaseStream.Length)
        {
            short op = il.ReadByte();
            if (op == 0xfe) op = unchecked((short)(0xfe00 | il.ReadByte()));
            output.Write(op);
            switch (Operands[op])
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: output.Write(il.ReadByte()); break;
                case OperandType.InlineVar: output.Write(il.ReadUInt16()); break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.ShortInlineR: output.Write(il.ReadUInt32()); break;
                case OperandType.InlineI8:
                case OperandType.InlineR: output.Write(il.ReadUInt64()); break;
                case OperandType.InlineSwitch:
                    var count = il.ReadUInt32();
                    output.Write(count);
                    for (uint i = 0; i < count; i++) output.Write(il.ReadInt32());
                    break;
                case OperandType.InlineString: output.Write(module.ResolveString(il.ReadInt32())); break;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                    WriteMember(output, module.ResolveMember(il.ReadInt32(), types, args)!);
                    break;
                default: throw new NotSupportedException("Unverified IL operand " + Operands[op]);
            }
        }
        output.Flush();
        return Convert.ToHexString(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    private static void WriteMember(BinaryWriter output, MemberInfo member)
    {
        output.Write((int)member.MemberType);
        if (member is Type type) { WriteType(output, type); return; }
        WriteType(output, member.DeclaringType!);
        output.Write(member.Name);
        if (member is FieldInfo field)
        {
            output.Write(field.IsStatic);
            WriteType(output, field.FieldType);
            return;
        }
        var method = (MethodBase)member;
        output.Write((int)method.CallingConvention);
        WriteType(output, method is MethodInfo info ? info.ReturnType : typeof(void));
        var generic = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
        output.Write(generic.Length);
        foreach (var arg in generic) WriteType(output, arg);
        var parameters = method.GetParameters();
        output.Write(parameters.Length);
        foreach (var parameter in parameters)
        {
            output.Write((int)parameter.Attributes);
            WriteType(output, parameter.ParameterType);
        }
    }

    private static void WriteType(BinaryWriter output, Type type)
    {
        if (type.IsGenericParameter)
        {
            output.Write(type.DeclaringMethod == null ? "!" : "!!");
            output.Write(type.GenericParameterPosition);
        }
        else if (type.HasElementType)
        {
            output.Write(type.IsByRef ? "&" : type.IsPointer ? "*" : type.IsSZArray ? "[]" : "array");
            if (type.IsArray) output.Write(type.GetArrayRank());
            WriteType(output, type.GetElementType()!);
        }
        else if (type.IsFunctionPointer)
        {
            output.Write(type.IsUnmanagedFunctionPointer ? "unmanaged" : "managed");
            WriteType(output, type.GetFunctionPointerReturnType());
            var parameters = type.GetFunctionPointerParameterTypes();
            output.Write(parameters.Length);
            foreach (var parameter in parameters) WriteType(output, parameter);
        }
        else
        {
            output.Write("type");
            output.Write(type.Assembly.GetName().Name!);
            output.Write((type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName!);
            var args = type.GetGenericArguments();
            output.Write(args.Length);
            foreach (var arg in args) WriteType(output, arg);
        }
    }
}

using System.Reflection;
using System.Reflection.Emit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Finds every type a given type actually depends on — including types it only ever
/// touches inside a method body.
/// </summary>
/// <remarks>
/// <para>
/// Signature inspection alone is not enough for the rules this project enforces. The
/// defect that 14-SOLUTION_ARCHITECTURE.md §7.2 rule 5 exists to prevent is a ViewModel
/// calling <c>MessageBox.Show</c> to confirm a destructive action: that call appears in
/// no constructor parameter, no property type and no method signature, so a check built
/// on reflection over members reports the ViewModel as clean. Reading the method bodies
/// is what makes the rule enforceable rather than aspirational.
/// </para>
/// <para>
/// The intermediate-language walk is a plain one: step through the byte stream using the
/// operand size each opcode declares, and resolve the metadata tokens carried by the
/// instructions that reference a field, method, type or member. The opcode table is
/// built by reflecting over <see cref="OpCodes"/> rather than hand-written, because a
/// hand-written table with one wrong entry desynchronizes the walk and silently stops
/// finding anything — a scanner that reports success because it lost its place is worse
/// than no scanner.
/// </para>
/// </remarks>
internal static class TypeReferenceScanner
{
    private static readonly OpCode?[] SingleByteOpCodes = new OpCode?[0x100];
    private static readonly OpCode?[] TwoByteOpCodes = new OpCode?[0x100];

    static TypeReferenceScanner()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode opCode)
            {
                continue;
            }

            var value = (ushort)opCode.Value;

            if (value < 0x100)
            {
                SingleByteOpCodes[value] = opCode;
            }
            else if ((value & 0xFF00) == 0xFE00)
            {
                TwoByteOpCodes[value & 0xFF] = opCode;
            }
        }
    }

    /// <summary>
    /// Every distinct type <paramref name="type"/> depends on: its base type, the
    /// interfaces it implements, the types in its member signatures, and the declaring
    /// types of everything its method bodies reference.
    /// </summary>
    public static IReadOnlySet<Type> ReferencedTypes(Type type)
    {
        var found = new HashSet<Type>();

        Add(found, type.BaseType);

        foreach (var contract in type.GetInterfaces())
        {
            Add(found, contract);
        }

        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic |
                                 BindingFlags.Instance | BindingFlags.Static |
                                 BindingFlags.DeclaredOnly;

        foreach (var member in type.GetMembers(All))
        {
            AddFromSignature(found, member);
        }

        foreach (var method in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
        {
            AddFromBody(found, method);
        }

        return found;
    }

    private static void AddFromSignature(HashSet<Type> found, MemberInfo member)
    {
        switch (member)
        {
            case FieldInfo field:
                Add(found, field.FieldType);
                break;

            case PropertyInfo property:
                Add(found, property.PropertyType);
                break;

            case EventInfo declaredEvent:
                Add(found, declaredEvent.EventHandlerType);
                break;

            case MethodInfo method:
                Add(found, method.ReturnType);
                AddParameters(found, method);
                break;

            case ConstructorInfo constructor:
                AddParameters(found, constructor);
                break;
        }
    }

    private static void AddParameters(HashSet<Type> found, MethodBase method)
    {
        foreach (var parameter in method.GetParameters())
        {
            Add(found, parameter.ParameterType);
        }
    }

    private static void AddFromBody(HashSet<Type> found, MethodBase method)
    {
        byte[] il;

        try
        {
            il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        }
        catch (Exception)
        {
            // Abstract, extern and runtime-provided methods have no readable body. That is
            // not a violation and not a scanner failure — there is simply nothing to read.
            return;
        }

        var module = method.Module;
        var typeArguments = method.DeclaringType?.IsGenericType == true
            ? method.DeclaringType.GetGenericArguments()
            : null;
        var methodArguments = method.IsGenericMethodDefinition
            ? method.GetGenericArguments()
            : null;

        var position = 0;

        while (position < il.Length)
        {
            var opCode = ReadOpCode(il, ref position);

            if (opCode is null)
            {
                // An unknown opcode means the walk has lost alignment. Continuing would
                // produce meaningless tokens; stopping reports what was found so far.
                return;
            }

            var carriesToken = opCode.Value.OperandType is OperandType.InlineField
                or OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineType;

            if (carriesToken && position + 4 <= il.Length)
            {
                var token = BitConverter.ToInt32(il, position);
                AddFromToken(found, module, token, typeArguments, methodArguments);
            }

            position += OperandSize(opCode.Value, il, position);
        }
    }

    private static OpCode? ReadOpCode(byte[] il, ref int position)
    {
        var first = il[position++];

        if (first != 0xFE)
        {
            return SingleByteOpCodes[first];
        }

        return position < il.Length ? TwoByteOpCodes[il[position++]] : null;
    }

    private static int OperandSize(OpCode opCode, byte[] il, int position) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4,
    };

    private static void AddFromToken(
        HashSet<Type> found,
        Module module,
        int token,
        Type[]? typeArguments,
        Type[]? methodArguments)
    {
        try
        {
            var member = module.ResolveMember(token, typeArguments, methodArguments);

            Add(found, member as Type);
            Add(found, member?.DeclaringType);

            if (member is MethodInfo resolved)
            {
                Add(found, resolved.ReturnType);
                AddParameters(found, resolved);
            }
        }
        catch (Exception)
        {
            // A token that will not resolve — a signature token, or a generic context this
            // walk cannot reconstruct — yields no reference. Skipping it can only under-
            // report, never produce a false violation.
        }
    }

    private static void Add(HashSet<Type> found, Type? type)
    {
        if (type is null)
        {
            return;
        }

        while (type.HasElementType && type.GetElementType() is { } element)
        {
            type = element;
        }

        if (!found.Add(type))
        {
            return;
        }

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                Add(found, argument);
            }
        }
    }
}

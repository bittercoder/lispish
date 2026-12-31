using System.Runtime.Loader;
using System.Reflection;
using System.Reflection.Emit;

namespace Lispish;

internal static partial class DotNet
{
    // C# 15's union types: a class or struct with [Union], a public constructor for each case type, and a Value property.
    // The runtime has had them since .NET 11, so they are looked up by name, to let this build for .NET 10 too.
    private static readonly Type? UnionAttributeType =
        typeof(object).Assembly.GetType("System.Runtime.CompilerServices.UnionAttribute");

    private static readonly Type? UnionInterface = typeof(object).Assembly.GetType("System.Runtime.CompilerServices.IUnion");

    /// <summary>Whether the runtime has union types, which it has from .NET 11.</summary>
    public static bool HasUnionTypes => UnionAttributeType is not null && UnionInterface is not null;

    /// <summary>Whether the type is a union, by C#'s rule: it has the attribute and a readable Value.</summary>
    public static bool IsUnion(Type type) =>
        UnionAttributeType is not null && type.IsDefined(UnionAttributeType, inherit: false)
        && type.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public) is { CanRead: true };

    /// <summary>What a union holds, which is null for one that holds nothing.</summary>
    public static object? UnionContents(object union) =>
        union.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public)!.GetValue(union);

    /// <summary>The types a union can hold: those of its public constructors that take one argument.</summary>
    public static IReadOnlyList<Type> UnionCases(Type union) => union.GetConstructors(BindingFlags.Instance | BindingFlags.Public)
        .Select(c => c.GetParameters())
        .Where(p => p.Length == 1)
        .Select(p => p[0].ParameterType.IsByRef ? p[0].ParameterType.GetElementType()! : p[0].ParameterType)
        .ToList();

    /// <summary>
    /// Makes a union of the case types, as C# makes for <c>union Name(Case...)</c>: a struct (or a class, which C# also
    /// allows) with a constructor for each case and a <c>Value</c> that is what it holds. Like a C# union that has the
    /// non-boxing members, it keeps a case that is a value type as itself, and has <c>HasValue</c> and a
    /// <c>TryGetValue</c> for each case, which read it without boxing.
    /// </summary>
    public static (string Key, Type Type) DefineUnion(AssemblyLoadContext context, string? space, string name, IReadOnlyList<Type> cases, bool isStruct = false,
        Func<Type, TypeSpec>? describe = null, Func<TypeBuilder, IMethodBodies>? bodies = null,
        CustomAttributeBuilder? declaration = null)
    {
        var attributes = TypeAttributes.Public | TypeAttributes.Sealed
            | (isStruct ? TypeAttributes.SequentialLayout | TypeAttributes.BeforeFieldInit : TypeAttributes.Class);
        var assembly = new NewAssembly(context, space, name, attributes);
        var builder = assembly.Builder;
        if (isStruct) builder.SetParent(typeof(ValueType));
        builder.AddInterfaceImplementation(UnionInterface!);
        builder.SetCustomAttribute(new CustomAttributeBuilder(UnionAttributeType!.GetConstructor(Type.EmptyTypes)!, []));

        // What it holds: which case, 0 for none; a case that is a value type as a field of its own; the others as objects.
        var tag = builder.DefineField("_case", typeof(int), FieldAttributes.Private);
        var other = builder.DefineField("_object", typeof(object), FieldAttributes.Private);
        var fields = cases.Select((type, i) =>
            type.IsValueType ? builder.DefineField($"_case{i + 1}", type, FieldAttributes.Private) : other).ToArray();
        var baseConstructor = typeof(object).GetConstructor(Type.EmptyTypes)!;

        for (var i = 0; i < cases.Count; i++)
        {
            var type = cases[i];
            var il = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [type]).GetILGenerator();
            if (!isStruct)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, baseConstructor);
            }

            var done = il.DefineLabel();
            if (!type.IsValueType)
            {
                // A null holds nothing, as it does in C#.
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Brfalse, done);
            }

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4, i + 1);
            il.Emit(OpCodes.Stfld, tag);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, fields[i]);
            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);
        }

        var getter = builder.DefineMethod("get_Value",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot,
            typeof(object), Type.EmptyTypes);
        var body = getter.GetILGenerator();
        for (var i = 0; i < cases.Count; i++)
        {
            var next = body.DefineLabel();
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldfld, tag);
            body.Emit(OpCodes.Ldc_I4, i + 1);
            body.Emit(OpCodes.Bne_Un, next);
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldfld, fields[i]);
            if (cases[i].IsValueType) body.Emit(OpCodes.Box, cases[i]);
            body.Emit(OpCodes.Ret);
            body.MarkLabel(next);
        }

        body.Emit(OpCodes.Ldnull);
        body.Emit(OpCodes.Ret);
        builder.DefineProperty("Value", PropertyAttributes.None, typeof(object), null).SetGetMethod(getter);
        builder.DefineMethodOverride(getter, UnionInterface!.GetProperty("Value")!.GetMethod!);

        var has = builder.DefineMethod("get_HasValue",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName, typeof(bool), Type.EmptyTypes);
        var test = has.GetILGenerator();
        test.Emit(OpCodes.Ldarg_0);
        test.Emit(OpCodes.Ldfld, tag);
        test.Emit(OpCodes.Ldc_I4_0);
        test.Emit(OpCodes.Cgt);
        test.Emit(OpCodes.Ret);
        builder.DefineProperty("HasValue", PropertyAttributes.None, typeof(bool), null).SetGetMethod(has);

        for (var i = 0; i < cases.Count; i++)
        {
            var type = cases[i];
            var method = builder.DefineMethod("TryGetValue", MethodAttributes.Public | MethodAttributes.HideBySig,
                typeof(bool), [type.MakeByRefType()]);
            method.DefineParameter(1, ParameterAttributes.Out, "value");
            var il = method.GetILGenerator();
            var no = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, tag);
            il.Emit(OpCodes.Ldc_I4, i + 1);
            il.Emit(OpCodes.Bne_Un, no);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, fields[i]);
            if (!type.IsValueType) il.Emit(OpCodes.Castclass, type);
            il.Emit(OpCodes.Stobj, type);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(no);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Initobj, type);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
        }

        if (describe is not null)
        {
            var spec = describe(builder);
            if (spec.Base is not null) throw new EvalException("defunion: a union has no base class", default);
            if (spec.Constructors.Count > 0)
                throw new EvalException("defunion: a union's constructors are its cases", spec.Constructors[0].At);
            if (spec.Fields.Count > 0)
                throw new EvalException(
                    $"defunion: a union holds no fields, so it cannot declare {spec.Fields[0].Name}", spec.Fields[0].At);
            foreach (var attribute in spec.Attributes) builder.SetCustomAttribute(attribute);
            foreach (var implemented in spec.Interfaces.SelectMany(WithInherited).Distinct())
                builder.AddInterfaceImplementation(implemented);
            var stored = spec.Properties.Concat(spec.Events).FirstOrDefault(p => p.Accessors.Any(a => a.Function < 0));
            if (stored is not null)
                throw new EvalException($"defunion: a union holds no fields, so {stored.Name} needs a body", default);
            var functions = bodies!(builder);
            DefineMembers("defunion", name, builder, spec, isStruct ? typeof(ValueType) : typeof(object), functions);
            foreach (var method in spec.Statics) DefineStaticMethod(builder, method, functions);
        }

        if (declaration is not null) builder.SetCustomAttribute(declaration);
        var made = assembly.Load();
        return (assembly.Publish(made), made);
    }
}

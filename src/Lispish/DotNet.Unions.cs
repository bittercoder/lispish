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
    /// Makes a union of the case types, as C# makes for <c>union Name(Case...)</c>: it holds one value, as an
    /// <c>object</c>, which is boxed if the case is a value type. Unlike C#'s it is a class, which is allowed.
    /// </summary>
    public static (string Key, Type Type) DefineUnion(string? space, string name, IReadOnlyList<Type> cases)
    {
        var assembly = new NewAssembly(space, name, TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        var builder = assembly.Builder;
        builder.AddInterfaceImplementation(UnionInterface!);
        builder.SetCustomAttribute(new CustomAttributeBuilder(UnionAttributeType!.GetConstructor(Type.EmptyTypes)!, []));

        var field = builder.DefineField("_value", typeof(object), FieldAttributes.Private | FieldAttributes.InitOnly);
        var baseConstructor = typeof(object).GetConstructor(Type.EmptyTypes)!;
        foreach (var type in cases)
        {
            var constructor = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [type]);
            var il = constructor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, baseConstructor);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            if (type.IsValueType) il.Emit(OpCodes.Box, type);
            il.Emit(OpCodes.Stfld, field);
            il.Emit(OpCodes.Ret);
        }

        var getter = builder.DefineMethod("get_Value",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot,
            typeof(object), Type.EmptyTypes);
        var body = getter.GetILGenerator();
        body.Emit(OpCodes.Ldarg_0);
        body.Emit(OpCodes.Ldfld, field);
        body.Emit(OpCodes.Ret);
        builder.DefineProperty("Value", PropertyAttributes.None, typeof(object), null).SetGetMethod(getter);
        builder.DefineMethodOverride(getter, UnionInterface!.GetProperty("Value")!.GetMethod!);

        var made = assembly.Load();
        return (assembly.Publish(made), made);
    }
}

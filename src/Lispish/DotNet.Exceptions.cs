using System.Runtime.CompilerServices;
using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;

namespace Lispish;

// The exception types that programs define, which are real .NET classes made as the program runs.
internal static partial class DotNet
{
    private const string DefinedAssemblyName = "Lispish.Defined";

    // The types of the values each defined exception's constructor takes after the message, which a type derived from
    // it has to pass on.
    private static readonly ConditionalWeakTable<Type, Type[]> DefinedExceptions = new();

    private static int _definitions;

    /// <summary>
    /// Makes a public class derived from <paramref name="baseType"/> with a read-only property for each field. Its
    /// constructors take the message, the base type's fields, these fields and optionally an inner exception; one with
    /// no fields at all can also be made with no arguments. Returns the name that finds the type, which is not its own
    /// name, so that only code that has been given it can refer to the type.
    /// </summary>
    public static string DefineException(string name, Type baseType, IReadOnlyList<(string Name, Type Type)> fields,
        bool collectible)
    {
        if (!collectible
            && fields.Select(f => f.Type).Prepend(baseType).FirstOrDefault(t => t.IsCollectible) is { } used)
            throw CollectibleTypes.CannotUse(used.Name);

        var inherited = DefinedExceptions.TryGetValue(baseType, out var known) ? known : [];
        var passedOn = new[] { typeof(string) }.Concat(inherited).ToArray();
        var plain = BaseConstructor(baseType, passedOn)
            ?? throw Lacks(baseType, "a message");
        var wrapping = BaseConstructor(baseType, [..passedOn, typeof(Exception)])
            ?? throw Lacks(baseType, "a message and an inner exception");

        var module = DefinedModule(collectible);
        var builder = module.DefineType(name, TypeAttributes.Public | TypeAttributes.Class, baseType);
        var backing = fields.Select(field => DefineReadOnlyProperty(builder, field.Name, field.Type)).ToArray();

        var own = passedOn.Concat(fields.Select(f => f.Type)).ToArray();
        DefineConstructor(builder, own, plain, passedOn.Length, backing, inner: false);
        DefineConstructor(builder, [..own, typeof(Exception)], wrapping, passedOn.Length, backing, inner: true);
        if (own.Length == 1 && BaseConstructor(baseType, []) is { } empty)
            DefineConstructor(builder, [], empty, 0, backing, inner: false);

        var type = builder.CreateType();
        DefinedExceptions.AddOrUpdate(type, [..inherited, ..fields.Select(f => f.Type)]);
        return Register(name, type);
    }

    // A module of its own, so that a name can be defined again.
    private static ModuleBuilder DefinedModule(bool collectible) => AssemblyBuilder
        .DefineDynamicAssembly(new AssemblyName(DefinedAssemblyName), collectible ? AssemblyBuilderAccess.RunAndCollect : AssemblyBuilderAccess.Run)
        .DefineDynamicModule(DefinedAssemblyName);

    // The key that a type a program defined is found by.
    private static string Register(string name, Type type)
    {
        var key = $"{name}#{Interlocked.Increment(ref _definitions)}";
        Types[key] = type;
        return key;
    }

    private static EvalException Lacks(Type baseType, string taking) =>
        new($"{NameOf(baseType)} has no constructor that takes {taking}", default);

    // One that a derived class can call.
    private static ConstructorInfo? BaseConstructor(Type type, Type[] parameters) =>
        type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, parameters)
            is { } found && (found.IsPublic || found.IsFamily || found.IsFamilyOrAssembly)
            ? found
            : null;

    private static FieldBuilder DefineReadOnlyProperty(TypeBuilder builder, string name, Type type)
    {
        var field = builder.DefineField($"_{name}", type, FieldAttributes.Private | FieldAttributes.InitOnly);
        var getter = builder.DefineMethod($"get_{name}",
            MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, type, Type.EmptyTypes);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        builder.DefineProperty(name, PropertyAttributes.None, type, null).SetGetMethod(getter);
        return field;
    }

    // Passes the first arguments to the base constructor, with the inner exception if there is one, and keeps the rest
    // in the fields.
    private static void DefineConstructor(TypeBuilder builder, Type[] parameters, ConstructorInfo baseConstructor,
        int passedOn, FieldBuilder[] fields, bool inner)
    {
        var constructor = builder.DefineConstructor(
            MethodAttributes.Public, CallingConventions.Standard, parameters);
        var il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        for (var i = 0; i < passedOn; i++) il.Emit(OpCodes.Ldarg, (short)(i + 1));
        if (inner) il.Emit(OpCodes.Ldarg, (short)parameters.Length);
        il.Emit(OpCodes.Call, baseConstructor);

        if (parameters.Length > 0)
        {
            for (var i = 0; i < fields.Length; i++)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg, (short)(passedOn + i + 1));
                il.Emit(OpCodes.Stfld, fields[i]);
            }
        }

        il.Emit(OpCodes.Ret);
    }
}

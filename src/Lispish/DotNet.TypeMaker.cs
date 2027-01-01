using System.Runtime.Loader;
using System.Reflection;
using System.Reflection.Emit;

namespace Lispish;

/// <summary>A parameter of a member that a program wrote. Types that were not written are null.</summary>
internal sealed record ParameterSpec(string Name, Type? Type, IReadOnlyList<CustomAttributeBuilder> Attributes)
{
    /// <summary>The type as the program wrote it, or null.</summary>
    public Symbol? Written { get; init; }
}

/// <summary>
/// A method, or the accessor of a property or event, that a program wrote. <see cref="Function"/> is which of the
/// functions runs it, or -1 for none: an abstract method, or an accessor that stores its value.
/// </summary>
internal sealed record MemberSpec(
    string Name,
    IReadOnlyList<ParameterSpec> Parameters,
    Type? Returns,
    IReadOnlyList<CustomAttributeBuilder> Attributes,
    int Function,
    SourcePosition At)
{
    /// <summary>The interface or base class whose clause it was written in, if it was in one.</summary>
    public Type? Clause { get; init; }

    public IReadOnlyList<string> TypeParameters { get; init; } = [];

    public bool IsAccessor { get; init; }

    /// <summary>Whether it is a set accessor written as <c>init</c>.</summary>
    public bool IsInit { get; init; }
}

internal sealed record PropertySpec(string Name, Type? Type, IReadOnlyList<CustomAttributeBuilder> Attributes)
{
    public Type? Clause { get; init; }

    /// <summary>The accessors: <c>get_Name</c>, <c>set_Name</c> and so on.</summary>
    public IReadOnlyList<MemberSpec> Accessors { get; init; } = [];

    public SourcePosition At { get; init; }
}

/// <summary>A public field of a class.</summary>
internal sealed record FieldSpec(string Name, Type Type, bool IsStatic, SourcePosition At);

internal sealed record ConstructorSpec(
    IReadOnlyList<ParameterSpec> Parameters,
    IReadOnlyList<CustomAttributeBuilder> Attributes,
    int BaseFunction,
    IReadOnlyList<SExprBase> BaseArguments,
    int Function,
    SourcePosition At);

/// <summary>Everything a program wrote about a type.</summary>
internal sealed record TypeSpec
{
    public List<CustomAttributeBuilder> Attributes { get; } = [];
    public Type? Base { get; set; }
    public List<Type> Interfaces { get; } = [];
    public List<MemberSpec> Methods { get; } = [];
    public List<MemberSpec> Statics { get; } = [];
    public List<PropertySpec> Properties { get; } = [];
    public List<PropertySpec> Events { get; } = [];
    public List<FieldSpec> Fields { get; } = [];
    public List<ConstructorSpec> Constructors { get; } = [];
    public bool Closed { get; set; }
}

/// <summary>Where a method finds the function it runs.</summary>
internal interface IMethodBodies
{
    /// <summary>Emits the loading of the entry for a function, which says how it is called.</summary>
    void Load(ILGenerator il, int function, Func<MethodEntry, MethodEntry> shape);
}

/// <summary>Functions that each object keeps, in a field.</summary>
internal interface IFieldBodies : IMethodBodies
{
    FieldBuilder Field { get; }
}

internal static partial class DotNet
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly MethodInfo InvokeDefined = typeof(DefinedMethods).GetMethod(nameof(DefinedMethods.Invoke))!;

    // Emits an array of types, in which those of a generic method and the class being made are the real ones.
    private static void EmitTypes(ILGenerator il, IReadOnlyList<Type?> types)
    {
        il.Emit(OpCodes.Ldc_I4, types.Count);
        il.Emit(OpCodes.Newarr, typeof(Type));
        for (var i = 0; i < types.Count; i++)
        {
            if (types[i] is not { } type) continue;
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldtoken, type);
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    // Calls the function a method stands for, and returns what it gives.
    private static void EmitCall(ILGenerator il, Action loadEntry, bool isStatic, Type[] parameters,
        bool[] outOnly, Type returns, Type? owner = null)
    {
        var first = isStatic ? 0 : 1;
        var array = il.DeclareLocal(typeof(object[]));
        il.Emit(OpCodes.Ldc_I4, parameters.Length);
        il.Emit(OpCodes.Newarr, typeof(object));
        il.Emit(OpCodes.Stloc, array);
        for (var i = 0; i < parameters.Length; i++)
        {
            if (outOnly[i]) continue;
            var type = parameters[i].IsByRef ? parameters[i].GetElementType()! : parameters[i];
            il.Emit(OpCodes.Ldloc, array);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldarg, (short)(i + first));
            if (parameters[i].IsByRef) il.Emit(OpCodes.Ldobj, type);
            il.Emit(OpCodes.Box, type);
            il.Emit(OpCodes.Stelem_Ref);
        }

        loadEntry();
        if (isStatic) il.Emit(OpCodes.Ldnull);
        else
        {
            il.Emit(OpCodes.Ldarg_0);
            // A struct's this is a reference to it, and what the function is given is a copy.
            if (owner is { IsValueType: true })
            {
                il.Emit(OpCodes.Ldobj, owner);
                il.Emit(OpCodes.Box, owner);
            }
        }

        il.Emit(OpCodes.Ldloc, array);
        il.Emit(OpCodes.Ldtoken, returns);
        il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
        if (parameters.Any(p => p.IsByRef))
            EmitTypes(il, parameters.Select(p => p.IsByRef ? p.GetElementType() : null).ToArray());
        else il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Call, InvokeDefined);
        if (returns == typeof(void)) il.Emit(OpCodes.Pop);

        var result = returns == typeof(void) ? null : il.DeclareLocal(typeof(object));
        if (result is not null) il.Emit(OpCodes.Stloc, result);
        for (var i = 0; i < parameters.Length; i++)
        {
            if (!parameters[i].IsByRef) continue;
            var type = parameters[i].GetElementType()!;
            il.Emit(OpCodes.Ldarg, (short)(i + first));
            il.Emit(OpCodes.Ldloc, array);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldelem_Ref);
            il.Emit(OpCodes.Unbox_Any, type);
            il.Emit(OpCodes.Stobj, type);
        }

        if (result is not null)
        {
            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Unbox_Any, returns);
        }

        il.Emit(OpCodes.Ret);
    }

    private static void DefineStaticMethod(TypeBuilder builder, MemberSpec spec, IMethodBodies bodies)
    {
        var types = spec.Parameters.Select(p => p.Type!).ToArray();
        var method = builder.DefineMethod(spec.Name, MethodAttributes.Public | MethodAttributes.Static, spec.Returns,
            types);
        foreach (var attribute in spec.Attributes) method.SetCustomAttribute(attribute);
        DefineParameters(method.DefineParameter, spec.Parameters);
        var il = method.GetILGenerator();
        EmitCall(il, () => bodies.Load(il, spec.Function, Calling(spec.Name, spec.Returns!, spec.At)), isStatic: true, types,
            new bool[types.Length], spec.Returns!);
    }

    private static void DefineParameters(Func<int, ParameterAttributes, string, ParameterBuilder> define,
        IReadOnlyList<ParameterSpec> parameters)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = define(i + 1, ParameterAttributes.None, parameters[i].Name);
            foreach (var attribute in parameters[i].Attributes) parameter.SetCustomAttribute(attribute);
        }
    }

    // ---- interfaces

    /// <summary>
    /// Makes a public interface. <paramref name="describe"/> is given the interface being made and its type
    /// parameters, which its members can mention.
    /// </summary>
    public static string DefineInterface(AssemblyLoadContext context, string? space, string name, IReadOnlyList<string> typeParameters,
        Func<Type, Type[], TypeSpec> describe, Func<IMethodBodies> bodies)
    {
        var assembly = new NewAssembly(context, space, name,
            TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract, typeParameters.Count);
        var builder = assembly.Builder;
        Type[] parameters = typeParameters.Count == 0
            ? []
            : builder.DefineGenericParameters(typeParameters.ToArray());
        var spec = describe(builder, parameters);
        var functions = bodies();

        foreach (var attribute in spec.Attributes) builder.SetCustomAttribute(attribute);
        foreach (var extended in spec.Interfaces) builder.AddInterfaceImplementation(extended);

        var methods = new Dictionary<MemberSpec, MethodBuilder>(ReferenceEqualityComparer.Instance);
        foreach (var member in spec.Methods.Concat(spec.Properties.Concat(spec.Events).SelectMany(p => p.Accessors)))
            methods[member] = DefineInterfaceMethod(builder, member, functions);

        DefineMetadata(builder, spec, methods, m => m.Parameters.Select(p => p.Type!).ToArray());
        foreach (var method in spec.Statics) DefineStaticMethod(builder, method, functions);
        return assembly.Publish(assembly.Load());
    }

    private static MethodBuilder DefineInterfaceMethod(TypeBuilder builder, MemberSpec member, IMethodBodies bodies)
    {
        var attributes = MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig
            | MethodAttributes.NewSlot;
        if (member.Function < 0) attributes |= MethodAttributes.Abstract;
        if (member.IsAccessor) attributes |= MethodAttributes.SpecialName;

        var method = builder.DefineMethod(member.Name, attributes);
        Type[] generics = member.TypeParameters.Count == 0
            ? []
            : method.DefineGenericParameters(member.TypeParameters.ToArray());

        Type Own(Type type) => Substitute(type, [], generics);
        var types = TypesOf("definterface", member).Select(Own).ToArray();
        var returns = Own(member.Returns!);

        // An init accessor is a set accessor that says so.
        method.SetSignature(returns, member.IsInit ? [typeof(System.Runtime.CompilerServices.IsExternalInit)] : null, null,
            types, null, null);
        foreach (var attribute in member.Attributes) method.SetCustomAttribute(attribute);
        DefineParameters(method.DefineParameter, member.Parameters);
        if (member.Function >= 0)
        {
            var il = method.GetILGenerator();
            EmitCall(il, () => bodies.Load(il, member.Function, Calling(member.Name, returns, member.At)), isStatic: false, types,
                new bool[types.Length], returns);
        }

        return method;
    }

    // The properties and events that accessors belong to.
    private static void DefineMetadata(TypeBuilder builder, TypeSpec spec,
        Dictionary<MemberSpec, MethodBuilder> methods, Func<MemberSpec, Type[]> parameters)
    {
        foreach (var property in spec.Properties)
        {
            var made = property.Accessors.Where(methods.ContainsKey).ToList();
            var getter = made.FirstOrDefault(a => a.Name.StartsWith("get_", StringComparison.Ordinal));
            var setter = made.FirstOrDefault(a => !a.Name.StartsWith("get_", StringComparison.Ordinal));
            if (getter is null && setter is null) continue;

            var type = property.Type!;
            var indexes = getter is not null ? parameters(getter) : parameters(setter!)[..^1];
            var defined = builder.DefineProperty(property.Name, PropertyAttributes.None, type, indexes);
            if (getter is not null) defined.SetGetMethod(methods[getter]);
            if (setter is not null) defined.SetSetMethod(methods[setter]);
            foreach (var attribute in property.Attributes) defined.SetCustomAttribute(attribute);
        }

        // C# only treats a property with an index as obj[...] if the type says it is its default.
        var indexer = spec.Properties.FirstOrDefault(p => p.Accessors.Any(a => methods.ContainsKey(a)
            && parameters(a).Length > (a.Name.StartsWith("get_", StringComparison.Ordinal) ? 0 : 1)));
        if (indexer is not null && !spec.Attributes.Any(IsDefaultMember))
            builder.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(DefaultMemberAttribute).GetConstructor([typeof(string)])!, [indexer.Name]));

        foreach (var declared in spec.Events)
        {
            var made = declared.Accessors.Where(methods.ContainsKey).ToList();
            if (made.Count == 0) continue;

            var defined = builder.DefineEvent(declared.Name, EventAttributes.None, declared.Type!);
            foreach (var accessor in made)
            {
                if (accessor.Name.StartsWith("add_", StringComparison.Ordinal))
                    defined.SetAddOnMethod(methods[accessor]);
                else defined.SetRemoveOnMethod(methods[accessor]);
            }

            foreach (var attribute in declared.Attributes) defined.SetCustomAttribute(attribute);
        }
    }

    // A type with the type parameters of a generic type and method replaced.
    private static Type Substitute(Type type, IReadOnlyList<Type> ofType, IReadOnlyList<Type> ofMethod)
    {
        if (type.IsGenericMethodParameter)
            return ofMethod.Count > 0 ? ofMethod[type.GenericParameterPosition] : type;
        if (type.IsGenericTypeParameter)
            return ofType.Count > 0 ? ofType[type.GenericParameterPosition] : type;
        if (type.IsByRef) return Substitute(type.GetElementType()!, ofType, ofMethod).MakeByRefType();
        if (type.IsArray)
        {
            var element = Substitute(type.GetElementType()!, ofType, ofMethod);
            return type.IsSZArray ? element.MakeArrayType() : element.MakeArrayType(type.GetArrayRank());
        }

        if (!type.IsGenericType || type.IsGenericTypeDefinition) return type;

        var arguments = type.GetGenericArguments();
        var replaced = arguments.Select(a => Substitute(a, ofType, ofMethod)).ToArray();
        return replaced.SequenceEqual(arguments)
            ? type
            : type.GetGenericTypeDefinition().MakeGenericType(replaced);
    }
}

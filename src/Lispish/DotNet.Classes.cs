using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace Lispish;

/// <summary>What <c>defclass</c> makes a class of: properties, and static methods that run Lispish functions.</summary>
internal sealed record ClassSpec(
    string Name,
    string? Namespace,
    IReadOnlyList<CustomAttributeBuilder> Attributes,
    IReadOnlyList<PropertySpec> Properties,
    IReadOnlyList<MethodSpec> Methods);

internal sealed record PropertySpec(string Name, Type Type, IReadOnlyList<CustomAttributeBuilder> Attributes);

internal sealed record ParameterSpec(string Name, Type Type, IReadOnlyList<CustomAttributeBuilder> Attributes);

internal sealed record MethodSpec(
    string Name,
    IReadOnlyList<ParameterSpec> Parameters,
    Type Returns,
    IReadOnlyList<CustomAttributeBuilder> Attributes,
    Evaluator Evaluator,
    SExprBase Function);

/// <summary>
/// Where the methods of the classes that <c>defclass</c> makes call into Lispish. It is public because the emitted
/// code is in another assembly.
/// </summary>
public static class DefinedMethods
{
    private static readonly List<(Evaluator Evaluator, SExprBase Function, Type Returns)> Entries = [];

    internal static int Register(Evaluator evaluator, SExprBase function, Type returns)
    {
        lock (Entries)
        {
            Entries.Add((evaluator, function, returns));
            return Entries.Count - 1;
        }
    }

    /// <summary>Calls the function that a method stands for.</summary>
    public static object? Invoke(int id, object?[] arguments)
    {
        (Evaluator Evaluator, SExprBase Function, Type Returns) entry;
        lock (Entries) entry = Entries[id];
        return DotNet.CallDefined(entry.Evaluator, entry.Function, arguments, entry.Returns);
    }
}

internal static partial class DotNet
{
    // The namespace of a class that is not defined in a module, and the start of the names of the assemblies of all.
    private const string ClassNamespace = "LispishDefined";

    private static readonly string ClassDirectory =
        Path.Combine(Path.GetTempPath(), $"lispish-{System.Environment.ProcessId}-{Guid.NewGuid():N}");

    private static readonly Dictionary<string, int> ClassNames = new();
    private static int _classes;

    /// <summary>
    /// Makes a public class, saves it as an assembly with a file of its own (as some tools, such as compilers, can
    /// only use an assembly that has one) and loads that. Gives the name to find the type by.
    /// </summary>
    public static string DefineClass(ClassSpec spec)
    {
        var space = spec.Namespace ?? ClassNamespace;
        string typeName;
        int number;
        lock (ClassNames)
        {
            number = ++_classes;
            var full = $"{space}.{spec.Name}";
            var times = ClassNames.GetValueOrDefault(full) + 1;
            ClassNames[full] = times;
            typeName = times == 1 ? spec.Name : $"{spec.Name}_v{times}";
        }

        var assemblyName = $"{ClassNamespace}.{number}";
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(assemblyName), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(assemblyName);
        var builder = module.DefineType($"{space}.{typeName}", TypeAttributes.Public | TypeAttributes.Class,
            typeof(object));
        foreach (var attribute in spec.Attributes) builder.SetCustomAttribute(attribute);

        var fields = spec.Properties.Select(p => DefineProperty(builder, p)).ToArray();
        DefineClassConstructors(builder, spec.Properties, fields);
        foreach (var method in spec.Methods) DefineStaticMethod(builder, method);
        builder.CreateType();

        Directory.CreateDirectory(ClassDirectory);
        var path = Path.Combine(ClassDirectory, assemblyName + ".dll");
        assembly.Save(path);
        var type = AssemblyLoadContext.Default.LoadFromAssemblyPath(path).GetType($"{space}.{typeName}")!;

        var key = $"{spec.Name}#{number}";
        Types[key] = type;
        return key;
    }

    /// <summary>The assemblies that <c>defclass</c> has made, which tools that scan assemblies need to be told of.</summary>
    public static IEnumerable<Assembly> DefinedAssemblies() =>
        AssemblyLoadContext.Default.Assemblies.Where(a => a.GetName().Name?.StartsWith(ClassNamespace + ".") == true);

    private static FieldBuilder DefineProperty(TypeBuilder builder, PropertySpec spec)
    {
        var field = builder.DefineField($"_{spec.Name}", spec.Type, FieldAttributes.Private);
        const MethodAttributes accessor = MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig;
        var getter = builder.DefineMethod($"get_{spec.Name}", accessor, spec.Type, Type.EmptyTypes);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        var setter = builder.DefineMethod($"set_{spec.Name}", accessor, typeof(void), [spec.Type]);
        il = setter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ret);
        var property = builder.DefineProperty(spec.Name, PropertyAttributes.None, spec.Type, null);
        property.SetGetMethod(getter);
        property.SetSetMethod(setter);
        foreach (var attribute in spec.Attributes) property.SetCustomAttribute(attribute);
        return field;
    }

    // One that takes nothing, as serializers and the like need, and one that takes every property in turn.
    private static void DefineClassConstructors(
        TypeBuilder builder, IReadOnlyList<PropertySpec> properties, FieldBuilder[] fields)
    {
        var baseConstructor = typeof(object).GetConstructor(Type.EmptyTypes)!;
        var plain = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, Type.EmptyTypes);
        var il = plain.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, baseConstructor);
        il.Emit(OpCodes.Ret);
        if (properties.Count == 0) return;

        var full = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard,
            properties.Select(p => p.Type).ToArray());
        il = full.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, baseConstructor);
        for (var i = 0; i < fields.Length; i++)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg, i + 1);
            il.Emit(OpCodes.Stfld, fields[i]);
        }

        il.Emit(OpCodes.Ret);
    }

    private static void DefineStaticMethod(TypeBuilder builder, MethodSpec spec)
    {
        // A method that returns a task has the value the function gives wrapped in one.
        var (returns, wrap) = TaskResult(spec.Returns);
        var method = builder.DefineMethod(spec.Name, MethodAttributes.Public | MethodAttributes.Static, spec.Returns,
            spec.Parameters.Select(p => p.Type).ToArray());
        foreach (var attribute in spec.Attributes) method.SetCustomAttribute(attribute);
        for (var i = 0; i < spec.Parameters.Count; i++)
        {
            var parameter = method.DefineParameter(i + 1, ParameterAttributes.None, spec.Parameters[i].Name);
            foreach (var attribute in spec.Parameters[i].Attributes) parameter.SetCustomAttribute(attribute);
        }

        var id = DefinedMethods.Register(spec.Evaluator, spec.Function, returns);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4, id);
        il.Emit(OpCodes.Ldc_I4, spec.Parameters.Count);
        il.Emit(OpCodes.Newarr, typeof(object));
        for (var i = 0; i < spec.Parameters.Count; i++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldarg, i);
            if (spec.Parameters[i].Type.IsValueType) il.Emit(OpCodes.Box, spec.Parameters[i].Type);
            il.Emit(OpCodes.Stelem_Ref);
        }

        il.Emit(OpCodes.Call, typeof(DefinedMethods).GetMethod(nameof(DefinedMethods.Invoke))!);
        if (returns == typeof(void)) il.Emit(OpCodes.Pop);
        else il.Emit(OpCodes.Unbox_Any, returns);
        switch (wrap)
        {
            case Wrap.Result:
                il.Emit(OpCodes.Call, typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(returns));
                break;
            case Wrap.Completed:
                il.Emit(OpCodes.Call, typeof(Task).GetProperty(nameof(Task.CompletedTask))!.GetMethod!);
                break;
        }

        il.Emit(OpCodes.Ret);
    }

    private enum Wrap { None, Result, Completed }

    private static (Type Returns, Wrap Wrap) TaskResult(Type type) =>
        type == typeof(Task) ? (typeof(void), Wrap.Completed)
        : type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>)
            ? (type.GetGenericArguments()[0], Wrap.Result)
            : (type, Wrap.None);

    internal static object? CallDefined(Evaluator evaluator, SExprBase function, object?[] arguments, Type returns) =>
        FromDelegate(evaluator.CallFromDotNet(function, arguments.Select(ToLispish).ToArray()), returns);

    /// <summary>Makes an attribute from its constructor arguments and the values of its named properties.</summary>
    public static CustomAttributeBuilder MakeAttribute(
        Type type, IReadOnlyList<SExprBase> arguments, IReadOnlyList<(string Name, SExprBase Value)> named,
        SourcePosition at)
    {
        foreach (var constructor in type.GetConstructors())
        {
            if (!TryBindAttributeArguments(constructor, arguments, out var converted)) continue;

            var members = new List<MemberInfo>();
            var values = new List<object?>();
            foreach (var (name, value) in named)
            {
                var member = (MemberInfo?)type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                    ?? type.GetField(name, BindingFlags.Public | BindingFlags.Instance)
                    ?? throw new EvalException($"{NameOf(type)} has no property named {name}", at);
                var memberType = member is PropertyInfo p ? p.PropertyType : ((FieldInfo)member).FieldType;
                if (!TryConvert(value, memberType, out var one))
                    throw new EvalException($"{value.ToSyntax()} cannot be the {name} of {NameOf(type)}", at);
                members.Add(member);
                values.Add(one.Value);
            }

            try
            {
                return new CustomAttributeBuilder(constructor, converted,
                    members.OfType<PropertyInfo>().ToArray(),
                    values.Where((_, i) => members[i] is PropertyInfo).ToArray(),
                    members.OfType<FieldInfo>().ToArray(),
                    values.Where((_, i) => members[i] is FieldInfo).ToArray());
            }
            catch (ArgumentException e)
            {
                throw new EvalException($"{NameOf(type)} cannot be given those values: {e.Message}", at);
            }
        }

        throw new EvalException(
            $"{NameOf(type)} has no constructor that takes {string.Join(" ", arguments.Select(a => a.ToSyntax()))}", at);
    }

    // The arguments as the constructor's parameters, where those at the end may be a params array.
    private static bool TryBindAttributeArguments(
        ConstructorInfo constructor, IReadOnlyList<SExprBase> arguments, out object?[] converted)
    {
        var parameters = constructor.GetParameters();
        var isParams = parameters.Length > 0 && parameters[^1].IsDefined(typeof(ParamArrayAttribute));
        var fixedCount = isParams ? parameters.Length - 1 : parameters.Length;
        converted = new object?[parameters.Length];
        if (isParams ? arguments.Count < fixedCount : arguments.Count != fixedCount) return false;

        for (var i = 0; i < fixedCount; i++)
        {
            if (!TryConvert(arguments[i], parameters[i].ParameterType, out var one)) return false;
            converted[i] = one.Value;
        }

        if (!isParams) return true;

        var element = parameters[^1].ParameterType.GetElementType()!;
        var rest = Array.CreateInstance(element, arguments.Count - fixedCount);
        for (var i = fixedCount; i < arguments.Count; i++)
        {
            if (!TryConvert(arguments[i], element, out var one)) return false;
            rest.SetValue(one.Value, i - fixedCount);
        }

        converted[^1] = rest;
        return true;
    }
}

using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace Lispish;

// What reflection says about a type or a method, kept so that a call is not worked out afresh each time it is made.
// Reflection allocates a new array for most of what it is asked, and the answers don't change for a loaded type.
internal static partial class DotNet
{
    private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    private static readonly ConcurrentDictionary<Type, TypeProfile> TypeProfiles = new();
    private static readonly ConcurrentDictionary<MethodBase, MethodProfile> MethodProfiles = new();
    private static readonly ConcurrentDictionary<ClosedKey, MethodInfo?> ClosedMethods = new();

    // A type that is still being made, or built from one, can be given more members, so nothing is remembered of it.
    // Nor of one that may be unloaded, which remembering it would prevent.
    private static readonly Type RuntimeTypeType = typeof(object).GetType();

    private static bool IsFixed(Type type) => type.GetType() == RuntimeTypeType && !type.IsCollectible;

    // What is in the dictionary is fixed, and asking whether a type is costs more than finding it there.
    private static TypeProfile ProfileOf(Type type) =>
        TypeProfiles.TryGetValue(type, out var kept) ? kept
        : IsFixed(type) ? TypeProfiles.GetOrAdd(type, static t => new TypeProfile(t))
        : new TypeProfile(type);

    /// <summary>The answers that are asked of a type again and again. A name's answer is found the first time.</summary>
    private sealed class TypeProfile(Type type)
    {
        private readonly ConcurrentDictionary<string, MemberInfo[]> _instance = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, MemberInfo[]> _static = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, MethodBase[]> _callable = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, PropertyInfo[]> _indexers = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, MethodInfo[]> _operators = new(StringComparer.Ordinal);
        private readonly Lazy<ConstructorInfo[]> _constructors = new(type.GetConstructors);
        private readonly Lazy<MethodInfo[]> _conversions = new(() => type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name is "op_Implicit" or "op_Explicit").ToArray());

        private readonly ConcurrentDictionary<BindingFlags, MemberInfo[]> _all = new();
        private readonly Lazy<Type?> _elementType = new(() => FindElementType(type));
        private readonly Lazy<(Type, ConstructorInfo)?> _collection = new(() => FindCollection(type));

        // What a list given to a parameter of this type is made into; see ElementTypeFor and CollectionFor.
        public Type? ElementType => _elementType.Value;

        public (Type Element, ConstructorInfo Constructor)? Collection => _collection.Value;

        // Looked up for every member that is used, so the factories take their state: a lambda that reads the type
        // would be a new delegate each time.
        public MemberInfo[] All(BindingFlags flags) =>
            _all.GetOrAdd(flags, static (f, t) => t.GetMembers(f), type);

        public MemberInfo[] Instance(string name) =>
            _instance.GetOrAdd(name, static (n, t) => FindInstanceMembers(t, n), type);

        public MemberInfo[] Static(string name) =>
            _static.GetOrAdd(name, static (n, t) => t.GetMember(n, StaticFlags), type);

        // The methods that .Name may call, and the getters of indexers, which take arguments as methods do. The same
        // array each time, so that a choice among them can be recognised.
        public MethodBase[] Callable(string name) => _callable.GetOrAdd(name, static (n, profile) =>
            profile.Instance(n).OfType<MethodInfo>()
                .Where(m => !m.IsSpecialName)
                .Concat(profile.Indexers(n).Select(p => p.GetGetMethod()).OfType<MethodInfo>())
                .ToArray<MethodBase>(), this);

        public PropertyInfo[] Indexers(string name) =>
            _indexers.GetOrAdd(name, static (n, t) => FindIndexers(t, n), type);

        // The operators of a name, such as op_Addition, that the type declares or inherits.
        public MethodInfo[] Operators(string name) =>
            _operators.GetOrAdd(name, static (n, t) => FindOperators(t, n), type);

        public ConstructorInfo[] Constructors => _constructors.Value;

        public MethodInfo[] Conversions => _conversions.Value;
    }

    private static MethodInfo[] FindOperators(Type type, string name) => type.GetMethods(StaticFlags)
        .Where(m => m.Name == name && m.IsSpecialName && !m.ContainsGenericParameters)
        .ToArray();

    // An interface doesn't report the members of those it extends.
    private static MemberInfo[] FindInstanceMembers(Type type, string name)
    {
        var members = type.GetMember(name, InstanceFlags);
        if (members.Length > 0) return members;

        // A class doesn't report the default implementations it gets from an interface.
        if (!type.IsInterface)
            return type.GetInterfaces().SelectMany(i => i.GetMember(name, InstanceFlags))
                .Where(m => m is MethodInfo { IsAbstract: false }
                    || m is PropertyInfo property && property.GetAccessors().All(a => !a.IsAbstract))
                .ToArray();

        var inherited = type.GetInterfaces().SelectMany(i => i.GetMember(name, InstanceFlags)).ToArray();
        return inherited.Length > 0 ? inherited : typeof(object).GetMember(name, InstanceFlags);
    }

    private static PropertyInfo[] FindIndexers(Type type, string name) => (type.IsInterface
            ? type.GetInterfaces().Prepend(type)
            : [type])
        .SelectMany(t => t.GetProperties(InstanceFlags))
        .Where(p => p.Name == name && p.GetIndexParameters().Length > 0)
        .ToArray();

    private static MemberInfo[] StaticMembersOf(Type type, string name) => ProfileOf(type).Static(name);

    /// <summary>The public static members of a name, including those inherited, as <c>Type:Member</c> reads them.</summary>
    internal static MemberInfo[] StaticMembers(Type type, string name) => StaticMembersOf(type, name);

    /// <summary>Every public member of a type of the kind the flags ask for. Shared, so it must not be changed.</summary>
    internal static MemberInfo[] MembersOf(Type type, BindingFlags flags) => ProfileOf(type).All(flags);

    private static MethodInfo[] OperatorsOf(Type type, string name) => ProfileOf(type).Operators(name);

    private static ConstructorInfo[] ConstructorsOf(Type type) => ProfileOf(type).Constructors;

    private static MethodInfo[] ConversionsOf(Type type) => ProfileOf(type).Conversions;

    /// <summary>What a method's parameters are, and what is made of them whenever it is called.</summary>
    private sealed class MethodProfile
    {
        public MethodProfile(MethodBase method)
        {
            Parameters = method.GetParameters();
            ValueTypes = Array.ConvertAll(Parameters, ValueType);
            OutOnly = Array.ConvertAll(Parameters, IsOutOnly);
            Inputs = Parameters.Where(p => !IsOutOnly(p)).ToArray();
            Outputs = Parameters.Where(p => p.ParameterType.IsByRef && (p.IsOut || !p.IsIn))
                .Select(p => p.Position)
                .ToArray();
            ContainsGenericParameters = method.ContainsGenericParameters;
            HasParamArray = Parameters is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute));
            CanBeCalled = !Parameters.Any(p => ValueType(p) is { IsPointer: true }
                || ValueType(p).IsByRefLike && (p.ParameterType.IsByRef || !IsSpan(p.ParameterType)));
            UsesSpans = Parameters.Any(p => IsSpan(p.ParameterType))
                || method is MethodInfo { ReturnType: var returns } && IsSpan(returns);
            GenericArity = method is MethodInfo { IsGenericMethodDefinition: true } definition
                ? definition.GetGenericArguments().Length
                : 0;
        }

        // Shared, as reflection would otherwise copy them each time, so none of these may be changed.
        public ParameterInfo[] Parameters { get; }

        // The type that each parameter's argument is converted to, and whether it takes none.
        public Type[] ValueTypes { get; }

        public bool[] OutOnly { get; }

        // The parameters that take an argument: all but the out-only ones.
        public ParameterInfo[] Inputs { get; }

        // The positions of the out and ref parameters, whose values the call gives back.
        public int[] Outputs { get; }

        public bool ContainsGenericParameters { get; }

        public bool HasParamArray { get; }

        // Spans can be passed, but not by reference, and pointers not at all.
        public bool CanBeCalled { get; }

        public bool UsesSpans { get; }

        public int GenericArity { get; }
    }

    private static MethodProfile ProfileOf(MethodBase method) =>
        MethodProfiles.TryGetValue(method, out var kept) ? kept
        : IsFixed(method.DeclaringType ?? typeof(object)) && !MayUnload(method)
        ? MethodProfiles.GetOrAdd(method, static m => new MethodProfile(m))
        : new MethodProfile(method);

    // A method inherited by a type that may be unloaded keeps that type loaded, though its own type stays.
    private static bool MayUnload(MethodBase method) =>
        method.IsCollectible || method.ReflectedType is { IsCollectible: true };

    // The generic method with its type arguments, or null if they don't meet its constraints.
    private static MethodInfo? CloseOver(MethodInfo definition, Type[] arguments)
    {
        if (MayUnload(definition) || !arguments.All(IsFixed)) return MakeClosed(definition, arguments);
        return ClosedMethods.GetOrAdd(new ClosedKey(definition, arguments), static key => MakeClosed(key.Definition, key.Arguments));
    }

    private static MethodInfo? MakeClosed(MethodInfo definition, Type[] arguments)
    {
        try
        {
            return definition.MakeGenericMethod(arguments);
        }
        catch (ArgumentException) // the arguments don't meet its constraints
        {
            return null;
        }
    }

    private static readonly ConcurrentDictionary<Type, Func<Task, Evaluator?, Task>> ConvertResults = new();
    private static readonly ConcurrentDictionary<Type, MethodInfo> FromResults = new();
    private static readonly ConcurrentDictionary<Type, Func<object, Task>> ValueTaskConversions = new();
    private static readonly ConcurrentDictionary<Type, Func<Task, object?>> TaskResults = new();

    // Waits for a task, and converts what it gave to the type.
    private static Func<Task, Evaluator?, Task> ConvertResultFor(Type value) => ConvertResults.GetOrAdd(value, static v =>
        typeof(DotNet).GetMethod(nameof(ConvertResult), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(v).CreateDelegate<Func<Task, Evaluator?, Task>>());

    private static MethodInfo FromResultFor(Type value) => FromResults.GetOrAdd(value, static v =>
        typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(v));

    /// <summary>The task that a <c>ValueTask&lt;T&gt;</c> of any T stands for.</summary>
    internal static Task AsTask(object valueTask) => ValueTaskConversions.GetOrAdd(valueTask.GetType(), static type =>
    {
        var parameter = Expression.Parameter(typeof(object));
        return Expression.Lambda<Func<object, Task>>(Expression.Call(
            Expression.Convert(parameter, type), nameof(ValueTask<int>.AsTask), null), parameter).Compile();
    })(valueTask);

    /// <summary>The result of a task of a type, which may be private to .NET, so that only reflection can say it.</summary>
    internal static object? ResultOfTask(Task task, Type taskType) => TaskResults.GetOrAdd(taskType, static type =>
    {
        var getter = type.GetProperty(nameof(Task<int>.Result))!.GetMethod!;
        return task => getter.Invoke(task, null);
    })(task);

    private readonly record struct ClosedKey(MethodInfo Definition, Type[] Arguments) : IEquatable<ClosedKey>
    {
        public bool Equals(ClosedKey other) => Definition == other.Definition && SameItems(Arguments, other.Arguments);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Definition);
            foreach (var argument in Arguments) hash.Add(argument);
            return hash.ToHashCode();
        }
    }
}

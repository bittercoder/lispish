using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Lispish;

// The assemblies that classes and interfaces are made in, what their methods do when .NET calls them, and attributes.
internal static partial class DotNet
{
    // The namespace of a type that is not defined in a module, and the start of the names of the assemblies of all.
    private const string ClassNamespace = "LispishDefined";

    // Enums and exceptions are found by the names they were given, and no program writes the namespace of the others.
    private static bool IsListed(Type type) => !IsDefinedByName(type) && type.Namespace != ClassNamespace;

    /// <summary>Whether a program made the type.</summary>
    public static bool IsProgramMade(Type type) =>
        type.Assembly.FullName?.StartsWith(ClassAssemblyPrefix, StringComparison.Ordinal) == true;

    private static readonly string ClassDirectory =
        Path.Combine(Path.GetTempPath(), $"lispish-{System.Environment.ProcessId}-{Guid.NewGuid():N}");

    // The folder is made when the first class is saved, and removed when the process ends: nothing needs the files
    // after that. A file that is still loaded cannot be deleted on Windows, and is left to the system's temp cleaning.
    private static readonly Lazy<string> SavedClasses = new(() =>
    {
        Directory.CreateDirectory(ClassDirectory);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(ClassDirectory, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        };
        return ClassDirectory;
    });

    private static readonly Dictionary<string, int> ClassNames = new();
    private static int _classes;

    /// <summary>
    /// A type being made, in an assembly of its own. It is saved as a file (as some tools, such as compilers, can only
    /// use an assembly that has one) and loaded from that.
    /// </summary>
    private sealed class NewAssembly
    {
        private readonly PersistedAssemblyBuilder _assembly;
        private readonly string _assemblyName;
        private readonly string _name;
        private readonly int _number;
        private readonly AssemblyLoadContext _context;
        private readonly EnumBuilder? _enum;

        public NewAssembly(AssemblyLoadContext context, string? space, string name, TypeAttributes attributes,
            int arity = 0, Type? enumOf = null, bool numbered = true)
        {
            _context = context;
            space ??= ClassNamespace;
            lock (ClassNames) _number = ++_classes;
            _name = name;
            _assemblyName = $"{ClassNamespace}.{_number}";
            _assembly = new PersistedAssemblyBuilder(new AssemblyName(_assemblyName), typeof(object).Assembly);
            var module = _assembly.DefineDynamicModule(_assemblyName);
            // An enum or exception is not found by its name, so one that is defined again keeps it.
            var full = numbered ? Unused(space, name) : $"{space}.{name}";
            if (enumOf is null) Builder = module.DefineType(arity == 0 ? full : $"{full}`{arity}", attributes);
            else _enum = module.DefineEnum(full, attributes, enumOf);
        }

        // The full name for a type, with a number after it where one has had the name before.
        private static string Unused(string space, string name)
        {
            lock (ClassNames)
            {
                var full = $"{space}.{name}";
                var times = ClassNames.GetValueOrDefault(full) + 1;
                ClassNames[full] = times;
                return times == 1 ? full : $"{full}_v{times}";
            }
        }

        /// <summary>The type being made, unless it is an enum.</summary>
        public TypeBuilder Builder { get; } = null!;

        /// <summary>The enum being made, where one is.</summary>
        public EnumBuilder Enum => _enum!;

        private readonly System.Collections.Generic.List<TypeBuilder> _others = [];

        /// <summary>Another type in the same assembly, which is saved and loaded with the first.</summary>
        public TypeBuilder Also(string name, TypeAttributes attributes)
        {
            var made = ((ModuleBuilder)Builder.Module).DefineType(Unused(Builder.Namespace!, name), attributes);
            _others.Add(made);
            return made;
        }

        /// <summary>Saves and loads the finished type.</summary>
        public Type Load()
        {
            var name = _enum?.CreateTypeInfo().FullName ?? Builder.CreateType().FullName!;
            foreach (var other in _others) other.CreateType();
            var path = Path.Combine(SavedClasses.Value, _assemblyName + ".dll");
            _assembly.Save(path);
            if (!_context.IsCollectible) CollectibleTypes.RequireNoneUsedBy(path);
            return _context.LoadFromAssemblyPath(path).GetType(name)!;
        }

        /// <summary>Gives the name to find the loaded type by.</summary>
        public string Publish(Type type)
        {
            // A generic type's name ends in its brackets, so that type arguments can be written after the name.
            var arity = type.IsGenericTypeDefinition ? type.GetGenericArguments().Length : 0;
            var key = $"{_name}#{_number}" + (arity == 0 ? "" : $"<{new string(',', arity - 1)}>");
            Types[key] = type;
            return key;
        }
    }

    /// <summary>Gives the name to find a record's class by.</summary>
    public static string PublishRecord(string name, Type type)
    {
        string key;
        lock (ClassNames) key = $"{name}#{++_classes}";
        Types[key] = type;
        return key;
    }

    /// <summary>Forgets names that types were published under.</summary>
    public static void ForgetTypes(IEnumerable<string> names)
    {
        foreach (var name in names) Types.TryRemove(name, out _);
    }

    /// <summary>The assemblies that <c>defclass</c> has made, which tools that scan assemblies need to be told of.</summary>
    public static IEnumerable<Assembly> DefinedAssemblies() =>
        AssemblyLoadContext.All.SelectMany(context => context.Assemblies).Where(a => a.GetName().Name?.StartsWith(ClassNamespace + ".") == true);

    internal static object? CallDefined(
        MethodEntry entry, object? self, object?[] arguments, Type returns, Type?[]? byRef)
    {
        // What returns nothing may be a callback that nothing catches the errors of, so it does nothing.
        if (entry.Evaluator is not { IsDisposed: false } evaluator)
            return returns == typeof(void) ? null : throw Disposed();

        var given = arguments.Where((_, i) => !entry.Outputs.Contains(i)).Select(ToLispish);
        if (self is not null) given = given.Prepend(ToLispish(self));
        SExprBase result;
        try
        {
            result = evaluator.CallFromDotNet(entry.Function, given.ToArray());
        }
        catch (Exception e) when (returns == typeof(void) && StoppedByDisposal(e, evaluator))
        {
            return null;
        }

        // What the function gave may still have to be made into a delegate, which needs to know whose it is.
        var outer = Evaluator.Current;
        Evaluator.Current = evaluator;
        try
        {
            return Returned(entry, result, returns, byRef, arguments);
        }
        catch (EvalException e) when (!e.Position.IsKnown && entry is { Written.Length: 0, Function: ClosureValue body })
        {
            throw WrongReturn(e, entry.Member, body, result, returns);
        }
        finally
        {
            Evaluator.Current = outer;
        }
    }

    // A method whose body gives a value of another type is shown at the last thing the body does.
    private static EvalException WrongReturn(
        EvalException error, string? member, ClosureValue function, SExprBase result, Type returns)
    {
        var last = function.Body.IsEmpty ? null : function.Body[^1];
        if (last is not { Position.IsKnown: true }) return error;

        var expected = Blame.TypeName(TaskValue(returns) ?? returns);
        // defendpoints makes up the names of its methods, such as Get_todos, which no one has written.
        var endpoint = member?.Split('_') is [("Get" or "Post" or "Put" or "Delete" or "Patch" or "Head" or "Options"), _, ..];
        var name = endpoint ? "this endpoint" : member ?? "the method";
        return new EvalException(
            $"{name} returns {expected}, but its body gave {result.ToSyntax()}", last.Position, error.InnerException)
        {
            Explain = _ => new Diagnostic("Wrong return value")
            {
                Primary = new Label(default, $"this gives {Blame.Describe(result)}"),
                ExpectedIntro = $"{name} is written to return:",
                Expected = expected,
                ActualIntro = "But its body gave:",
                Actual = Blame.Shown(result),
                Hint = "Give a value of that type at the end of the body, or change the type it is written to return."
            }
        };
    }

    // Whether what a method's body gives is dropped, as that of one that returns void is.
    internal static bool DropsResult(Type returns) => (TaskValue(returns) ?? returns) == typeof(void);

    // Whether a method's body may give nil, as Returned converts it. A task takes what its value does.
    internal static bool TakesNilResult(Type returns) =>
        DropsResult(returns)
        || (TaskValue(returns) ?? returns) is var value
        && (!value.IsValueType || Nullable.GetUnderlyingType(value) is not null);

    // What a method gives back, and writes to its out and ref parameters, from what its function gave.
    private static object? Returned(
        MethodEntry entry, SExprBase result, Type returns, Type?[]? byRef, object?[] arguments)
    {
        var (value, wrap) = TaskResult(returns);
        if (entry.Written.Length == 0) return wrap(result);

        var count = entry.Written.Length + (value == typeof(void) ? 0 : 1);
        if (result is not List list || list.Count != count)
            throw new EvalException(
                $"A method with out or ref parameters must return a list of {count} values, not {result.ToSyntax()}",
                default);

        var next = count - entry.Written.Length;
        foreach (var position in entry.Written)
        {
            arguments[position] = TryConvert(list[next], byRef![position]!, out var converted)
                ? converted.Value
                : throw new EvalException(
                    $"{list[next].ToSyntax()} cannot be written to an out or ref parameter", default);
            next++;
        }

        return wrap(value == typeof(void) ? NilValue.Instance : list[0]);
    }

    // What a task or value task of this type has as its result, which is void if it has none, or null if it is neither.
    private static Type? TaskValue(Type type)
    {
        if (type == typeof(Task) || type == typeof(ValueTask)) return typeof(void);
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : null;
        return definition == typeof(Task<>) || definition == typeof(ValueTask<>) ? type.GetGenericArguments()[0] : null;
    }

    // Says how a method calls its function, having checked that it can, if the function is an async one.
    private static Func<MethodEntry, MethodEntry> Calling(string? name, Type returns, SourcePosition at,
        Func<MethodEntry, MethodEntry>? shape = null) => entry =>
    {
        var shaped = (shape?.Invoke(entry) ?? entry) with { Member = name };
        if (TaskValue(returns) is not null && shaped.Written.Length == 0)
            shaped = shaped with { Function = entry.Evaluator!.AsyncMethod(shaped.Function) };
        if (shaped.Function is not BuiltinFunction { Async: not null }) return shaped;
        if (TaskValue(returns) is null)
        {
            var which = name is null ? "a constructor returns nothing"
                : $"{name} returns {(returns == typeof(void) ? "void" : NameOf(returns))}";
            throw new EvalException(
                $"await can only be used in a method that returns a Task or ValueTask, and {which}", at);
        }

        return shaped.Written.Length == 0
            ? shaped
            : throw new EvalException("await cannot be used in a method with out or ref parameters", at);
    };

    // What the function gives is the value of a task, for a method that returns one, unless it is already a task. One
    // whose result is of another type, as an async function's is, is turned into what is wanted when it finishes.
    private static (Type Value, Func<SExprBase, object?> Wrap) TaskResult(Type returns)
    {
        var value = TaskValue(returns);
        if (value is null) return (returns, result => FromDelegate(result, returns));

        var definition = returns.IsGenericType ? returns.GetGenericTypeDefinition() : null;
        var evaluator = Evaluator.Current;
        return (value, result =>
        {
            if (result is DotNetObject { Value: var made } && returns.IsInstanceOfType(made)) return made;
            var pending = Evaluator.TaskOf(result);
            if (pending is not null && returns == typeof(ValueTask)) return new ValueTask(pending);
            if (pending is not null && value != typeof(void) && !typeof(Task<>).MakeGenericType(value).IsInstanceOfType(pending))
                pending = ConvertResultFor(value)(pending, evaluator ?? Evaluator.Current);
            if (pending is not null)
                return definition == typeof(ValueTask<>) ? Activator.CreateInstance(returns, pending) : pending;

            var inner = FromDelegate(result, value);
            if (returns == typeof(Task)) return Task.CompletedTask;
            if (returns == typeof(ValueTask)) return default(ValueTask);
            return definition == typeof(ValueTask<>)
                ? Activator.CreateInstance(returns, inner)
                : FromResultFor(value).Invoke(null, [inner]);
        });
    }

    private static async Task<T> ConvertResult<T>(Task task, Evaluator? evaluator)
    {
        await task.ConfigureAwait(false);
        var result = Evaluator.ResultOf(task);
        // Making a delegate of a function, say, needs to know which evaluator it is for.
        var outer = Evaluator.Current;
        Evaluator.Current = evaluator;
        try
        {
            if (typeof(T) == typeof(bool)) return (T)(object)Evaluator.Answer(result, "a .NET delegate", default);
            return TryConvert(result, typeof(T), out var converted)
                ? (T)converted.Value!
                : throw new EvalException(
                    $"A task of {NameOf(typeof(T))} was expected, but its result was {result.ToSyntax()}", default);
        }
        finally
        {
            Evaluator.Current = outer;
        }
    }

    private static ObjectDisposedException Disposed() => new(nameof(Evaluator));

    internal static object?[] CallBaseArguments(MethodEntry entry, object?[] arguments, Type[] takes)
    {
        var evaluator = entry.Evaluator ?? throw Disposed();
        var result = evaluator.CallFromDotNet(entry.Function, arguments.Select(ToLispish).ToArray());
        var values = result is List list ? list.ToArray() : [];
        return values.Select((value, i) => TryConvert(value, takes[i], out var converted)
            ? converted.Value
            : throw new EvalException(
                $"{value.ToSyntax()} cannot be passed to the base constructor as {NameOf(takes[i])}",
                default)).ToArray();
    }

    // Which attributes name a default member, as a built attribute doesn't say what it is.
    private static readonly ConditionalWeakTable<CustomAttributeBuilder, Type> DefaultMembers = new();

    private static bool IsDefaultMember(CustomAttributeBuilder attribute) => DefaultMembers.TryGetValue(attribute, out _);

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
                var made = new CustomAttributeBuilder(constructor, converted,
                    members.OfType<PropertyInfo>().ToArray(),
                    values.Where((_, i) => members[i] is PropertyInfo).ToArray(),
                    members.OfType<FieldInfo>().ToArray(),
                    values.Where((_, i) => members[i] is FieldInfo).ToArray());
                if (type == typeof(DefaultMemberAttribute)) DefaultMembers.Add(made, type);
                return made;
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

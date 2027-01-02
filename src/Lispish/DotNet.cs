using System.Collections;
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>A .NET object that has no Lispish equivalent.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record DotNetObject(object Value) : AtomBase
{
    internal override string KindName => Value is { } inner ? Blamed.ObjectTypeName(inner.GetType()) : "value";

    internal override bool TryWriteJson(System.Text.Json.Utf8JsonWriter writer, System.Text.Json.JsonSerializerOptions options)
    {
        System.Text.Json.JsonSerializer.Serialize(writer, Value, Value.GetType(), options);
        return true;
    }

    // So that a Guid or DateTime key can be read back. An enum is read from what it prints as.
    internal override string? JsonKey(System.Text.Json.JsonSerializerOptions options)
    {
        if (Value is Enum) return null;
        try
        {
            var written = System.Text.Json.JsonSerializer.SerializeToElement(Value, Value.GetType(), options);
            return written.ValueKind == System.Text.Json.JsonValueKind.String ? written.GetString() : null;
        }
        // Any failure, such as a cycle or a property that throws, leaves the key as it prints.
        catch (Exception)
        {
            return null;
        }
    }

    public override string ToSyntax()
    {
        if (Value is System.Numerics.Complex complex) return $"#C({Part(complex.Real)} {Part(complex.Imaginary)})";

        if (Value is Task) return "#<task>";
        if (Value is Enum named && DotNet.EnumSyntax(named) is { } written) return written;
        // The object may be of a private class, so it is named by the nearest type that Lispish code could name.
        var type = Value.GetType();
        while (!type.IsVisible) type = type.BaseType!;
        return $"#<{DotNet.NameOf(type)}>";
    }

    private const int MaxShown = 100;

    [ThreadStatic] private static int t_nesting;

    /// <summary>
    /// A .NET collection with what it holds, for one whose own ToString only gives its type's name; null for any other
    /// object. A sequence that has not been read, such as a LINQ query, is not read to show it.
    /// </summary>
    internal string? CollectionText()
    {
        var type = Value.GetType();
        if (Value is not IEnumerable items || type.GetMethod(nameof(ToString), Type.EmptyTypes)!.DeclaringType != typeof(object))
            return null;
        var counted = Value is ICollection || type.GetInterfaces().Any(i =>
            i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>));
        if (!counted) return type.IsVisible ? null : "#<sequence>";

        var name = type.IsArray ? DotNet.NameOf(type) : DotNet.Unmarked(type).Name.Split('`')[0];
        if (t_nesting >= 3) return $"#<{name} ...>";
        t_nesting++;
        try
        {
            var shown = new List<string>();
            foreach (var item in Value is IDictionary dictionary ? DotNetCollections.Entries(dictionary).Cast<object?>() : items.Cast<object?>())
            {
                if (shown.Count == MaxShown)
                {
                    shown.Add("...");
                    break;
                }

                shown.Add(item is DictionaryEntry entry
                    ? $"{DotNet.ToLispish(entry.Key).ToSyntax()} {DotNet.ToLispish(entry.Value).ToSyntax()}"
                    : DotNet.ToLispish(item).ToSyntax());
            }

            var all = string.Join(' ', shown);
            return Value is IDictionary ? $"#<{name} {{{all}}}>" : $"#<{name} ({all})>";
        }
        catch (InvalidOperationException) // changed by another thread while it was read
        {
            return $"#<{name}>";
        }
        finally
        {
            t_nesting--;
        }
    }

    // A whole part is written without a point, as Common Lisp writes an integer part: #C(7 -2). Negative zero keeps its sign.
    private static string Part(double value) => value % 1 == 0 && Math.Abs(value) < 1e15 && !(value == 0 && double.IsNegative(value))
        ? ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture)
        : new DoubleValue(value).ToSyntax();
}

/// <summary>Finds .NET types and members, and turns the values they give into Lispish values.</summary>
internal static partial class DotNet
{
    [GeneratedRegex(@"_v\d+(?=`|$)")]
    private static partial Regex Redefinition();

    [GeneratedRegex(@"`\d+")]
    private static partial Regex GenericArity();

    private static readonly ConcurrentDictionary<string, Type> Types = new();

    // The names that were not found, each with how many assemblies had been loaded when it was looked for.
    private static readonly ConcurrentDictionary<string, int> Misses = new();
    private static int _assemblies;

    // The C# names for types, which can be written wherever a type is named.
    private static readonly Dictionary<string, Type> Keywords = new()
    {
        ["string"] = typeof(string), ["int"] = typeof(int), ["long"] = typeof(long), ["bool"] = typeof(bool),
        ["double"] = typeof(double), ["float"] = typeof(float), ["decimal"] = typeof(decimal),
        ["byte"] = typeof(byte), ["char"] = typeof(char), ["short"] = typeof(short), ["object"] = typeof(object),
        ["void"] = typeof(void), ["guid"] = typeof(Guid), ["datetime"] = typeof(DateTime)
    };

    /// <summary>The C# names of types, such as int and string, which can be written wherever a type is named.</summary>
    public static IEnumerable<string> KeywordNames => Keywords.Keys;

    /// <summary>
    /// Finds a public type by its full name in the loaded assemblies. Any such type may be used; this is the one
    /// place to restrict that.
    /// </summary>
    public static bool TryFindType(string name, out Type type)
    {
        if (Types.TryGetValue(name, out type!)) return true;
        if (Keywords.TryGetValue(name, out type!)) return true;

        // A type that is known by a published name, such as a record's, is not found in an assembly as an array of itself.
        if (name.EndsWith("[]", StringComparison.Ordinal) && TryFindType(name[..^2], out var item))
        {
            type = item.MakeArrayType();
            if (!type.IsCollectible) Types[name] = type;
            return true;
        }

        if (TypeNames.TrySplitGeneric(name, out var definition, out var arguments))
        {
            if (!TryMakeGeneric(definition, arguments, out type)) return false;
            if (!type.IsCollectible) Types[name] = type;
            return true;
        }

        // A miss is remembered only until an assembly is loaded, as that may have the type.
        var generation = Volatile.Read(ref _assemblies);
        if (Misses.TryGetValue(name, out var missed) && missed == generation) return false;
        var metadataName = MetadataName(name);
        if (!TryFindLoaded(metadataName, out type) && !TryFindNested(metadataName, out type))
        {
            LoadFramework();
            generation = Volatile.Read(ref _assemblies); // what loading the framework added is searched next
            if (!TryFindLoaded(metadataName, out type) && !TryFindNested(metadataName, out type))
            {
                if (Misses.Count < 10_000) Misses[name] = generation;
                return false;
            }
        }

        // What may be unloaded is not remembered, as that would keep it loaded.
        if (!type.IsCollectible) Types[name] = type;
        return true;
    }

    // Such as List<System.Int32>: the definition List<> with each of the arguments found in turn.
    private static bool TryMakeGeneric(string definition, IReadOnlyList<string> arguments, out Type type)
    {
        type = null!;
        if (!TryFindType(definition, out var open)) return false;

        var found = new Type[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
            if (!TryFindArgument(arguments[i], out found[i]!))
                return false;

        try
        {
            type = open.MakeGenericType(found);
            return true;
        }
        catch (ArgumentException) // the arguments don't meet its constraints
        {
            return false;
        }
    }

    // The type that a written name means where .NET's is wanted: one of .NET's, or else one that Lispish's name is
    // another way to write, such as String. Aliases are expanded by the caller.
    public static bool TryFindWritten(string name, out Type type)
    {
        if (TryFindType(name, out type)) return true;
        type = BuiltInType.Converted(name)!;
        return type is not null;
    }

    // A type argument may also be Integer, which is then long.
    public static bool TryFindArgument(string name, out Type type)
    {
        if (name != "Integer" || TryFindType(name, out type)) return TryFindWritten(name, out type);
        type = typeof(long);
        return true;
    }

    private static bool TryFindLoaded(string name, out Type type)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            // Enums and exceptions that programs define are found only by the names they were given.
            if (assembly.GetType(name) is not { IsVisible: true } found || IsDefinedByName(found)) continue;
            type = found;
            return true;
        }

        type = null!;
        return false;
    }

    // .NET calls a nested type Outer+Inner, but it is written Outer.Inner as in C#. The last dots are the ones that
    // can stand for a +, so they are tried first.
    private static bool TryFindNested(string name, out Type type)
    {
        var chars = name.ToCharArray();
        for (var i = chars.Length - 1; i > 0; i--)
        {
            if (chars[i] != '.') continue;
            chars[i] = '+';
            if (TryFindLoaded(new string(chars), out type)) return true;
        }

        type = null!;
        return false;
    }

    // "List<>" and "Dictionary<,>" are what .NET calls List`1 and Dictionary`2.
    private static string MetadataName(string name)
    {
        var open = name.IndexOf('<');
        if (open < 0 || !name.EndsWith('>')) return name;
        var commas = name.AsSpan(open + 1, name.Length - open - 2);
        return commas.ContainsAnyExcept(',') ? name : $"{name[..open]}`{commas.Length + 1}";
    }

    private static readonly Lazy<bool> Framework = new(() =>
    {
        var directory = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
        foreach (var file in Directory.EnumerateFiles(directory, "*.dll"))
        {
            try
            {
                Assembly.Load(new AssemblyName(Path.GetFileNameWithoutExtension(file)));
            }
            catch (Exception e) when (e is BadImageFormatException or FileLoadException or FileNotFoundException)
            {
                // Not every file there is a .NET assembly that can be loaded.
            }
        }

        return true;
    });

    /// <summary>Loads the runtime's own libraries, once, so that everything in them can be found.</summary>
    public static void LoadFramework() => _ = Framework.Value;

    /// <summary>A number that goes up as assemblies are loaded, for what was not found to be looked for again.</summary>
    internal static int AssembliesLoaded => Volatile.Read(ref _assemblies);

    internal static Type? FindTypeOrNull(string name) => TryFindType(name, out var type) ? type : null;

    public static Type FindType(string name, SourcePosition at) =>
        TryFindType(name, out var type) ? type : throw UnknownType(name, at);

    private static readonly ConcurrentDictionary<(Type, string, string), BuiltinFunction> StaticMethods = new();

    /// <summary>
    /// The value of the static property or field that <c>Type:Member</c> names, read afresh every time, or the
    /// function that calls the static methods of that name.
    /// </summary>
    public static SExprBase ReadStatic(Symbol symbol)
    {
        var at = symbol.Position;
        var type = StaticType(symbol);
        string name;
        Type[]? typeArguments;
        try
        {
            (name, typeArguments) = SplitMethodName(symbol.Name);
        }
        catch (EvalException e)
        {
            throw e.At(at);
        }

        var members = StaticMembersOf(type, name);
        if (Array.Find(members, IsValueMember) is { } value) return ReadStaticValue(symbol, value);

        if (Array.Exists(members, static m => m is EventInfo))
            throw new EvalException($"{symbol.ToSyntax()} is an event; use add! or remove!", at);

        if (Array.Exists(members, static m => m is MethodInfo { IsSpecialName: false }))
            // Not kept where the function would hold a type that may be unloaded, the type's own or one given to it.
            return type.IsCollectible || typeArguments is not null && Array.Exists(typeArguments, static t => t.IsCollectible)
                ? MethodFunction(symbol, members, typeArguments)
            : StaticMethods.GetOrAdd((type, symbol.Package!, symbol.Name),
                static (_, found) => MethodFunction(found.symbol, found.members, found.typeArguments),
                (symbol, members, typeArguments));

        throw UnknownMember(type, name, true, at, $"{symbol.Package} has no public static member named {symbol.Name}");
    }

    // The member's name is built from the symbol only if the read fails.
    private static SExprBase ReadStaticValue(Symbol symbol, MemberInfo member)
    {
        try
        {
            return Guard((symbol, member), static read => read.symbol.ToSyntax(),
                static read => ToLispish(ValueOf(read.member, null)));
        }
        catch (EvalException e)
        {
            throw e.At(symbol.Position);
        }
    }

    private static BuiltinFunction MethodFunction(Symbol symbol, MemberInfo[] members, Type[]? typeArguments)
    {
        // A type that a program made is found by its name and a number, which the program did not write.
        var name = Numbering().Replace(symbol.ToSyntax(), "");
        MethodBase[] methods = members.OfType<MethodInfo>().Where(m => !m.IsSpecialName).ToArray<MethodBase>();
        var function = new BuiltinFunction(name, (args, _) => Invoke(methods, null, args, name, typeArguments))
        {
            TakesTypes = true
        };
        if (typeArguments is not null || !methods.Any(m => m.IsGenericMethodDefinition)) return function;

        return function with
        {
            Specialise = types =>
            {
                var specialised = WithTypeArguments(name, types);
                return new BuiltinFunction(specialised, (args, _) => Invoke(methods, null, args, specialised, types))
                {
                    TakesTypes = true
                };
            }
        };
    }

    // The type whose static member a qualified symbol names.
    private static Type StaticType(Symbol symbol)
    {
        var at = symbol.Position;
        if (symbol.IsInternal)
            throw new EvalException($"Non-public .NET members are not accessible: {symbol.ToSyntax()}", at);

        var type = FindType(symbol.Package!, at);
        return type.ContainsGenericParameters
            ? throw new EvalException($"{symbol.Package} needs type arguments before its members can be read", at)
            : type;
    }

    /// <summary>The names of the public static members of a type, which Type:Member can use.</summary>
    public static IEnumerable<string> StaticMemberNames(Type type) => type.ContainsGenericParameters ? [] : type
        .GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(m => m is EventInfo || IsValueMember(m) && m is not FieldInfo { IsSpecialName: true }
            || m is MethodInfo { IsSpecialName: false }
                && (m.DeclaringType != typeof(object) || type == typeof(object)))
        .Select(m => m.Name);

    internal static SExprBase ToLispish(object? value) => value switch
    {
        null => NilValue.Instance,
        SExprBase lisp => lisp, // one that was passed in as an object
        // An enum is not one of the number cases, so it stays a .NET object.
        Enum => new DotNetObject(value),
        bool b => b ? BooleanValue.True : BooleanValue.False,
        string s => new StringValue(s),
        char c => Rune.TryCreate(c, out var rune) ? new CharacterValue(rune) : new DotNetObject(value),
        Rune r => new CharacterValue(r),
        byte n => new ByteValue(n),
        sbyte n => Numbers.Int(n),
        short n => Numbers.Int(n),
        ushort n => Numbers.Int(n),
        int n => Numbers.Int(n),
        uint n => Numbers.Int(n),
        long n => Numbers.Int(n),
        ulong n => Numbers.Integer(n),
        BigInteger n => Numbers.Integer(n),
        float n => new FloatValue(n),
        double n => new DoubleValue(n),
        decimal n => new DecimalValue(n),
        _ => RecordOf(value) is { } record ? record : new DotNetObject(value)
    };

    /// <summary>
    /// Every public type that is in a namespace and not nested in another type. The framework is loaded first, so
    /// that the answer does not depend on what happens to have been used already.
    /// </summary>
    public static IEnumerable<Type> PublicTypes()
    {
        LoadFramework();
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic)
            .SelectMany(ExportedTypes)
            .Where(t => IsListed(t) && !t.IsNested && !string.IsNullOrEmpty(t.Namespace));
    }

    private static Type[] ExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException)
        {
            return []; // something it depends on is missing
        }
    }

    /// <summary>The namespaces that have public types, and those that contain them.</summary>
    public static HashSet<string> Namespaces()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in PublicTypes())
        {
            for (var name = type.Namespace!; all.Add(name) && name.LastIndexOf('.') is > 0 and var dot; name = name[..dot])
            {
            }
        }

        return all;
    }

    // What is directly inside each namespace, with the top level under "". Finding it means looking at every type, so
    // it is kept, until an assembly loaded later might have added to it.
    private static volatile Lazy<Dictionary<string, string[]>> _children = new(IndexChildren);

    // Replaced even if it is still being built, as that may have passed the new assembly by. Nothing is computed
    // until the replacement is read.
    static DotNet() => AppDomain.CurrentDomain.AssemblyLoad += (_, _) =>
    {
        Interlocked.Increment(ref _assemblies);
        _children = new(IndexChildren);
        _extensions = new();
    };

    /// <summary>
    /// The names of the namespaces and types directly inside a namespace, or of the top level namespaces for "".
    /// </summary>
    public static IReadOnlyList<string> Children(string space)
    {
        LoadFramework(); // before the index is chosen, as loading assemblies replaces it
        return _children.Value.TryGetValue(space, out var children) ? children : [];
    }

    private static Dictionary<string, string[]> IndexChildren()
    {
        var index = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        void Add(string space, string child)
        {
            if (!index.TryGetValue(space, out var children)) index[space] = children = new(StringComparer.Ordinal);
            children.Add(child);
        }

        foreach (var name in Namespaces())
        {
            var dot = name.LastIndexOf('.');
            Add(dot < 0 ? "" : name[..dot], name[(dot + 1)..]);
        }

        foreach (var type in PublicTypes())
            Add(type.Namespace!, NameOfDefinition(type)[(type.Namespace!.Length + 1)..]);

        return index.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>A type's full name, with a generic one written as <c>List&lt;&gt;</c> so that it can be read back.</summary>
    public static string NameOfDefinition(Type type)
    {
        var name = type.FullName!;
        var tick = name.IndexOf('`');
        return tick < 0 ? name : $"{name[..tick]}<{new string(',', type.GetGenericArguments().Length - 1)}>";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"#\d+")]
    private static partial System.Text.RegularExpressions.Regex Numbering();

    /// <summary>A type's full name as it would be written in C#.</summary>
    public static string NameOf(Type type)
    {
        if (type.IsByRef) return NameOf(type.GetElementType()!) + "&";
        if (type.IsArray) return NameOf(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsGenericParameter) return type.Name;
        type = Unmarked(type);

        var name = (type.FullName ?? $"{type.Namespace}.{type.Name}").Replace('+', '.');
        // A type that a program made with no namespace is known to it by the name it was given.
        if (type.Namespace == ClassNamespace) name = Redefinition().Replace(type.Name, "");
        if (!type.IsGenericType) return name;
        // The full name of a constructed type ends with its arguments, which are written after it instead.
        var arguments = name.IndexOf('[');
        if (arguments >= 0) name = name[..arguments];
        name = GenericArity().Replace(name, "");
        return name + "<" + string.Join(",", type.GetGenericArguments().Select(NameOf)) + ">";
    }
}

using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish.Extension.Tests;

/// <summary>
/// An extension that was built against one release of Lispish.Abstractions runs on a later one without being rebuilt,
/// which holds only while nothing that it could have used is taken away or changed. What it could use is recorded in
/// Abstractions.PublicApi.txt, a line for each type and member, and compared with what the assembly has.
/// </summary>
public class PublicApiTests
{
    [Fact]
    public void ThePublicSurfaceOfAbstractionsIsAsRecorded()
    {
        var file = Path.Combine(Root(), "tests", "Lispish.Extension.Tests", "Abstractions.PublicApi.txt");
        var now = Surface.Of(typeof(SExprBase).Assembly);
        if (System.Environment.GetEnvironmentVariable("LISPISH_API") == "record")
            File.WriteAllLines(file, now);
        var recorded = File.ReadAllLines(file);

        var gone = recorded.Except(now).ToList();
        var added = now.Except(recorded).ToList();

        Assert.True(gone.Count == 0 && added.Count == 0,
            "The public surface of Lispish.Abstractions has changed.\n"
            + (gone.Count == 0 ? "" : "\nGone or changed, which breaks an extension built against the last release. Keep "
                + "it, unless the break is meant, and then say so in CHANGELOG.md:\n  " + string.Join("\n  ", gone) + "\n")
            + (added.Count == 0 ? "" : "\nNew, which is kept for good once released. An abstract member of a type that "
                + "others derive from, or of an interface, breaks too:\n  " + string.Join("\n  ", added) + "\n")
            + "\nThen record it with LISPISH_API=record dotnet test --project tests/Lispish.Extension.Tests");
    }

    [Fact]
    public void TheSurfaceSaysWhatABinaryDependsOn()
    {
        var surface = Surface.Of(typeof(SExprBase).Assembly);

        Assert.Contains("class abstract Lispish.LispishHost : System.Object", surface);
        Assert.Contains("Lispish.LispishHost: method public abstract IsFunction(Lispish.SExprBase value) : System.Boolean", surface);
        Assert.Contains("Lispish.PartRole: field public const Value = 1", surface);
        Assert.Contains("Lispish.SExprBase: property public Position : Lispish.SourcePosition { get; init; }", surface);
        // What only Lispish can see is no part of it.
        Assert.DoesNotContain(surface, line => line.Contains("MayBeSequence"));
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Lispish.slnx")))
            directory = directory.Parent;
        return directory!.FullName;
    }

    // The types and members that code outside the assembly can name, in an order that does not depend on the compiler's.
    private static class Surface
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        public static string[] Of(Assembly assembly) =>
            [.. assembly.GetExportedTypes().SelectMany(Type_).Order(StringComparer.Ordinal)];

        private static IEnumerable<string> Type_(Type type)
        {
            var name = Name(type);
            var kind = type.IsEnum ? "enum"
                : typeof(Delegate).IsAssignableFrom(type) ? "delegate"
                : type.IsInterface ? "interface"
                : type.IsValueType ? type.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly struct" : "struct"
                : type is { IsAbstract: true, IsSealed: true } ? "class static"
                : type.IsAbstract ? "class abstract"
                : type.IsSealed ? "class sealed"
                : "class";
            var bases = new[] { type.BaseType }.OfType<Type>().Select(Name)
                .Concat(type.GetInterfaces().Select(Name).Order(StringComparer.Ordinal));
            yield return $"{kind} {name}" + (bases.Any() ? " : " + string.Join(", ", bases) : "");

            foreach (var field in type.GetFields(All).Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
                yield return $"{name}: field {Access(field.IsPublic)}{(field.IsLiteral ? " const" : field.IsStatic ? " static" : "")}"
                    + $"{(field.IsInitOnly ? " readonly" : "")} "
                    + (field.IsLiteral ? $"{field.Name} = {Literal(field.GetRawConstantValue())}" : $"{field.Name} : {Name(field.FieldType)}");

            foreach (var method in type.GetConstructors(All).Cast<MethodBase>().Concat(type.GetMethods(All)).Where(Seen))
            {
                // A property's and an event's are said with it.
                if (method.IsSpecialName && method.Name is ['g' or 's', 'e', 't', '_', ..] or ['a', 'd', 'd', '_', ..]
                    or ['r', 'e', 'm', 'o', 'v', 'e', '_', ..])
                    continue;
                var generic = method.IsGenericMethod
                    ? "<" + string.Join(", ", method.GetGenericArguments().Select(Constrained)) + ">"
                    : "";
                var returns = method is MethodInfo info ? " : " + Name(info.ReturnType) : "";
                yield return $"{name}: {(method is ConstructorInfo ? "constructor" : "method")} {Modifiers(method)} "
                    + $"{(method is ConstructorInfo ? "" : method.Name)}{generic}({Parameters(method.GetParameters())}){returns}";
            }

            foreach (var property in type.GetProperties(All))
            {
                var accessors = property.GetAccessors(nonPublic: true).Where(Seen).ToList();
                if (accessors.Count == 0) continue;
                var written = "";
                if (property.GetMethod is { } get && Seen(get)) written += " get;";
                if (property.SetMethod is { } set && Seen(set))
                    written += set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit))
                        ? " init;" : " set;";
                var required = property.IsDefined(typeof(RequiredMemberAttribute)) ? "required " : "";
                var index = property.GetIndexParameters() is { Length: > 0 } of ? $"[{Parameters(of)}]" : "";
                yield return $"{name}: property {Modifiers(accessors[0])} {required}{property.Name}{index} : "
                    + $"{Name(property.PropertyType)} {{{written} }}";
            }

            foreach (var e in type.GetEvents(All).Where(e => Seen(e.AddMethod!)))
                yield return $"{name}: event {Modifiers(e.AddMethod!)} {e.Name} : {Name(e.EventHandlerType!)}";
        }

        private static bool Seen(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

        private static string Access(bool isPublic) => isPublic ? "public" : "protected";

        private static string Modifiers(MethodBase method) => Access(method.IsPublic)
            + (method.IsStatic ? " static"
                : method.IsAbstract ? " abstract"
                : method is MethodInfo { IsVirtual: true, IsFinal: false } m
                    ? m.GetBaseDefinition() == m ? " virtual" : " override"
                    : "");

        private static string Parameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(p =>
            (p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "")
            + $"{Name(p.ParameterType)} {p.Name}"
            + (p.HasDefaultValue ? $" = {Literal(p.RawDefaultValue)}" : "")));

        private static string Constrained(Type parameter)
        {
            var constraints = parameter.GetGenericParameterConstraints().Select(Name).ToList();
            var special = parameter.GenericParameterAttributes & GenericParameterAttributes.SpecialConstraintMask;
            if (special != GenericParameterAttributes.None) constraints.Insert(0, special.ToString());
            return constraints.Count == 0 ? parameter.Name : $"{parameter.Name} : {string.Join(" & ", constraints)}";
        }

        private static string Literal(object? value) => value switch
        {
            null => "null",
            string text => $"\"{text}\"",
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!
        };

        private static string Name(Type type) =>
            type.IsGenericParameter ? type.Name
            : type.IsByRef ? "ref " + Name(type.GetElementType()!)
            : type.IsArray ? Name(type.GetElementType()!) + "[]"
            : type.IsGenericType
                ? (type.GetGenericTypeDefinition().FullName!.Split('`')[0]
                    + "<" + string.Join(", ", type.GetGenericArguments().Select(Name)) + ">").Replace('+', '.')
                : (type.FullName ?? type.Name).Replace('+', '.');
    }
}

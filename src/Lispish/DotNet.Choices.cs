using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace Lispish;

// Which overload a call means depends only on the kinds of its arguments, not on their values, but for how far an
// integer is in range and whether a character is a single UTF-16 one. So the overload chosen for a group of methods is
// kept, with the shape of the arguments that chose it, and the next call with that shape need only check it.
internal static partial class DotNet
{
    private const int MaxChoices = 20_000;

    private static readonly ConcurrentDictionary<ChoiceKey, MethodBase> Choices = new();
    private static int _choiceCount;

    // What of an argument decides how it converts: the type of the .NET value it is, and for a number or a character
    // which ranges it fits.
    private readonly record struct Shape(Type? Type, int Fits);

    // The number of methods and the first of them are expected to tell one group from another, so only they are hashed.
    // Equality compares them all. A key needs at least one method, and one alone has a key only for type arguments.
    private readonly struct ChoiceKey : IEquatable<ChoiceKey>
    {
        private readonly MethodBase[] _methods;
        private readonly Type[]? _typeArguments;
        private readonly Shape[] _shapes;
        private readonly int _hash;

        private ChoiceKey(MethodBase[] methods, Type[]? typeArguments, Shape[] shapes)
        {
            (_methods, _typeArguments, _shapes) = (methods, typeArguments, shapes);
            var hash = new HashCode();
            hash.Add(methods.Length);
            hash.Add(methods[0]);
            foreach (var shape in shapes) hash.Add(shape);
            if (typeArguments is not null) foreach (var type in typeArguments) hash.Add(type);
            _hash = hash.ToHashCode();
        }

        // Null if an argument is of a kind that the shape can't say how it will convert: a list or a function, say.
        public static ChoiceKey? For(MethodBase[] methods, IReadOnlyList<SExprBase> args, Type[]? typeArguments)
        {
            var shapes = new Shape[args.Count];
            for (var i = 0; i < shapes.Length; i++)
            {
                if (ShapeOf(args[i]) is not { } shape) return null;
                shapes[i] = shape;
            }

            return new ChoiceKey(methods, typeArguments, shapes);
        }

        public bool Equals(ChoiceKey other) => _hash == other._hash
            && SameItems(_shapes, other._shapes)
            && SameItems(_methods, other._methods)
            && (_typeArguments is null ? other._typeArguments is null
                : other._typeArguments is not null && SameItems(_typeArguments, other._typeArguments));

        public override bool Equals(object? obj) => obj is ChoiceKey other && Equals(other);

        public override int GetHashCode() => _hash;
    }

    // A choice that holds a type that may be unloaded is not kept.
    private static bool MayUnload(MethodBase[] methods, IReadOnlyList<SExprBase> args, Type[]? typeArguments) =>
        methods.Any(MayUnload)
        || args.Any(a => ShapeOf(a) is { Type.IsCollectible: true })
        || typeArguments is not null && typeArguments.Any(t => t.IsCollectible);

    // Not a span's SequenceEqual, which refuses an array that is really of a more derived type, as reflection's are.
    private static bool SameItems<T>(T[] a, T[] b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
            if (!EqualityComparer<T>.Default.Equals(a[i], b[i]))
                return false;
        return true;
    }

    private static Shape? ShapeOf(SExprBase value)
    {
        if (IsList(value) || IsFunction(value) || value is TypedValue) return null;
        // A sized integer chooses as its size does, which a plain one of the same number must not be given.
        var natural = Passed(value);
        if (natural is SExprBase) return null;
        return natural switch
        {
            null => new Shape(null, 0),
            byte or sbyte or short or ushort or int or uint or long => new Shape(natural.GetType(), Fits(new BigInteger(Convert.ToInt64(natural)))),
            BigInteger n => new Shape(typeof(BigInteger), Fits(n)),
            char c => new Shape(typeof(char), Rune.TryCreate(c, out _) ? 1 : 0),
            Rune => new Shape(typeof(Rune), 0),
            _ => new Shape(natural.GetType(), 0)
        };
    }

    // Which of the integral types an integer fits, and whether it fits a decimal.
    private static int Fits(BigInteger n)
    {
        var fits = 0;
        for (var i = 0; i < Integrals.Length; i++)
            if (n >= Integrals[i].Min && n <= Integrals[i].Max)
                fits |= 1 << i;
        return BigInteger.Abs(n) <= (BigInteger)decimal.MaxValue ? fits | 1 << Integrals.Length : fits;
    }

    /// <summary>
    /// Chooses which of the methods the arguments mean. A choice among several, or one with type arguments, is kept for
    /// arguments of the same shape. False if no method can take the arguments.
    /// </summary>
    private static bool TryResolve(
        MethodBase[] methods, IReadOnlyList<SExprBase> args, Type[]? typeArguments, string name,
        [NotNullWhen(true)] out Candidate? chosen)
    {
        if (methods.Length == 0 || methods.Length == 1 && typeArguments is null)
            return TryOnly(methods, args, typeArguments, out chosen);

        var key = ChoiceKey.For(methods, args, typeArguments);
        if (key is { } wanted && Choices.TryGetValue(wanted, out var known) && Match(known, args) is { } cached)
        {
            chosen = cached;
            return true;
        }

        var applicable = Applicable(methods, args, typeArguments);
        chosen = null;
        if (applicable.Count == 0) return false;

        chosen = Choose(applicable, args, name, methods);
        if (key is { } found && Volatile.Read(ref _choiceCount) < MaxChoices && !MayUnload(methods, args, typeArguments)
            && Choices.TryAdd(found, chosen.Method))
            Interlocked.Increment(ref _choiceCount);
        return true;
    }

    private static bool TryOnly(
        MethodBase[] methods, IReadOnlyList<SExprBase> args, Type[]? typeArguments,
        [NotNullWhen(true)] out Candidate? chosen)
    {
        chosen = methods is [var only] ? Apply(only, args, typeArguments) : null;
        return chosen is not null;
    }
}

namespace Lispish.Playground.Tests;

// The values of a recorded run taken apart, for the debugger's panels to open.
public class RecordTreeTests
{
    private static Task<Recording> Record(string source, params string[] watches) =>
        PlaygroundSession.RecordAsync(source, watches);

    private static RecordedTree Variable(Recording recording, string name, int step = -1)
    {
        var at = recording.Steps[step < 0 ? ^1 : step];
        return recording.Trees[at.Variables.Single(v => v.Name == name).Tree!.Value];
    }

    private static string Written(Recording recording, RecordedTree tree) =>
        tree.Parts is null
            ? tree.Text!
            : $"{tree.Kind}({string.Join(", ", tree.Parts.Select(p => (tree.Kind is "map" or "record" ? p.Key + " " : "") + Written(recording, recording.Trees[p.Tree])))})";

    [Theory]
    [InlineData("(def x 12)", "12")]
    [InlineData("(def x \"fig\")", "\"fig\"")]
    [InlineData("(def x :fig)", ":fig")]
    [InlineData("(def x [1 2])", "vector(1, 2)")]
    [InlineData("(def x (list 1 2))", "list(1, 2)")]
    [InlineData("(def x {:b 2 :a [1]})", "map(:a vector(1), :b 2)")]
    [InlineData("(def x (set [2 1]))", "set(1, 2)")]
    [InlineData("(def x (mutable-dict (\"b\" 2) (\"a\" 1)))", "map(\"a\" 1, \"b\" 2)")]
    [InlineData("(def x (mutable-set 2 1))", "set(1, 2)")]
    [InlineData("(defrecord point [x y])\n(def x (point 1 2))", "record(:x 1, :y 2)")]
    public async Task AValueIsTakenApart(string source, string expected)
    {
        var recording = await Record(source);

        Assert.Equal(expected, Written(recording, Variable(recording, "x")));
    }

    [Theory]
    [InlineData("(def x (quote (quote word)))", "'word", true)]
    [InlineData("(def x (quote (unquote word)))", "~word", true)]
    [InlineData("(def x (quote #(inc %)))", "#(inc %)", true)]
    [InlineData("(def x (list 1 2))", "(1 2)", false)]
    [InlineData("(def x [1])", "[1]", false)]
    public async Task AListWrittenInShorthandSaysSo(string source, string text, bool shorthand)
    {
        var recording = await Record(source);

        var tree = Variable(recording, "x");
        Assert.Equal((text, shorthand), (tree.Text, tree.Shorthand));
    }

    [Theory]
    [InlineData("(def x {:a [10 20]})")]
    [InlineData("(def x {(quote words) {\"k\" 20}})")]
    [InlineData("(def x (list 1 (list 2 20)))")]
    [InlineData("(def x [(map inc [9 19]) (take 1 [0])])\n(vec (first x))")]
    [InlineData("(def x (mutable-dict (:a 20)))")]
    [InlineData("(defrecord point [x y])\n(def x [(point 1 20)])")]
    [InlineData("(def x {[1 :b] [20]})")]
    public async Task APartOfAValueCanBeWatched(string source)
    {
        var first = await Record(source);
        var expression = "x";
        var tree = Variable(first, "x");
        while (tree.Parts is { Count: > 0 } parts)
        {
            var part = parts[^1];
            if (first.Trees[part.Tree] is { Parts.Count: 0 }) part = parts[0];
            expression = part.Before + expression + part.After;
            tree = first.Trees[part.Tree];
        }

        var again = await Record(source, expression);

        var watch = again.Steps[^1].Watches[0];
        Assert.False(watch.Failed, $"{expression}: {watch.Value}");
        Assert.Equal(tree.Text, watch.Value);
    }

    [Fact]
    public async Task AnItemOfASetCannotBeWatched()
    {
        var recording = await Record("(def x (set [1]))");

        Assert.Null(Assert.Single(Variable(recording, "x").Parts!).Before);
    }

    private const string Words = "(def d (new System.Collections.Generic.Dictionary<System.String,System.Int32>))\n(.Add d \"b\" 2)\n(.Add d \"a\" 1)\n";
    private const string Generic = "System.Collections.Generic.";
    private const string Immutable = "System.Collections.Immutable.Immutable";

    [Theory]
    [InlineData($"(def x (new {Generic}Queue<System.Int32> [3 1 2]))", "list(3, 1, 2)")]
    [InlineData($"(def x (new {Generic}Stack<System.Int32> [3 1 2]))", "list(2, 1, 3)")]
    [InlineData($"(def x (new {Generic}LinkedList<System.Int32> [3 1 2]))", "list(3, 1, 2)")]
    [InlineData("(def x (new System.Collections.Concurrent.ConcurrentQueue<System.Int32> [3 1 2]))", "list(3, 1, 2)")]
    [InlineData("(def x (new System.Collections.Concurrent.ConcurrentStack<System.Int32> [3 1 2]))", "list(2, 1, 3)")]
    [InlineData($"(def x ({Immutable}Queue.CreateRange [3 1 2]))", "list(3, 1, 2)")]
    [InlineData($"(def x ({Immutable}Stack.CreateRange [3 1 2]))", "list(2, 1, 3)")]
    [InlineData($"(def x ({Immutable}List.CreateRange [3 1 2]))", "vector(3, 1, 2)")]
    [InlineData($"(def x (new {Generic}SortedSet<System.Int32> [10 9 2]))", "set(2, 9, 10)")]
    [InlineData($"(def x ({Immutable}SortedSet.CreateRange [10 9 2]))", "set(2, 9, 10)")]
    [InlineData($"(def x ({Immutable}HashSet.CreateRange [2 1]))", "set(1, 2)")]
    [InlineData("(def x (System.Collections.Frozen.FrozenSet.ToFrozenSet (new System.Collections.Generic.List<System.Int32> [2 1]) nil))", "set(1, 2)")]
    [InlineData($"{Words}(def x (new System.Collections.ObjectModel.ReadOnlyDictionary<System.String,System.Int32> d))", "map(\"a\" 1, \"b\" 2)")]
    [InlineData($"{Words}(def x (new {Generic}SortedDictionary<System.String,System.Int32> d))", "map(\"a\" 1, \"b\" 2)")]
    [InlineData($"{Words}(def x ({Immutable}Dictionary.ToImmutableDictionary d))", "map(\"a\" 1, \"b\" 2)")]
    [InlineData($"{Words}(def x ({Immutable}SortedDictionary.ToImmutableSortedDictionary d))", "map(\"a\" 1, \"b\" 2)")]
    [InlineData($"{Words}(def x (System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary d nil))", "map(\"a\" 1, \"b\" 2)")]
    public async Task ADotNetCollectionIsTakenApart_AndItsPartsCanBeWatched(string source, string expected)
    {
        var first = await Record(source);
        var tree = Variable(first, "x");
        Assert.Equal(expected, Written(first, tree));

        var parts = tree.Parts!.Where(p => p.Before is not null).ToList();
        var again = await Record(source, [.. parts.Select(p => p.Before + "x" + p.After)]);

        Assert.All(again.Steps[^1].Watches, watch => Assert.False(watch.Failed, $"{watch.Name}: {watch.Value}"));
        Assert.Equal(parts.Select(p => first.Trees[p.Tree].Text), again.Steps[^1].Watches.Select(w => w.Value));
    }

    [Theory]
    [InlineData($"(def x (new {Generic}HashSet<System.Int32> [1]))")]
    [InlineData($"(def x ({Immutable}HashSet.CreateRange [1]))")]
    public async Task AnItemOfAnUnsortedDotNetSetCannotBeWatched(string source)
    {
        var recording = await Record(source);

        Assert.Null(Assert.Single(Variable(recording, "x").Parts!).Before);
    }

    [Theory]
    [InlineData("(defclass Loud\n  (:implements System.Collections.IEnumerable\n    (GetEnumerator [this] (println \"read\") (.GetEnumerator (list 1)))))\n(def x (new Loud))")]
    [InlineData("(def x (System.Linq.Enumerable.Select (new System.Collections.Generic.List<System.Int32> [1]) (fn [n] (println \"read\") n)))")]
    public async Task ACollectionThatRunsCodeToBeReadIsNotOpened(string source)
    {
        var recording = await Record(source);

        Assert.Null(Variable(recording, "x").Parts);
        Assert.DoesNotContain(recording.Output, o => o.Text.Contains("read"));
    }

    [Fact]
    public async Task ADotNetValueShowsItsMembers()
    {
        var recording = await Record("(def x (new System.DateTime 2026 12 30))", "(.Year x)");

        var tree = Variable(recording, "x");
        Assert.Equal(("object", "DateTime"), (tree.Kind, tree.Name));
        var year = tree.Parts!.Single(p => p.Key == "Year");
        Assert.Equal("(.Year x)", year.Before + "x" + year.After);
        Assert.Equal("2026", recording.Steps[^1].Watches[0].Value);
    }

    [Fact]
    public async Task AValueThatDoesNotChangeIsKeptOnce()
    {
        var recording = await Record("(def x [1 [2 3]])\n(def y 1)\n(def z 2)");

        var seen = recording.Steps.SelectMany(s => s.Variables).Where(v => v.Name == "x").Select(v => v.Tree).Distinct();
        Assert.Single(seen);
        Assert.Equal(recording.Trees.Count, recording.Trees.Select(t => Written(recording, t)).Distinct().Count());
    }

    [Fact]
    public async Task AMutableValueIsRecordedAsItWasAtEachStep()
    {
        var recording = await Record("(def x (mutable-dict (:a 1)))\n(put! x :a 2)\n(println x)");

        var seen = recording.Steps.SelectMany(s => s.Variables).Where(v => v.Name == "x")
            .Select(v => Written(recording, recording.Trees[v.Tree!.Value])).Distinct();
        Assert.Equal(["map(:a 1)", "map(:a 2)"], seen);
    }

    [Fact]
    public async Task ALongCollectionKeepsItsFirstItems_AndHowManyThereAre()
    {
        var recording = await Record("(def x (vec (range 1000)))");

        var tree = Variable(recording, "x");
        Assert.Equal(200, tree.Parts!.Count);
        Assert.Equal(1000, tree.Count);
    }

    [Fact]
    public async Task WhatALazySequenceHasNotProducedIsNotRead()
    {
        var recording = await Record("(def x (map (fn [n] (println n) n) (range)))");

        var tree = Variable(recording, "x");
        Assert.Empty(tree.Parts!);
        Assert.Equal(-1, tree.Count);
        Assert.DoesNotContain(recording.Output, o => o.Text.Contains('0'));
    }

    [Fact]
    public async Task ADeeplyNestedValueStopsBeingTakenApart()
    {
        var recording = await Record("(def x [[[[[[[[[[[[1]]]]]]]]]]]])");

        var tree = Variable(recording, "x");
        var depth = 0;
        for (; tree.Parts is { } parts; depth++) tree = recording.Trees[parts[0].Tree];
        Assert.Equal(8, depth);
        Assert.Equal("[[[[1]]]]", tree.Text);
    }

    [Fact]
    public async Task AWatchIsTakenApartToo()
    {
        var recording = await Record("(def x 1)", "[x 2]", "(oops");

        Assert.Equal("vector(1, 2)", Written(recording, recording.Trees[recording.Steps[^1].Watches[0].Tree!.Value]));
        Assert.Null(recording.Steps[^1].Watches[1].Tree);
    }
}

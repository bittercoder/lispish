using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Lispish.Tests;

/// <summary>
/// Signature help says how each structured part of a call is written. A part with a syntax of its own is weak when the
/// cursor on it gets neither a hint nor, inside its brackets, a line of its own. Every part is structured unless it is
/// written as a plain name or option, or is listed here as plain. The weak ones are listed in the files of vague-parts,
/// which can only shrink. Set LISPISH_UPDATE_ALLOWLIST=1 to rewrite them from what is found.
/// </summary>
public partial class ParameterGuidanceTests
{
    // Written with brackets or "...", but each is only any number of expressions or values, which needs no explaining.
    // Don't add a word that has a syntax of its own: say how it is written with a PartGuide.
    private static readonly HashSet<string> Plain =
    [
        "body...", "[body...]", "[forms...]", "expr...", "argument...", "item...", "name...",
        "& agents", "& append", "& args", "& arguments", "& bounds", "& coll", "& colls", "& count", "& frames", "& fs", "& given",
        "& ids", "& items", "& keys", "& keys-and-values", "& more", "& numbers", "& others", "& prefix", "& topic",
        "& values", "& xs",
    ];

    // Words that look plain and have a syntax of their own.
    private static readonly HashSet<string> Hidden = ["template", "children", "ops", "spec"];

    // A name, one that may be left out, an option with at most one value or default, or the keywords that may be written.
    [GeneratedRegex(@"^(\[?[^\s\[\](){}|&.]+\]?|\[:[\w!?-]+( (?![^\]]*\.\.\.)([^\s\[\](){}]+|\[\]|\{\}))?\]|\[:[\w-]+(\|:[\w-]+)+\])$")]
    private static partial Regex Simple { get; }

    private static bool IsStructured(string word) => Hidden.Contains(word) || !Plain.Contains(word) && !Simple.IsMatch(word);

    private static string VagueFolder([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "vague-parts");

    private static Evaluator Loaded()
    {
        var evaluator = new Evaluator();
        foreach (var module in Libraries.Names) evaluator.EvalAll($"(require {module})");
        evaluator.EvalAll("(require lispish.frames :as f) (require lispish.duck :as duck)");
        return evaluator;
    }

    private static IEnumerable<string> Names(Evaluator evaluator) =>
        ((StringValue)evaluator.Eval(Parser.ParseAll(
            "(join \" \" (map (fn [n] (str (:name n))) (names :function :generic :macro :special-form)))").First())).Value.Split(' ')
        .Concat(new[] { "f", "duck" }.SelectMany(alias => evaluator.ExportsOfAlias(alias).Select(name => $"{alias}/{name}")))
        .Where(name => !name[(name.LastIndexOf('/') + 1)..].StartsWith('%'))
        .Distinct();

    // Each call to look at: what is written before its first argument, its name and the words of one way of writing it.
    private static IEnumerable<(string Lead, string Name, List<string> Words)> Calls(Evaluator evaluator, IEnumerable<string> names)
    {
        foreach (var name in names)
        foreach (var way in evaluator.FormOf(name)?.Signatures ?? evaluator.SignaturesOf(name))
            yield return ($"({name} ", name, Shown(way.Words));
    }

    // The words as a signature line shows them, so without &optional and &key.
    private static List<string> Shown(IEnumerable<string> words)
    {
        var shown = FormHelp.ShownOptions([.. words]);
        var optional = shown.IndexOf("&optional");
        return optional < 0
            ? shown
            : [.. shown.Take(optional), .. shown.Skip(optional + 1).Select(w => w is ['(', ..] ? $"[{w[1..].Split(' ')[0]}]" : w)];
    }

    private static IEnumerable<(string Lead, string Name, List<string> Words)> MemberCalls() =>
        FormHelp.Bodies.SelectMany(body => body.Value.Where(m => !m.Head.StartsWith(':'))
            .Select(m => ($"({body.Key} C ({m.Head} ", m.Head, FormHelp.Parse(m.Signature).Parameters)));

    private static SortedSet<string> Weak(SignatureHelper helper, IEnumerable<(string Lead, string Name, List<string> Words)> calls)
    {
        var weak = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (lead, name, words) in calls)
            for (var i = 0; i < words.Count; i++)
                if (IsStructured(words[i]) && !Guided(helper, lead, name, words, i))
                    weak.Add($"{name} {words[i]}");
        return weak;
    }

    // The call written on from its name until the cursor is at the part, or as near to it as can be got: each time the
    // item that moves it on least. A part written in brackets may be a list that has to be there, such as [field...].
    private static string UpTo(SignatureHelper helper, string lead, int part)
    {
        for (var active = helper.At(lead, lead.Length)?.Active; active < part;)
        {
            // An option is reached by writing its keyword.
            var line = helper.At(lead, lead.Length);
            var options = line?.Parameters.Select(p => line.Label[p.Start..p.End])
                .Where(w => w.StartsWith("[:", StringComparison.Ordinal)).Select(w => w[1..].Split(' ', ']')[0] + " ").ToList() ?? [];
            var next = new[] { "x ", "[x] ", "\"x\" ", "(x) ", ":x " }.Concat(options).Concat(options.Select(o => o + "x "))
                .Select(item => (Lead: lead + item, helper.At(lead + item, lead.Length + item.Length)?.Active))
                .Where(n => n.Active > active && n.Active <= part)
                .OrderBy(n => n.Active)
                .FirstOrDefault();
            if (next.Lead is null) break;
            (lead, active) = (next.Lead, next.Active);
        }

        return lead;
    }

    private static bool Guided(SignatureHelper helper, string start, string name, IReadOnlyList<string> words, int part)
    {
        var lead = UpTo(helper, start, part);
        var line = helper.At(lead, lead.Length);
        // A shape that starts with a word of its own, such as (finally body...), is shown once the word is written.
        var headed = helper.Guides.Of(name).Where(g => g.Word == words[part]).SelectMany(g => g.Shapes)
            .Where(shape => shape.Head is not null).Select(shape => $"{shape.Open}{shape.Head} ");
        var inside = new[] { "[", "(", "[[", "[(", "{" }.Concat(headed).Any(open =>
            helper.At(lead + open, lead.Length + open.Length) is { } inner && inner.Label != line?.Label);
        // A part written as a list of its own needs the line for it: a sentence about it is not enough.
        return inside || line?.Hint is not null && line.Active == part && !words[part].Contains('(');
    }

    private static List<string> Listed() =>
        [.. Directory.GetFiles(VagueFolder(), "*.txt").SelectMany(File.ReadAllLines).Where(l => l.Length > 0)];

    // Takes what is no longer weak out of each file, and puts what is new in unsorted.txt.
    private static void Rewrite(SortedSet<string> found)
    {
        var listed = Listed().ToHashSet();
        foreach (var file in Directory.GetFiles(VagueFolder(), "*.txt"))
            File.WriteAllLines(file, File.ReadAllLines(file).Where(found.Contains));
        var added = found.Where(f => !listed.Contains(f)).ToList();
        if (added.Count > 0) File.AppendAllLines(Path.Combine(VagueFolder(), "unsorted.txt"), added);
    }

    [Fact]
    public void ThePartsWithoutGuidance_AreExactlyThoseOnTheLists()
    {
        using var evaluator = Loaded();
        var found = Weak(new SignatureHelper(evaluator), Calls(evaluator, Names(evaluator)).Concat(MemberCalls()));
        if (System.Environment.GetEnvironmentVariable("LISPISH_UPDATE_ALLOWLIST") == "1") Rewrite(found);
        var listed = Listed();

        var missing = found.Except(listed).ToList();
        var stale = listed.Except(found).ToList();
        Assert.True(missing.Count == 0, "No guidance (add a PartGuide in src/Lispish/PartGuides, don't list it): " + string.Join("; ", missing));
        Assert.True(stale.Count == 0, "Guided now, or gone, but still listed in vague-parts (remove it): " + string.Join("; ", stale));
        Assert.Equal(listed.Count, listed.Distinct().Count());
    }

    [Fact]
    public void ANewFormWithAnUndescribedStructuredPartIsFound()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defmacro my-each [[x xs] & body] (declare (shape [(:name x) (:expr xs Any)] & body)) nil)");
        var calls = Calls(evaluator, ["my-each"]).ToList();

        Assert.Equal(["my-each [x xs]"], Weak(new SignatureHelper(evaluator), calls));

        var described = new SignatureHelper(evaluator)
        {
            Guides = new PartGuides([("my-each", new PartGuide("[x xs]",
                "A name and the collection it goes through.", new CallShape("[x xs]")))])
        };
        // The program's own macro is not what a guide of that name is of.
        Assert.Null(described.At("(defmacro my-each [a] a) (my-each [", 35)?.Hint);
        Assert.Empty(Weak(described, calls));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("[x]")]
    [InlineData("[:width columns]")]
    [InlineData("[:static|:instance]")]
    [InlineData("body...")]
    public void APlainPartNeedsNoGuide(string word) => Assert.False(IsStructured(word));

    [Theory]
    [InlineData("[x y]")]
    [InlineData("rule...")]
    [InlineData("(name value)")]
    [InlineData("& options")]
    [InlineData("[:kind...]")]
    [InlineData("[:key value...]")]
    [InlineData("#{:function")]
    [InlineData("template")]
    public void AnyOtherPartNeedsOne(string word) => Assert.True(IsStructured(word));

    // An option that takes one of a set has its values offered, whether the set is in a type or only in the code.
    [Fact]
    public void TheValuesOfAnOptionWithAFixedSetAreOffered()
    {
        using var evaluator = Loaded();
        var helper = new SignatureHelper(evaluator);
        var silent = new List<string>();
        foreach (var (lead, name, words) in Calls(evaluator, Names(evaluator)))
        foreach (var word in words)
        {
            if (FixedSetOption().Match(word) is not { Success: true } option) continue;
            var written = UpTo(helper, lead, words.IndexOf(word));
            var keyword = $":{option.Groups[1].Value} ";
            if (!written.EndsWith(keyword, StringComparison.Ordinal)) written += keyword;
            if (helper.At(written, written.Length)?.Hint?.StartsWith($"{option.Groups[1].Value}: :", StringComparison.Ordinal) != true)
                silent.Add($"{name} {word}");
        }

        Assert.True(silent.Count == 0, "No values offered (give the parameter a type of the set, or add it to ValueHelp.Options): "
            + string.Join("; ", silent));
    }

    [GeneratedRegex(@"^\[:([\w-]+) (?:level|mode|policy|kind|strategy)\]$")]
    private static partial Regex FixedSetOption();

    public static TheoryData<string> Sets =>
        [.. typeof(Choices).GetFields().Where(f => f.FieldType == typeof(ValuesType)).Select(f => f.Name)];

    // Each set of Choices is offered by a parameter typed with it, or by an option in ValueHelp.Options.
    [Theory]
    [MemberData(nameof(Sets))]
    public void EverySetOfValuesIsOfferedSomewhere(string set)
    {
        using var evaluator = Loaded();
        var values = (ValuesType)typeof(Choices).GetField(set)!.GetValue(null)!;
        var written = string.Join(" ", values.Written());
        var offered = Calls(evaluator, Names(evaluator)).Select(c => c.Name)
            .SelectMany(name => evaluator.FormOf(name)?.Signatures ?? evaluator.SignaturesOf(name))
            .SelectMany(way => way.Parameters).Select(p => p.Type?.ToString())
            .Concat(ValueHelp.OptionSets.Select(s => s.ToString()));
        Assert.Contains(offered, type => type is not null && values.Written().All(v => type.Contains(v, StringComparison.Ordinal)));
    }

    public static TheoryData<string> Guides => [.. PartGuides.Library.Forms];

    // What can be held of a guide: it is of a part there is, says something, and each of its lines is shown.
    [Theory]
    [MemberData(nameof(Guides))]
    public void AGuideIsOfAPartThereIsAndSaysSomething(string form)
    {
        using var evaluator = Loaded();
        var helper = new SignatureHelper(evaluator);
        var calls = Calls(evaluator, Names(evaluator).Where(n => n[(n.LastIndexOf('/') + 1)..] == form))
            .Concat(MemberCalls().Where(c => c.Name == form)).ToList();
        foreach (var guide in PartGuides.Library.Of(form))
        {
            var found = calls.FirstOrDefault(c => c.Words.Contains(guide.Word));
            Assert.True(found.Words is not null, $"No signature of {form} has {guide.Word}");
            Check(helper, guide, UpTo(helper, found.Lead, found.Words.IndexOf(guide.Word)));
        }
    }

    private static void Check(SignatureHelper helper, PartGuide guide, string lead)
    {
        IsASentence(guide.Hint);
        Assert.True(!guide.Word.Contains('(') || guide.Shapes.Length > 0, $"{guide.Word} is a list, so needs a shape");
        foreach (var shape in guide.Shapes)
        {
            var open = lead + shape.Open + (shape.Head is { } head ? head + " " : "");
            var line = helper.At(open, open.Length);
            var label = $"{shape.Open}{string.Join(' ', shape.Words)}{shape.Close}";
            if (shape == CallShape.ParameterList) Assert.StartsWith("[parameter... ", line?.Label);
            else Assert.Equal(label, line?.Label);
            Assert.NotNull(line!.Hint);
            if (shape.Hint is not null) IsASentence(shape.Hint);
            // The list of parameters has its lines in SignatureHelper.Parameters.cs.
            if (shape == CallShape.ParameterList) continue;
            foreach (var word in shape.Words.Where(w => w != "..." && IsStructured(w)))
                Assert.True(shape.Parts.Any(p => p.Word == word), $"{word} of {shape.Written} needs a guide of its own");
            foreach (var part in shape.Parts)
            {
                Assert.Contains(part.Word, shape.Words);
                // An option is got to by writing its keyword.
                Check(helper, part, part.Word.StartsWith("[:", StringComparison.Ordinal)
                    ? $"{open}x y {part.Word[1..].Split(' ')[0]} "
                    : UpTo(helper, open, shape.Words.ToList().IndexOf(part.Word)));
            }
        }
    }

    private static void IsASentence(string hint)
    {
        Assert.EndsWith(".", hint);
        Assert.InRange(hint.Length, 1, 200);
        Assert.True(hint.Split(' ').Length >= 5, $"Say more than: {hint}");
    }
}

using System.Runtime.CompilerServices;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// The types of what the language provides. Every public name has a typed signature or is listed in untyped.txt, which
/// can only shrink. Set LISPISH_UPDATE_ALLOWLIST=1 to rewrite the file from what is found.
/// </summary>
public class LibraryTypeTests
{
    private static string AllowListPath([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "untyped.txt");

    private static List<string> Untyped()
    {
        using var evaluator = new Evaluator();
        foreach (var module in Libraries.Names) evaluator.EvalAll($"(require {module})");
        var names = ((StringValue)evaluator.Eval(Parser.ParseAll(
            "(join \" \" (map (fn [n] (str (:name n))) (names :function :generic :macro :special-form)))").First())).Value.Split(' ');
        return
        [
            .. names
                .Where(name => !name[(name.LastIndexOf('/') + 1)..].StartsWith('%'))
                .Where(name => evaluator.SignaturesOf(name) is var ways
                    && (ways.Count == 0 || ways.Any(way => way.Parameters.Any(p => p.Type is null))))
                .Distinct()
                .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void TheUntypedNames_AreExactlyThoseOnTheAllowList()
    {
        var found = Untyped();
        if (System.Environment.GetEnvironmentVariable("LISPISH_UPDATE_ALLOWLIST") == "1")
            File.WriteAllLines(AllowListPath(), found);
        var listed = File.Exists(AllowListPath())
            ? File.ReadAllLines(AllowListPath()).Where(l => l.Length > 0).ToList()
            : [];

        var missing = found.Except(listed).ToList();
        var stale = listed.Except(found).ToList();
        Assert.True(missing.Count == 0, "Untyped, and not on untyped.txt (give it types, don't list it): " + string.Join(" ", missing));
        Assert.True(stale.Count == 0, "Typed, or gone, but still on untyped.txt (remove it): " + string.Join(" ", stale));
    }

    [Fact]
    public void Each_declared_type_is_of_a_parameter_that_the_name_has()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(require lispish.frames :as f) (require lispish.duck :as duck) (require lispish.stm :as stm)");
        var wrong = LibraryTypes.Declared.SelectMany(entry =>
        {
            var ways = evaluator.SignaturesOf(
                entry.Name.Replace("lispish.frames/", "f/").Replace("lispish.duck/", "duck/")
                    .Replace("lispish.stm/", "stm/"));
            if (ways.Count == 0) return [entry.Name + " (not a name)"];
            return entry.Parameters.Where(p => !ways.Any(w => w.Parameters.Any(q => q.Name == p)))
                .Select(p => $"{entry.Name} {p}");
        }).ToList();
        Assert.Empty(wrong);
    }

    // A module's exports are not listed by names unless the module has an alias, so the allow-list does not see them.
    [Fact]
    public void Every_function_of_the_frame_modules_is_typed()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(require lispish.frames :as f) (require lispish.duck :as duck)");
        var untyped = new[] { "f", "duck" }
            .SelectMany(alias => evaluator.ExportsOfAlias(alias).Select(name => $"{alias}/{name}"))
            .Where(name => evaluator.Describe(name) is not ("macro", _))
            .Where(name => evaluator.SignaturesOf(name) is var ways
                && (ways.Count == 0 || ways.Any(way => way.Parameters.Any(p => p.Type is null))));
        Assert.Empty(untyped);
    }

    // A library function that says what it returns is also in a type table, which is what check reads.
    [Fact]
    public void A_result_that_a_library_function_declares_is_the_one_in_the_tables()
    {
        var assembly = typeof(Evaluator).Assembly;
        var compared = 0;
        var differ = new System.Collections.Generic.List<string>();
        foreach (var resource in assembly.GetManifestResourceNames()
                     .Where(r => r.EndsWith(".lsp", StringComparison.Ordinal) && !r.Contains("Types")))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var forms = Parser.ParseAll(reader.ReadToEnd()).OfType<List>().Where(f => !f.IsEmpty).ToList();
            var module = forms.Where(f => f.First is Symbol { Name: "module" }).Select(f => ((Symbol)f[1]).Name).FirstOrDefault();
            foreach (var form in forms)
            {
                if (form.First is not Symbol { Name: var word } || !DefinitionHeads.IsDefn(word) || form[1] is not Symbol name)
                    continue;
                var body = DefnLayout.ParametersAt(form) + 1;
                if (body < form.Count - 1 && form[body] is StringValue) body++;
                if (DefnLayout.AfterReturns(form, body) == body) continue;
                var table = LibraryTypes.Apply(module is null ? name.Name : $"{module}/{name.Name}",
                    new CallSignature(name.Name, [])).Result;
                // A function cannot declare the type variable that the table ties to an argument.
                if (table is null or TypeVariable) continue;
                var written = TypeSyntax.Read(form[body + 1], s => new NamedType(TypeSyntax.Canonical(s.Name)));
                // Nor can it declare a type that holds one, so it declares any type.
                if (written.Equals(TypeExpr.Any) && Unify.HasVariables(table)) continue;
                compared++;
                if (written.ToString() != table.ToString())
                    differ.Add($"{module} {name.Name}: declares {written}, and the table says {table}");
            }
        }

        Assert.Empty(differ);
        Assert.True(compared > 50, $"only {compared} results were compared");
    }

    [Theory]
    [InlineData("(infer (f/lazy nil))", "Plan")]
    [InlineData("(infer (f/shape nil))", "(Vector Integer)")]
    public void A_module_function_says_what_it_returns(string source, string type)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(require lispish.frames :as f)");
        Assert.Contains($":type {type}", evaluator.Eval(Parser.ParseAll(source).First()).ToSyntax());
    }

    [Theory]
    [InlineData("take", "(take n coll)\nTypes: n Number, coll (or (Seq A) nil). Returns (LazySeq A).\n")]
    [InlineData("println", "(println & xs)\n")]
    public void Doc_shows_the_types_that_say_something(string name, string start)
    {
        using var evaluator = new Evaluator();
        var doc = ((StringValue)evaluator.Eval(Parser.ParseAll($"(doc-string '{name})").First())).Value;
        Assert.StartsWith(start, doc);
        Assert.Equal(name == "take", doc.Contains("Types:"));
    }

    [Fact]
    public void A_name_that_a_program_defines_again_has_no_types_of_the_librarys()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn take [n coll] n)");
        Assert.All(evaluator.SignaturesOf("take")[0].Parameters, p => Assert.Null(p.Type));
    }

    private static List<string> Messages(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code == "wrong-type").Select(f => f.Whole!.Text ?? $"{f.Whole.ExpectedIntro} {f.Whole.Expected}")
    ];

    [Theory]
    [InlineData("(take \"two\" [1 2])", "take expects n to be: Number")]
    [InlineData("(count 5)", "count expects x to be: (or Seq String nil)")]
    [InlineData("(map inc 5)", "map expects coll to be: (or Seq nil)")]
    [InlineData("(concat [1] :a)", "concat expects colls to be: (or Seq nil)")]
    [InlineData("(xor 1 true)", "xor expects a to be: Boolean")]
    [InlineData("(show-frame 5)", "show-frame expects frame to be: (or Frame GroupedFrame)")]
    [InlineData("(defn f [(s :type String)] (inc s))", "inc: x must be Number, but was given s, which is declared String")]
    public void Check_judges_what_a_built_in_is_given(string source, string message) =>
        Assert.Equal(message, Assert.Single(Messages(source)));

    [Theory]
    [InlineData("(take 2 [1])\n(count nil)\n(count \"a\")\n(first nil)\n(max 1 \\a)")]
    [InlineData("(->> [1] (take 2))\n(->> 2 (inc))")]
    [InlineData("(defn take [n coll] n)\n(take \"two\" [1])")]
    [InlineData("(let [count identity] (count 5))")]
    [InlineData("(chan :drop)\n(chan 2 :slide)")]
    [InlineData("(defn f [(df :type Frame)] (count df) (map identity df))")]
    [InlineData("(format nil \"~a\" 1)\n(net-format nil 1)\n(exit \"bye\")\n(atom 0 :validator nil)\n(tref 0 :validator nil)")]
    [InlineData("(defprotocol Turns (reverse [x]))\n(extend int Turns (reverse [x] x))\n(reverse 5)")]
    [InlineData("(definterface Turns (reverse [x]))\n(reverse 5)")]
    [InlineData("(defgeneric reverse [x])\n(defmethod reverse [x] x)\n(reverse 5)")]
    public void Check_says_nothing_of_what_a_built_in_takes(string source) => Assert.Empty(Messages(source));

    // A table is a quoted list, so that checking the file does not take its entries for calls.
    [Theory]
    [InlineData("Lispish.LibraryTypes.lsp")]
    [InlineData("Lispish.ModuleTypes.lsp")]
    [InlineData("Lispish.LibraryTypes.Frames.lsp")]
    [InlineData("Lispish.FormTypes.lsp")]
    public void Check_finds_nothing_in_a_type_table(string table)
    {
        using var reader = new StreamReader(typeof(Evaluator).Assembly.GetManifestResourceStream(table)!);
        Assert.Empty(Server.ForCheck(() => new Evaluator()).CheckText("file:///table.lsp", reader.ReadToEnd()));
    }
}

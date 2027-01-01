using Lispish.LanguageServer;

namespace Lispish.Tests;

[LooseByDefault]
public class CheckTypeArgumentsTests
{
    private static List<Finding> Found(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source).Where(f => f.Severity <= 2)
    ];

    [Theory]
    [InlineData("(println System.Environment.CurrentDirectory.Nope)")]
    [InlineData("(println System.DateTime.Now.Nope)")]
    [InlineData("(println System.String.Nope.Length)")]
    [InlineData("(def x (System.Array:Empty<Nope>))")]
    [InlineData("(defn f [] (new System.Collections.Generic.List<Nope>))")]
    [InlineData("(defn f [] (new System.Collections.Generic.List<Map<String>>))")]
    [InlineData("(defn f [] (new System.Collections.Generic.List<Keyword>))")]
    [InlineData("(defn f [] (new System.Collections.Generic.List<Map<String,Integer>>))")]
    [InlineData("(defn f [] (new System.String.Empty))")]
    public void What_is_not_there_is_reported(string code) => Assert.Single(Found(code));

    [Theory]
    [InlineData("(println System.Environment.CurrentDirectory.Length System.DateTime.Now.Year)")]
    [InlineData("(println (System.Environment.CurrentDirectory.Substring 1) System.DateTime.Now.TimeOfDay.Days)")]
    [InlineData("(defunion Box<A> (box (v :type A))) (defn f [] (new System.Collections.Generic.List<Box<Map<String,Integer>>>))")]
    [InlineData("(defclass Ref<T> (property V T)) (defn f [] (new Ref<Integer>))")]
    public void What_is_there_is_not_reported(string code) => Assert.Empty(Found(code));

    [Theory]
    [InlineData("(def l (new System.Collections.Generic.List<Integer>)) (.Add l 1) (.Count l)", "1")]
    [InlineData("(.Length (System.Array:Empty<String>))", "0")]
    [InlineData("(defunion Tree<A> (leaf) (node (kids :type System.Collections.Generic.List<Tree<A>>) (v :type A)))"
        + " (def l (new System.Collections.Generic.List<Tree<Integer>>)) (.Add l (leaf)) (.Count (.Kids (node l 1)))", "1")]
    [InlineData("(defunion Twig (bud) (twig (kids :type System.Collections.Generic.List<Twig>)))"
        + " (.Count (.Kids (twig (new System.Collections.Generic.List<Twig>))))", "0")]
    public void A_program_runs_with_these_type_arguments(string code, string value)
    {
        var evaluator = new Evaluator();

        Assert.Equal(value, evaluator.EvalAll(code).ToSyntax());
    }

    [Theory]
    [InlineData("(left :type Tree<A>)")]
    public void A_union_that_names_itself_wrongly_is_refused(string field) =>
        Assert.Throws<EvalException>(() => new Evaluator().EvalAll($"(defunion Tree<A> (leaf) (node {field} (v :type A)))"));

    [Fact]
    public void A_required_file_that_does_not_parse_is_reported()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "broken.lsp"), "(defn f []\n");
        var main = Path.Combine(folder, "main.lsp");
        File.WriteAllText(main, "(require \"broken.lsp\")\n(load \"broken.lsp\")\n");

        var checker = new Checker(() => new Evaluator());
        checker.Folder(folder);

        var found = checker.Check(main).Findings.Where(f => f.Code == "module").ToList();

        Assert.Equal(2, found.Count);
        Assert.Contains("broken.lsp does not parse", found[0].Message);
    }
}

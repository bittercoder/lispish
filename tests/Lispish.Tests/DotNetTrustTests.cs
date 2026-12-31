using System.Text.Json.Nodes;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// What of a package's and a program's .NET declarations an editor believes: it runs a member as code is typed only
/// where Lispish, or a package that the person trusts in their own settings, says that it is pure.
/// </summary>
public sealed class DotNetTrustTests
{
    // System.Guid:NewGuid is in no built-in declaration.
    private const string Claim = "(declare-dotnet System.Guid (member NewGuid :effect :pure))\n";

    private const string Checked =
        "(defconstraint ok :on Integer [] :check (fn [v] (System.Guid:NewGuid) false) :error (fn [v] \"was run\"))\n"
        + "(defn f [(x :type (Integer :ok))] x)\n(f 3)";

    private static PackageLibrary Package(string id, string declarations) => new(
        id, "1.0.0", [], new Dictionary<string, string> { [id + ".lsp"] = declarations }, [], null);

    private static IReadOnlyList<string> Found(string text, string? settings = null, params PackageLibrary[] packages)
    {
        using var evaluator = new Evaluator();
        var libraries = new ProjectLibraries(
            PackageScope.Empty.With(packages, [.. packages.Select(p => p.Id)]), false, true);
        var server = Server.ForCheck(() => evaluator, libraries);
        if (settings is not null) server.ApplySettings(JsonNode.Parse(settings));
        return [.. server.CheckText("file:///a.lsp", text).Select(f => f.Whole is { } whole ? $"{f.Message}\n{DiagnosticRenderer.Render(whole)}" : f.Message)];
    }

    private const string Trusts = """{"types":{"trustedPackages":["Acme.Types"]}}""";

    private static bool Ran(IEnumerable<string> found) => found.Any(m => m.Contains("was run"));

    [Fact]
    public void A_programs_claim_does_not_let_an_editor_run_a_member() =>
        Assert.False(Ran(Found(Claim + Checked, Trusts)));

    [Fact]
    public void A_packages_claim_does_not_either_until_the_person_trusts_it()
    {
        var package = Package("acme.types", Claim);

        Assert.False(Ran(Found(Checked, null, package)));
        Assert.True(Ran(Found(Checked, Trusts, package)));
    }

    [Theory]
    [InlineData("(project a (:lispish \"0.6\") (:main \"a.lsp\") (:trust \"acme.types\"))")]
    [InlineData("{\"types\":{\"trustedPackages\":[\"acme.types\"]}}")]
    public void A_project_file_cannot_grant_trust(string project)
    {
        using var folder = new ScriptFolder();
        folder.Write("project.lsp", project);
        folder.Write("lispish.json", project);
        folder.Write(".vscode/settings.json", "{\"lispish.types.trustedPackages\":[\"acme.types\"]}");
        var file = folder.Write("a.lsp", Checked);
        var libraries = new ProjectLibraries(
            PackageScope.Empty.With([Package("acme.types", Claim)], ["acme.types"]), false, true);
        using var evaluator = new Evaluator();
        var server = Server.ForCheck(() => evaluator, libraries);
        server.Folder(folder.Path);

        Assert.DoesNotContain(server.Check(file).Findings, f => f.Whole is { } whole && DiagnosticRenderer.Render(whole).Contains("was run"));
    }

    [Fact]
    public void A_programs_caution_wins_over_a_trusted_packages_claim() =>
        Assert.False(Ran(Found("(declare-dotnet System.Guid :effect :effects)\n" + Checked, Trusts,
            Package("acme.types", Claim))));

    [Theory]
    [InlineData("", "(a b)", ":reads")]
    [InlineData("(declare-dotnet System.Guid :effect :effects)", "(a b)", ":effects")]
    public void The_programs_declaration_wins_over_a_packages(string program, string _, string expected)
    {
        using var evaluator = new Evaluator();
        evaluator.UsePackages(PackageScope.Empty.With(
            [Package("acme.types", "(declare-dotnet System.Guid :effect :reads)")], ["acme.types"]));
        evaluator.EvalAll(program + "\n(defn f [] (System.Guid:NewGuid))");

        Assert.Equal(expected, evaluator.EvalAll("(:effect (effect-of f))").ToSyntax());
    }

    [Fact]
    public void Packages_that_disagree_are_warned_of_and_the_more_cautious_is_used()
    {
        var found = Found("(defn f [] (declare pure) (System.Guid:NewGuid))", null,
            Package("acme.types", Claim), Package("other.types", "(declare-dotnet System.Guid :effect :effects)"));

        Assert.Contains(found, m => m.Contains("acme.types and other.types disagree about System.Guid:NewGuid"));
        Assert.Contains(found, m => m.Contains("declared pure, but calls System.Guid:NewGuid"));
    }

    [Theory]
    [InlineData("(declare-dotnet System.Nothing :effect :pure)", "'System.Nothing' is not a .NET type")]
    [InlineData("(declare-dotnet System.Guid (member NewGuidd :effect :pure))", "'System.Guid' has no public member 'NewGuidd'")]
    [InlineData("(declare-dotnet System.Guid (member ToString [shape] :effect :pure))", "no overload of System.Guid:ToString takes [shape]")]
    [InlineData("(declare-dotnet System.Guid (member ToString [(format :type Int32)] :effect :pure))", "no overload of System.Guid:ToString takes [(format :type Int32)]")]
    public void A_declaration_of_what_is_not_there_is_reported(string declaration, string said) =>
        Assert.Contains(Found(declaration), m => m.Contains(said));

    [Theory]
    [InlineData("(declare-dotnet System.Guid (member ToString [format] :effect :pure) (member NewGuid :effect :pure))")]
    [InlineData("(declare-dotnet System.Collections.Generic.List<T> (member Add [(item :type T)] :effect :effects) (member Count :effect :reads))")]
    [InlineData("(declare-dotnet System.String (member ToUpper [] :effect :pure) (member new :effect :pure))")]
    [InlineData("(declare-dotnet Acme.Widget :effect :pure)")]
    public void A_declaration_of_what_is_there_or_cannot_be_judged_is_not_reported(string declaration) =>
        Assert.Empty(Found(declaration));

    [Fact]
    public void A_required_modules_declarations_are_the_programs()
    {
        using var folder = new ScriptFolder();
        folder.Write("claims.lsp", "(module claims)\n(declare-dotnet System.Guid :effect :effects)\n");
        var file = folder.Write("a.lsp", "(require claims)\n(defn f [] (declare pure) (System.Guid:NewGuid))");
        using var evaluator = new Evaluator();
        var server = Server.ForCheck(() => evaluator);
        server.Folder(folder.Path);

        Assert.Contains(server.Check(file).Findings, f => f.Code == "not-pure");
    }

    [Fact]
    public void Every_built_in_declaration_names_members_that_are_there()
    {
        using var stream = typeof(Evaluator).Assembly.GetManifestResourceStream("Lispish.DotNet.lsp")!;
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();

        Assert.DoesNotContain(Found(text), m => m.Contains("is not a .NET") || m.Contains("no public") || m.Contains("no overload"));
    }
}

using Lispish.Web;

namespace Lispish.Web.Tests;

/// <summary><c>lispish-web check</c>, which knows the names that its host adds by asking it.</summary>
public sealed class CheckTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-web-check-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private (int Code, string Output) Check(string source, Func<Evaluator>? make)
    {
        var file = Path.Combine(_folder, "app.lsp");
        File.WriteAllText(file, source);
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Check.Run(file, output, errors, make: make);
        return (code, output.ToString().Trim());
    }

    // Calling serve, without defining it, is what says that it is a web program.
    private const string Serving = "(configure-app (lambda (app) app))\n(serve :urls \"http://localhost:0\")";

    [Fact]
    public void A_file_that_only_serves_is_sound_under_lispish_web()
    {
        Assert.Equal((0, "Checked 1 file: no problems."), Check(Serving, LispishWeb.NewEvaluator));
        // Without the host, its names are known from that too.
        Assert.Equal((0, "Checked 1 file: no problems."), Check(Serving, null));
    }

    [Fact]
    public void An_undefined_name_in_an_endpoint_is_reported()
    {
        const string source = "(defendpoints E (get \"/a\" () string (no-such-thing 1)))";
        foreach (var make in new Func<Evaluator>?[] { LispishWeb.NewEvaluator, null })
            Assert.Equal((1, "Checked 1 file: 1 warning."), Check(source, make));
    }

    [Fact]
    public void The_endpoint_helpers_are_known_in_an_endpoint()
    {
        const string source = """
            (service System.Object :scoped (lambda (provider) (new System.Object)))
            (defendpoints E
              (:prefix "/api")
              (get "/a/{id}" ((id int)) (:attributes (Authorize)) (if (> id 0) (ok (Results:Text "x")) (not-found)))
              (post "/a" ((http HttpContext)) (created "/a" (bad-request (status 400))))
              (delete "/a" () (no-content)))
            """;
        foreach (var make in new Func<Evaluator>?[] { LispishWeb.NewEvaluator, null })
            Assert.Equal((0, "Checked 1 file: no problems."), Check(source, make));
    }

    [Fact]
    public void An_endpoint_may_write_its_parameters_as_a_vector()
    {
        const string source = """
            (defendpoints E
              (get "/a/{id}" [(id int)] (ok id))
              (delete "/a" [] (no-content)))
            """;
        foreach (var make in new Func<Evaluator>?[] { LispishWeb.NewEvaluator, null })
            Assert.Equal((0, "Checked 1 file: no problems."), Check(source, make));
    }

    [Fact]
    public void Every_name_that_the_host_adds_is_in_the_table_that_is_used_without_it()
    {
        using var plain = new Evaluator();
        using var web = LispishWeb.NewEvaluator();

        // Names of .NET types, such as Results, are never reported as undefined.
        var added = web.GlobalNames().Except(plain.GlobalNames()).ToList();

        Assert.Contains("serve", added);
        Assert.Equal([], added.Where(n => !char.IsUpper(n[0]) && !Lispish.WebHost.Names.Contains(n)));
    }
}

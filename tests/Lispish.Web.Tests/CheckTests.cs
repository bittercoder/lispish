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

namespace Lispish.Tests;

/// <summary><c>(types module)</c> lists what a module exports that is a type.</summary>
public sealed class ModuleTypesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Run(string code)
    {
        File.WriteAllText(Path.Combine(_folder, "shop.lsp"), """
            (module shop (export Order OrderId Colour Shape? price))
            (defrecord Order [id])
            (defrecord Hidden [id])
            (deftype OrderId Int32)
            (defenum Colour :red :green)
            (defunion Shape (Circle r) (Square side))
            (defn price [] 1)
            """);
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(require \"{Path.Combine(_folder, "shop.lsp").Replace('\\', '/')}\")");
        return evaluator.EvalAll(code).ToSyntax();
    }

    [Fact]
    public void Lists_the_types_a_module_exports() =>
        Assert.Equal("(Colour Order OrderId Shape)", Run("(map :name (types shop))"));

    [Fact]
    public void Keeps_the_kinds_asked_for() =>
        Assert.Equal("(Order)", Run("(map :name (types shop :record))"));
}

using Lispish;

namespace Lispish.Tests;

/// <summary>How the files of the core library are put in order: each says what it needs, and is loaded after that.</summary>
public class CoreLoadingTests
{
    private static CoreFile File(string name, string source) => Core.Read(name, source);

    private static string[] Order(params CoreFile[] files) => [.. Core.Order(files).Select(f => f.Name)];

    [Fact]
    public void AFileIsLoadedAfterTheFilesItNeeds() =>
        Assert.Equal(["a", "b", "c"], Order(File("c", "(needs b)"), File("b", "(needs a)"), File("a", "(def x 1)")));

    [Fact]
    public void FilesThatNeedNothingAreInAlphabeticalOrder() =>
        Assert.Equal(["a", "b", "c"], Order(File("c", ""), File("a", ""), File("b", "")));

    [Fact]
    public void AFileNeededByTwoIsLoadedOnce() =>
        Assert.Equal(["base", "left", "right", "top"],
            Order(File("top", "(needs left right)"), File("left", "(needs base)"), File("right", "(needs base)"),
                File("base", "")));

    [Fact]
    public void TheNeedsFormIsNotPartOfTheFilesCode()
    {
        var file = File("a", "(needs b c) (def x 1) (def y 2)");
        Assert.Equal(["b", "c"], file.Needs);
        Assert.Equal(2, file.Forms.Count);
    }

    [Fact]
    public void ANeedForAFileThatIsNotThereIsAnError()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Order(File("a", "(needs missing)")));
        Assert.Contains("a needs missing", error.Message);
    }

    [Fact]
    public void FilesThatNeedEachOtherAreAnError()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Order(File("a", "(needs b)"), File("b", "(needs c)"), File("c", "(needs a)")));
        Assert.Contains("a, b, c", error.Message);
    }

    [Fact]
    public void TheLibrarysFilesAreAllThere() => Assert.Contains("sequences", Core.Files.Select(f => f.Name));

    // A file that uses what it does not say it needs would work only by the luck of the order the others load in.
    [Fact]
    public void EachFileWorksWithOnlyTheFilesItNeeds()
    {
        var failures = new List<string>();
        foreach (var file in Core.Files)
        {
            
            try { using var evaluator = new Evaluator(Core.Closure(file.Name).SelectMany(f => f.Forms).ToList()); }
            catch (Exception e) { failures.Add($"{file.Name}: {e.Message}"); }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void A_bad_type_name_in_a_core_file_says_where_it_is()
    {
        var file = File("broken", "(def x 1)\n(defn f [(a :type Sequ)] a)");
        var error = Assert.Throws<InvalidOperationException>(() => new Evaluator(file.Forms));
        Assert.Equal("lispish-embedded:/core/broken.lsp:2: unknown type Sequ", error.Message);
    }
}

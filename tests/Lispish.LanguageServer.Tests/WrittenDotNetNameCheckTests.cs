using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

[LooseByDefault]
public class WrittenDotNetNameCheckTests
{
    [Theory]
    [InlineData("(def parse System.Enum:Parse)\n(parse<System.DayOfWeek> \"Monday\")")]
    [InlineData("(defn f<A> [(xs :type System.Collections.Generic.List<A>)] xs)")]
    [InlineData("(defn f [(xs :type System.Collections.Generic.Dictionary<String,Integer>)] xs)")]
    [InlineData("(try (println 1) (catch System.Exception e (println e)))")]
    public void ANameThatDotNetHasIsNotReported(string source) => Assert.Empty(Messages(source));

    [Theory]
    [InlineData("(def parse System.Enum:Parse)\n(parse<DayOfWek> \"Monday\")", "no type is named DayOfWek")]
    [InlineData("(defn f [(xs :type System.Collections.Generic.List<Nope>)] xs)", "no type is named Nope")]
    [InlineData("(defrecord R [(a :type (Seq Nope))])", "no type has this name")]
    [InlineData("(def a (System.Text.StringBuilder.))", "nothing is named System.Text.StringBuilder.")]
    [InlineData("(try (println 1) (catch String e (println e)))", "String is not a type of exception")]
    [InlineData("(import System.Text.StringBuilder)\n(def a (StringBuilder.))", "nothing is named StringBuilder.")]
    [InlineData("(defn f [x] x)\n(f<Int32> 1)", "'f<Int32>' is not defined")]
    public void ATypeNameThatMeansNothingIsReported(string source, string expected) =>
        Assert.Equal(expected, Assert.Single(Messages(source)));

    [Fact]
    public void ATypeVariableOfANestedFunctionIsATypeThere() => Assert.DoesNotContain("no type is named T",
        Messages("(when true (defn f<T> [(x :type System.Collections.Generic.List<T>)] x))"));

    private static IReadOnlyList<string> Messages(string source)
    {
        var folder = Directory.CreateTempSubdirectory("writtennames").FullName;
        try
        {
            var path = Path.Combine(folder, "main.lsp");
            File.WriteAllText(path, source);
            var server = Server.ForCheck(() => new Evaluator());
            return server.Check(path).Findings.Select(f => f.Message).ToList();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

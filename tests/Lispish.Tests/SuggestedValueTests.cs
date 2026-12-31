using System.Text.RegularExpressions;

namespace Lispish.Tests;

// A suggest set of an option that C# checks is written twice, so the two are held to each other: every value offered is
// taken, and what the check says it takes is what is offered.
public class SuggestedValueTests
{
    private const string Frame = "(require lispish.frames :as f) (def d (f/parse-csv \"a,b\\nx,1\")) ";

    [Theory]
    [InlineData("join", "how", "(f/join d d :on :a :how «»)", true)]
    [InlineData("to-json", "shape", "(f/to-json d :shape «»)", true)]
    [InlineData("bar", "theme", "(f/bar d :x :a :y :b :theme «»)", true)]
    [InlineData("line", "theme", "(f/line d :x :a :y :b :theme «»)", true)]
    [InlineData("scatter", "theme", "(f/scatter d :x :b :y :b :theme «»)", true)]
    [InlineData("histogram", "theme", "(f/histogram d :b :theme «»)", true)]
    [InlineData("parse-csv", "short-rows", "(f/parse-csv \"a,b\\n1\" :short-rows «»)", true)]
    [InlineData("parse-csv", "long-rows", "(f/parse-csv \"a,b\\n1,2,3\" :long-rows «»)", true)]
    [InlineData("pivot-wider", "combine", "(f/pivot-wider d :names-from :a :values-from :b :combine «»)", true)]
    [InlineData("write", "format", "(f/write d \"«dir»/out\" :format «»)", false)]
    [InlineData("write", "shape", "(f/write d \"«dir»/out.json\" :shape «»)", true)]
    [InlineData("read", "format", "(f/write d \"«dir»/in\" :format «») (f/read \"«dir»/in\" :format «»)", false)]
    [InlineData("scan", "format", "(f/write d \"«dir»/in\" :format «») (f/collect (f/scan \"«dir»/in\" :format «»))", false)]
    [InlineData("sink", "format", "(f/sink (f/lazy d) \"«dir»/sunk\" :format «»)", false)]
    [InlineData("read", "short-rows", "(f/write d \"«dir»/in.csv\") (f/read \"«dir»/in.csv\" :short-rows «»)", true)]
    [InlineData("read", "long-rows", "(f/write d \"«dir»/in.csv\") (f/read \"«dir»/in.csv\" :long-rows «»)", true)]
    [InlineData("scan", "short-rows", "(f/write d \"«dir»/in.csv\") (f/collect (f/scan \"«dir»/in.csv\" :short-rows «»))", true)]
    [InlineData("scan", "long-rows", "(f/write d \"«dir»/in.csv\") (f/collect (f/scan \"«dir»/in.csv\" :long-rows «»))", true)]
    public void The_values_offered_are_those_that_are_checked(string function, string option, string call, bool allNamed)
    {
        var folder = Directory.CreateTempSubdirectory("lispish-suggest").FullName;
        try
        {
            using var evaluator = new Evaluator();
            evaluator.EvalAll(Frame);
            var parameter = evaluator.SignaturesOf($"f/{function}")[0].Parameters.Single(p => p.Name == option);
            var offered = Assert.IsType<ValuesType>(parameter.Type).Values.Select(v => v.Value.ToSyntax()).ToList();
            string With(string value) => call.Replace("«dir»", folder.Replace("\\", "/")).Replace("«»", value);

            Assert.True(Assert.IsType<ValuesType>(parameter.Type).Open);
            // :error asks for the refusal of the data that the other values deal with.
            foreach (var value in offered.Where(v => v != ":error")) evaluator.EvalAll(With(value));
            if (offered.Contains(":error"))
                Assert.DoesNotContain("was given", Record.Exception(() => evaluator.EvalAll(With(":error")))?.Message ?? "");

            var refused = Assert.Throws<EvalException>(() => evaluator.EvalAll(With(":no-such-value"))).Detail;
            // Where a text is taken too, the check does not name the keywords alone.
            if (!allNamed) return;
            var named = Regex.Matches(refused.Split("but was given")[0], ":[a-z-]+").Select(m => m.Value)
                .Where(v => v != ":" + option);
            Assert.Equal(offered.Order(), named.Distinct().Order());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

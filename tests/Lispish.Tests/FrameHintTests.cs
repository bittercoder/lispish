using Lispish;

namespace Lispish.Tests;

/// <summary>What the errors of the grouping, joining and reshaping verbs say to do.</summary>
[TestClass(DisableParallelization = true)]
public class FrameHintTests
{
    private const string Source = """
        (require lispish.frames :as f)
        (define t (f/columns :fruit #("a" "a") :q #("x" "x") :units #(1 2)))

        """;

    [Theory]
    [InlineData("(f/group-by t :unit)", "Did you mean :units?")]
    [InlineData("(f/group-by t (+ :units 1))", "Give it a name: (:name (+ :units 1))")]
    [InlineData("(f/agg t :x (+ :units 1))", "Summarise it, as (sum :units), or group by it.")]
    [InlineData("(f/agg t :x (sum :unit))", "Did you mean :units?")]
    [InlineData("(f/agg t :x (sum :fruit))", "(n-distinct :fruit)")]
    [InlineData("(f/agg t (count) :n)", "Each summary needs a name before it, as :n (count)")]
    [InlineData("(f/agg t :n)", "as :n (count)")]
    [InlineData("(f/join t t :on :unit)", "Did you mean :units?")]
    [InlineData("(f/join t t)", "from those both frames have: :fruit :q :units")]
    [InlineData("(f/join t t :on :units :how \"left\")", "Did you mean :left?")]
    [InlineData("(f/join t t :on :units :hwo :left)", "Did you mean :how?")]
    [InlineData("(f/pivot-wider t :names-from :q :values-from :units)", ":values-from :units :combine :sum)")]
    [InlineData("(f/append t (f/group-by t :q))", "Summarise it with f/agg")]
    [InlineData("(define k 5) (f/group-by t k)", "Give a column name, such as :region.")]
    [InlineData("(f/join (f/columns :units #(\"1\")) t :on :units)", "(f/with t :units (str :units))")]
    public void SaysWhatToDo(string source, string hint) => Assert.Contains(hint, FrameErrors.Of(Source + source).Shown);

    [Theory]
    [InlineData("(f/join t t :on :units :how :left :how :inner)", "f/join: the option :how is given twice", ":how")]
    [InlineData("(f/pivot-longer t #(:units :units))", "f/pivot-longer: :units is named twice", ":units")]
    [InlineData("(f/pivot-wider t :names-from :q :values-from :q)", "f/pivot-wider: :names-from and :values-from are both :q", ":q")]
    [InlineData("(f/agg t (count) :n)", "f/agg: expected a name for a column, but was given (count)", "(count)")]
    [InlineData("(f/agg t :x (count :units :fruit))", "count takes one column or expression, or nothing to count the rows, but was given 2", ":fruit")]
    [InlineData("(f/agg t :x (first :units :fruit))", "first takes one column or expression, but was given 2", ":fruit")]
    public void NothingWrongIsAccepted(string source, string message, string underlined)
    {
        var error = FrameErrors.Of(Source + source);
        Assert.Contains(message, error.Message);
        Assert.Equal(underlined, error.Underlined);
    }

    [Fact]
    public void AnUnknownColumnInFull() => Assert.Equal("""
        error: Unknown column
          ┌─ input:3:15
          │
        3 │ (f/group-by t :unit)
          │               ^^^^^ the frame has no :unit column

        f/group-by: there is no column :unit; the columns are :fruit :q :units. To mean the keyword itself, write (lit :unit)

        Did you mean :units?

            (f/group-by t :units)
        """.ReplaceLineEndings("\n"), FrameErrors.Of(Source + "(f/group-by t :unit)").Shown.TrimEnd());
}

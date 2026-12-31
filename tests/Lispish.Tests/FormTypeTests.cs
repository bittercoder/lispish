namespace Lispish.Tests;

/// <summary>The types of the parts of special forms and library macros, read from FormTypes.lsp.</summary>
public class FormTypeTests
{
    private static string Parts(string name)
    {
        using var evaluator = new Evaluator();
        return string.Join(", ", evaluator.SignaturesOf(name)[0].Parameters.Select(p => $"{p.Name} {p.Type}"));
    }

    [Theory]
    [InlineData("if", "test Boolean, then Any, else Any")]
    [InlineData("when", "test Boolean, body Any")]
    [InlineData("quote", "x Any")]
    [InlineData("<!", "ch Chan")]
    [InlineData("new", "Type Symbol, argument Any")]
    public void A_form_says_what_its_parts_take(string name, string parts) => Assert.Equal(parts, Parts(name));

    [Fact]
    public void A_name_that_a_program_defines_again_has_no_types_of_the_forms()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defmacro when [test] test)");
        Assert.All(evaluator.SignaturesOf("when")[0].Parameters, p => Assert.Null(p.Type));
    }

    [Theory]
    [InlineData("if", "else")]
    [InlineData("mutable-set", "Type")]
    [InlineData("unknowns", "module")]
    [InlineData("when", "body")]
    public void A_part_that_may_be_left_out_has_its_whole_name(string name, string part)
    {
        using var evaluator = new Evaluator();
        Assert.Contains(evaluator.SignaturesOf(name)[0].Parameters, p => p.Name == part);
    }
}

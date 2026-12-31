namespace Lispish.Tests;

/// <summary><c>declare-dotnet</c>: what a program says .NET members do, and what is made of it.</summary>
public sealed class DotNetDeclarationTests
{
    private static string Effect(string program, string function)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(program);
        return evaluator.EvalAll($"(:effect (effect-of {function}))").ToSyntax();
    }

    [Theory]
    [InlineData("", ":unknown")]
    [InlineData("(declare-dotnet System.Environment :effect :pure)", ":pure")]
    [InlineData("(declare-dotnet System.Environment :effect :reads)", ":reads")]
    [InlineData("(declare-dotnet System.Environment :effect :pure (member SetEnvironmentVariable :effect :effects))", ":effects")]
    [InlineData("(declare-dotnet System.Environment (member GetEnvironmentVariable :effect :pure))", ":unknown")]
    [InlineData("(declare-dotnet System.Environment (member SetEnvironmentVariable [variable value] :effect :effects))", ":effects")]
    [InlineData("(declare-dotnet System.Environment (member SetEnvironmentVariable [variable value target] :effect :effects))", ":unknown")]
    public void A_static_member_has_the_effect_that_is_declared(string declared, string expected) =>
        Assert.Equal(expected, Effect(declared + "\n(defn f [] (System.Environment:SetEnvironmentVariable \"a\" \"b\"))", "f"));

    [Theory]
    [InlineData("(defn f [] (System.Math:Abs -1))")]
    [InlineData("(defn f [] (System.Math.Abs -1))")]
    [InlineData("(defn f [] (.ToUpper \"a\"))")]
    [InlineData("(defn f [(s :type String)] (.Trim s))")]
    public void Built_in_declarations_cover_calls_however_they_are_written(string program) =>
        Assert.Equal(":pure", Effect(program, "f"));

    [Fact]
    public void A_member_of_a_receiver_that_is_not_known_is_unknown() =>
        Assert.Equal(":unknown", Effect("(defn f [s] (.Trim s))", "f"));

    [Theory]
    [InlineData("(fn [x] (println x))", ":effects")]
    [InlineData("(fn [x] x)", ":pure")]
    public void A_member_can_have_the_effect_of_the_function_it_is_given(string action, string expected) =>
        Assert.Equal(expected, Effect($"""
            (defn f [(items :type System.Collections.Generic.List<Integer>)] (.ForEach items {action}))
            """, "f"));

    [Fact]
    public void A_later_declaration_of_the_programs_replaces_an_earlier_one() =>
        Assert.Equal(":reads", Effect("""
            (declare-dotnet System.Environment :effect :pure)
            (declare-dotnet System.Environment :effect :reads)
            (defn f [] (System.Environment:Exit 1))
            """, "f"));

    [Theory]
    [InlineData("(declare-dotnet)")]
    [InlineData("(declare-dotnet \"System.String\" :effect :pure)")]
    [InlineData("(declare-dotnet System.String :effect :harmless)")]
    [InlineData("(declare-dotnet System.String :efect :pure)")]
    [InlineData("(declare-dotnet System.String (method Trim :effect :pure))")]
    [InlineData("(declare-dotnet System.String (member Trim :effect (of action)))")]
    [InlineData("(declare-dotnet-assembly \"System.Runtime\" :versions \"10\")")]
    public void A_declaration_that_is_written_wrongly_is_an_error(string program)
    {
        using var evaluator = new Evaluator();

        Assert.Throws<EvalException>(() => evaluator.EvalAll(program));
    }

    [Fact]
    public void Versions_that_leave_out_the_loaded_assembly_leave_out_the_files_declarations() =>
        Assert.Equal(":unknown", Effect("""
            (declare-dotnet-assembly "System.Private.CoreLib" :versions "[1.0,2.0)")
            (declare-dotnet System.Environment :effect :pure)
            (defn f [] (System.Environment:Exit 1))
            """, "f"));
}

/// <summary>What is offered while a declaration is typed, closed or not.</summary>
public sealed class DotNetDeclarationCompletionTests
{
    private static IReadOnlyList<string> Offered(string source)
    {
        using var evaluator = new Evaluator();
        return new Completer(evaluator).Complete(source.Replace("|", ""), source.IndexOf('|')).Items;
    }

    [Theory]
    [InlineData("(declare-dotnet System.Guid (member NewG|))")]
    [InlineData("(declare-dotnet System.Guid (member NewG|")]
    public void Members_of_the_type_are_completed(string source) => Assert.Equal(["NewGuid"], Offered(source));

    [Theory]
    [InlineData("(declare-dotnet System.Guid :effect :re|)")]
    [InlineData("(declare-dotnet System.Guid (member NewGuid :effect :re|")]
    public void Effects_are_completed(string source) => Assert.Equal([":reads"], Offered(source));

    [Theory]
    [InlineData("(declare-dotnet System.Gui|)")]
    [InlineData("(declare-dotnet System.Gui|")]
    public void Type_names_are_completed(string source) => Assert.Contains("Guid", Offered(source));
}

/// <summary>Overloads, members that are named rather than called, and constructors.</summary>
public sealed class DotNetDeclarationOverloadTests
{
    private static string Effect(string program)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(program);
        return evaluator.EvalAll("(:effect (effect-of f))").ToSyntax();
    }

    [Theory]
    // Trim(char) is the program's, and Trim(params char[]) is still the built-in one.
    [InlineData("(declare-dotnet System.String (member Trim [trimChar] :effect :effects))\n(defn f [] (.Trim \"a\" \\x))", ":effects")]
    [InlineData("(defn f [] (map System.Math:Abs [1]))", ":pure")]
    [InlineData("(defn f [] System.Environment.NewLine)\n(declare-dotnet System.Environment (member NewLine :effect :reads))", ":reads")]
    [InlineData("(declare-dotnet System.Threading.Thread :effect :pure)\n(defn f [] (System.Threading.Thread:new (fn [] (println 1))))", ":effects")]
    public void The_declaration_that_fits_is_used(string program, string expected) =>
        Assert.Equal(expected, Effect(program));

    [Fact]
    public void A_member_that_is_named_is_asked_about()
    {
        using var evaluator = new Evaluator();

        Assert.Equal(":pure", evaluator.EvalAll("(:effect (effect-of System.Math:Abs))").ToSyntax());
    }
}

namespace Lispish.Extension.Tests;

// What a form's name means where a program, or the language's own code, has the name for something else.
public sealed class NativeFormNameTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-forms-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Evaluator Make()
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(new NativeForm
        {
            Signature = "(step [thing...])",
            Doc = "Says that it ran.",
            Example = "(step)",
            Parts = [FormPart.Data("[thing...]")],
            Run = static (_, _) => Step.Value(new StringValue("form"))
        });
        return evaluator;
    }

    private static string Run(string source)
    {
        using var evaluator = Make();
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(step)", "\"form\"")]
    [InlineData("(let [step (fn [x] x)] (step 1))", "1")]
    [InlineData("(defn f [step] (step 1)) (f (fn [x] x))", "1")]
    [InlineData("(defn f [] (defn step [x] x) (step 2)) (f)", "2")]
    [InlineData("(defn f [] (step)) (defn step [] \"mine\") (f)", "\"mine\"")]
    [InlineData("(defmacro m [] :expanded) (defn f [step] (step (m))) (macroexpand-all '(fn [step] (step (m))))",
        "(fn [step] (step :expanded))")]
    [InlineData("(defn-async f [step] (await (step 1))) (defn-async g [x] x) (await (f g))", "1")]
    [InlineData("(defn-async g [x] x) (defn-async f [step] (step (await (g 3)))) (await (f (fn [x] x)))", "3")]
    public void WhatTheProgramBindsIsCalledInsteadOfTheForm(string source, string result) =>
        Assert.Equal(result, Run(source));

    [Fact]
    public void AnAsyncFunctionThatCallsItsOwnParameterStillUsesNoStack() => Assert.Equal(":done", Run(
        "(defn-async loop [step n] (if (= n 0) :done (await (step step (- n 1))))) (await (loop loop 100000))"));
}

public sealed class NativeFormTemplateTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-forms-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ATemplateMayCallAPrivateHelperWhoseNameIsNearAClause()
    {
        var module = Path.Combine(_folder, "m.lsp");
        File.WriteAllText(module, "(module acme.m (export run))\n(defn thne [x] x)\n(defmacro run [] `(for-range [i# 0 1] (thne i#)))\n");
        using var evaluator = new Evaluator();
        evaluator.DefineForm(ForRange.Form);
        Assert.Equal("nil", evaluator.EvalAll($"(require \"{module.Replace("\\", "/")}\" :as m) (m/run)").ToSyntax());
    }
}

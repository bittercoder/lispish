namespace Lispish.Tests;

// (declare (shape ...)) in a macro: how its calls are checked. What is shown for a mistake is also held by the error cases.
[TestClass(DisableParallelization = true)]
public class MacroShapeTests
{
    private const string ForRange =
        """
        (defmacro for-range [[name from to] & body]
          "Runs the body for each number."
          (declare (shape [(:name name) from to] & body
                          (:example (for-range [i 0 3] (println i)))))
          `(map (fn [~name] ~@body) (range ~from ~to)))

        """;

    private static string Run(string program)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(program).ToSyntax();
    }

    private static EvalException Fails(string program)
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<EvalException>(() => evaluator.EvalAll(program));
    }

    [Fact]
    public void A_call_that_fits_the_shape_expands_as_before() =>
        Assert.Equal("(0 2 4)", Run(ForRange + "(for-range [i 0 3] (* i 2))"));

    [Theory]
    [InlineData("(for-range [i 2] i)", "for-range: to is missing from [name from to]")]
    [InlineData("(for-range [i 2 5 9] i)", "for-range: 9 is one more than [name from to] takes")]
    [InlineData("(for-range 5 i)", "for-range: [name from to] is a vector, not 5")]
    [InlineData("(for-range [5 2 3] 1)", "for-range: expected a name to bind, got 5")]
    [InlineData("(for-range)", "for-range: [name from to] is missing from for-range")]
    public void A_call_that_does_not_fit_says_which_part(string call, string message) =>
        Assert.StartsWith(message, Fails(ForRange + call).Message);

    [Fact]
    public void The_error_shows_the_shape_and_the_example()
    {
        var shown = DiagnosticRenderer.Render(Fails(ForRange + "(for-range [i 2] i)"));
        Assert.Contains("(for-range [name from to] [body...])", shown);
        Assert.Contains("For example: (for-range [i 0 3] (println i))", shown);
    }

    [Fact]
    public void Optional_parts_options_literals_and_clauses_are_matched()
    {
        const string macro =
            """
            (defmacro each [x in coll & rest]
              (declare (shape (:name x) 'in coll &optional :loudly & body &key step (:name as)
                              (:clause finally & forms)))
              nil)

            """;
        Assert.Equal("nil", Run(macro + "(each x in y)"));
        Assert.Equal("nil", Run(macro + "(each x in y :loudly 1 2 :step 2 :as z (finally 3))"));
        Assert.StartsWith("each: expected in, got of", Fails(macro + "(each x of y)").Message);
        Assert.StartsWith("each: expected :loudly, got 1", Fails(macro + "(each x in y 1)").Message);
        Assert.StartsWith("each: unknown option :stpe", Fails(macro + "(each x in y :loudly :stpe 2 3)").Message);
        Assert.StartsWith("each: there is more than one finally clause",
            Fails(macro + "(each x in y (finally 1) (finally 2))").Message);
    }

    [Fact]
    public void A_list_written_over_and_over_has_each_part_every_time()
    {
        const string macro =
            """
            (defmacro with-all [bindings & body]
              (declare (shape (:each (:name name) value) & body))
              `(let ~bindings ~@body))

            """;
        Assert.Equal("3", Run(macro + "(with-all [a 1 b 2] (+ a b))"));
        Assert.StartsWith("with-all: value is missing from the last of",
            Fails(macro + "(with-all [a 1 b] a)").Message);
    }

    private const string InOrder =
        """
        (defmacro in-order [bindings & body]
          (declare (shape (:in-turn name value) & body))
          (cons 'let (cons bindings body)))

        """;

    [Fact]
    public void Names_bound_in_turn_may_be_patterns()
    {
        Assert.Equal("6", Run(InOrder + "(in-order [a 1 [b c] [2 (+ a 2)]] (+ a b c))"));
        Assert.Equal("nil", Run(InOrder + "(in-order [])"));
    }

    [Theory]
    [InlineData("(in-order [a] a)", "in-order: value is missing from the last of [name value...]")]
    [InlineData("(in-order 5 1)", "in-order: [name value...] is a vector, not 5")]
    [InlineData("(in-order [5 1] 1)", "in-order: expected a name to bind, got 5")]
    public void Names_bound_in_turn_that_are_written_wrongly_are_refused(string call, string message) =>
        Assert.StartsWith(message, Fails(InOrder + call).Message);

    private const string Across =
        """
        (defmacro across [bindings body]
          (declare (shape (:in-turn name source :when :while :let) body))
          (list 'for bindings body))

        """;

    [Fact]
    public void Modifiers_may_be_written_among_names_bound_in_turn() =>
        Assert.Equal("(20 30)", Run(Across + "(across [x [1 2 3 4] :when (> x 1) :while (< x 4) :let [y (* x 10)]] y)"));

    [Theory]
    [InlineData("(across x x)", "across: the bindings are written in a vector")]
    [InlineData("(across [] 1)", "across: there is nothing to go through")]
    [InlineData("(across [:when true x [1]] x)", "across: :when has no name and source before it")]
    [InlineData("(across [x] x)", "across: x has no source after it")]
    [InlineData("(across [x [1] y] x)", "across: y has no source after it")]
    [InlineData("(across [x [1] :unless true] x)", "across: :unless is not a modifier")]
    [InlineData("(across [x [1] :when] x)", "across: :when has nothing after it")]
    [InlineData("(across [x [1] :let y] x)", "across: :let takes a vector of names and values")]
    [InlineData("(across [x [1] :let [y]] x)", "across: value is missing from the last of :let")]
    [InlineData("(across [5 [1]] 1)", "across: expected a name to bind, got 5")]
    public void Modified_bindings_that_are_written_wrongly_are_refused(string call, string message) =>
        Assert.StartsWith(message, Fails(Across + call).Message);

    [Theory]
    [InlineData("(:in-turn name)", "declare: :in-turn takes a name for each name and one for each value")]
    [InlineData("(:in-turn name name)", "declare: :in-turn takes a name for each name and one for each value")]
    [InlineData("(:in-turn name value :unless)", "declare: :unless is not a modifier")]
    [InlineData("(:in-turn name value :when :when)", "declare: :when is listed twice")]
    public void A_shape_that_binds_in_turn_wrongly_is_refused(string part, string message) =>
        Assert.StartsWith(message, Fails($"(defmacro m [b] (declare (shape {part})) b)\n(m [])").Message);

    [Fact]
    public void A_macro_without_a_declaration_is_as_before() =>
        Assert.Equal("(1 2)", Run("(defmacro m [& xs] `(list ~@xs)) (m 1 2)"));

    [Fact]
    public void A_function_of_the_programs_own_named_declare_is_still_called() =>
        Assert.Equal("2", Run("(defn declare [x] (+ x 1)) (defmacro m [] (declare 1)) (m)"));

    [Theory]
    [InlineData("(declare (shapes x))", "declare: only a shape can be declared, not (shapes x)")]
    [InlineData("(declare (shape (:nme x)))", "declare: a shape has no :nme")]
    [InlineData("(declare (shape &rest x))", "declare: a shape has no &rest")]
    [InlineData("(declare (shape x x))", "declare: two parts are named x")]
    [InlineData("(declare (shape &optional))", "declare: &optional has no part after it")]
    [InlineData("(declare (shape & x y))", "declare: one part follows &, and it repeats")]
    [InlineData("(declare (shape 5))", "declare: 5 is not a part of a shape")]
    [InlineData("(declare (shape (:define x :thing)))", "declare: :thing is not a kind of definition")]
    [InlineData("(declare (shape (:clause)))", "declare: :clause needs the word that the clause starts with")]
    [InlineData("(declare (shape x y))", "declare: the shape lets a call have 2 arguments, but (x) takes 1 argument")]
    [InlineData("(declare (shape x (:example (m))))", "declare: the example does not fit the shape: x is missing from m")]
    [InlineData("(declare (shape x (:example (n 1))))", "declare: the example is not a call of m")]
    public void A_declaration_that_is_wrong_is_refused(string declaration, string message) =>
        Assert.StartsWith(message, Fails($"(defmacro m [x] {declaration} x)").Message);

    [Fact]
    public void A_declaration_after_other_code_is_refused() =>
        Assert.StartsWith("declare: declare comes before the rest of the body",
            Fails("(defmacro m [x] (list x) (declare (shape x)) x)").Message);

    [Fact]
    public void A_macro_required_through_an_alias_is_named_as_it_is_written()
    {
        using var folder = new ScriptFolder();
        folder.Write("loops.lsp", "(module loops (export for-range))\n" + ForRange);
        folder.Write("main.lsp", "(require \"loops.lsp\" :as l)\n(l/for-range [i 2] i)");
        var (code, _, errors) = folder.Run("main.lsp");
        Assert.NotEqual(0, code);
        Assert.Contains("(l/for-range [name from to] [body...])", errors);
    }

    [Theory]
    [InlineData("(branch 1)", "branch: the then clause is missing from branch")]
    [InlineData("(branch 1 (then 2) (else 3))", null)]
    public void A_clause_before_the_markers_has_to_be_written(string call, string? wrong)
    {
        const string branch =
            "(defmacro branch [x & clauses] (declare (shape x (:clause then v) &optional (:clause else v))) x) ";
        if (wrong is null) Assert.Equal("1", Run(branch + call));
        else Assert.StartsWith(wrong, Fails(branch + call).Detail);
    }

    [Fact]
    public void The_examples_of_the_library_fit_their_shapes()
    {
        var checked_ = 0;
        foreach (var (name, shape) in MacroShapes.Declared(Core.Definitions))
        {
            if (shape is null) continue;
            var example = Assert.IsType<List>(Assert.Single(Parser.ParseAll(Assert.IsType<string>(shape.Example))));
            Assert.Equal(name, Assert.IsType<Symbol>(example.First).Name);
            MacroShape.Check(shape, example, new Environment());
            checked_++;
        }

        Assert.Equal(10, checked_);
    }

    [Theory]
    [InlineData("[[a b c]]", "((:name a) b)", false)]
    [InlineData("[[a b] c]", "((:name a) b d) c", false)]
    [InlineData("[[a [b c]]]", "((:name a) (b c d))", false)]
    [InlineData("[[a & more]]", "((:name a) &optional b)", true)]
    [InlineData("[[a b]]", "((:name a) &optional b)", false)]
    [InlineData("[[a [b c]] d]", "((:name a) ((:name b) c)) d", true)]
    [InlineData("[x]", "((:name a) b)", true)]
    public void A_group_takes_what_the_pattern_in_its_place_takes(string parameters, string shape, bool agrees)
    {
        var declaration = $"(defmacro m {parameters} (declare (shape {shape})) nil) 1";
        if (agrees) Assert.Equal("1", Run(declaration));
        else Assert.StartsWith("declare: the shape lets", Fails(declaration).Detail);
    }
}

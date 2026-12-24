using Lispish;

namespace Lispish.Tests;

/// <summary>Data frames: construction, column types, the frame as a sequence of row maps, and taking it apart.</summary>
public class FrameTests
{
    private const string Require = "(require lispish.frames :as f)\n";
    private const string People = "(define people (f/columns :name #(\"ann\" \"bob\") :age #(41 nil)))\n";

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + People + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    [Theory]
    [InlineData("people", "#<frame 2 rows :name :age>")]
    [InlineData("(f/columns)", "#<frame 0 rows>")]
    [InlineData("(f/columns :a '(1))", "#<frame 1 row :a>")]
    [InlineData("(f/column-names people)", "#(:name :age)")]
    [InlineData("(f/column-names (f/columns \"a\" #(1) :b #(2)))", "#(:a :b)")]
    [InlineData("(f/shape people)", "#(2 2)")]
    [InlineData("(f/column people :age)", "#(41 nil)")]
    [InlineData("(f/column people \"name\")", "#(\"ann\" \"bob\")")]
    [InlineData("(f/cell people 1 :name)", "\"bob\"")]
    [InlineData("(f/cell people 2 :name)", "nil")]
    [InlineData("(f/cell people -1 :name)", "nil")]
    [InlineData("(get (f/row people 0) :age)", "41")]
    [InlineData("(f/row people 2)", "nil")]
    [InlineData("(f/column (f/columns :a (range 0 3)) :a)", "#(0 1 2)")]
    [InlineData("(f/frame? people)", "true")]
    [InlineData("(f/frame? #(1))", "false")]
    public void ColumnsAndTakingApart(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("#(1 2 nil)", ":int")]
    [InlineData("#(1.5 nil)", ":double")]
    [InlineData("#(1 2.5)", ":double")]
    [InlineData("#(1.5M 2)", ":decimal")]
    [InlineData("#(1.5M 2.0)", ":any")]
    [InlineData("#(\"a\" nil)", ":string")]
    [InlineData("#(true false)", ":bool")]
    [InlineData("(list (new System.DateOnly 2026 1 2))", ":date")]
    [InlineData("(list (new System.DateTime 2026 1 2))", ":date")]
    [InlineData("#(1 \"a\")", ":any")]
    [InlineData("#(nil nil)", ":any")]
    [InlineData("#(:a :b)", ":any")]
    [InlineData("(list 99999999999999999999)", ":any")]
    public void AColumnIsTypedByItsValues(string values, string type) =>
        Assert.Equal(type, Eval($"(f/cell (f/schema (f/columns :x {values})) 0 :type)"));

    [Theory]
    [InlineData("(f/column (f/columns :x #(1 2.5)) :x)", "#(1.0 2.5)")]
    [InlineData("(f/column (f/columns :x #(1.5M 2)) :x)", "#(1.5M 2M)")]
    [InlineData("(.DayNumber (f/cell (f/columns :x (list (new System.DateOnly 1 1 3))) 0 :x))", "2")]
    public void ValuesAreReadBackAsTheColumnsType(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void TheSchemaIsAFrameOfNamesAndTypes()
    {
        Assert.Equal("#(:name :age)", Eval("(f/column (f/schema people) :column)"));
        Assert.Equal("#(:string :int)", Eval("(f/column (f/schema people) :type)"));
    }

    [Theory]
    [InlineData("(f/columns :a #(1) :b #(1 2))", "f/columns: column :b needs 1 value, one per row like :a, but it has 2")]
    [InlineData("(f/columns :a)", "f/columns takes a name and its values in pairs")]
    [InlineData("(f/columns 1 #(1))", "f/columns: a column name is a keyword or a string, but was given 1")]
    [InlineData("(f/columns :a #(1) \"a\" #(2))", "f/columns: two columns are named :a")]
    [InlineData("(f/columns :a 1)", "f/columns: the values of column :a are a sequence, but were given 1")]
    [InlineData("(f/rows #(:a :b) #(#(1 2) #(3)))", "f/rows: row 1 needs 2 values, one per column, but it has 1")]
    [InlineData("(f/rows #(:a) #(1))", "f/rows: row 0 is a sequence of values, but was given 1")]
    [InlineData("(f/from #(1 2))", "f/from: each item is a record, a map or a .NET object, but item 0 is 1")]
    [InlineData("(f/column people :height)", "f/column: there is no column :height; the columns are :name :age")]
    [InlineData("(f/cell people 0 :height)", "f/cell: there is no column :height; the columns are :name :age")]
    [InlineData("(f/column #(1) :a)", "f/column: expected a frame, but was given #(1)")]
    public void MistakesSaySo(string source, string expected) => Assert.Contains(expected, Fails(source));

    [Fact]
    public void RowsAreGivenByRow()
    {
        const string frame = "(f/rows #(:name :n) #(#(\"ann\" 1) (list \"bob\" 22)))";
        Assert.Equal("#(\"ann\" \"bob\")", Eval($"(f/column {frame} :name)"));
        Assert.Equal("#(1 22)", Eval($"(f/column {frame} :n)"));
        Assert.Equal("#<frame 0 rows :a>", Eval("(f/rows #(:a) #())"));
    }

    [Fact]
    public void FromRecordsKeepsTheOrderOfTheFields()
    {
        const string records = "(defrecord person (name age))\n(define p (f/from (list (person \"ann\" 41) (person \"bob\" 7))))\n";
        Assert.Equal("#(:name :age)", Eval(records + "(f/column-names p)"));
        Assert.Equal("#(41 7)", Eval(records + "(f/column p :age)"));
    }

    [Fact]
    public void FromMapsSortsTheKeysAndFillsWhatIsMissing()
    {
        const string frame = "(define p (f/from #({:b 1 \"c\" 2} {:a 3})))\n";
        Assert.Equal("#(:a :b :c)", Eval(frame + "(f/column-names p)"));
        Assert.Equal("#(nil 3)", Eval(frame + "(f/column p :a)"));
    }

    [Fact]
    public void FromDotNetObjectsReadsTheirPublicProperties()
    {
        using var evaluator = new Evaluator();
        var result = evaluator.EvalAll(Require + """
            (define p (f/from (list (new System.Version 1 2))))
            (vector (f/column-names p) (f/cell p 0 :Minor))
            """);
        Assert.StartsWith("#(#(:Major :Minor", result.ToSyntax());
        Assert.EndsWith(" 2)", result.ToSyntax());
    }

    [Fact]
    public void FromTakesALinqResultAndTuples()
    {
        Assert.Equal("#(:Item1 :Item2)", Eval("(f/column-names (f/from (list (System.ValueTuple:Create 1 \"a\"))))"));
        Assert.Equal("#(2)", Eval("(f/column (f/from (.Where (list (new System.Version 1 2)) (=> v true))) :Minor)"));
    }

    [Fact]
    public void FromAFrameOrNothing()
    {
        Assert.Equal("true", Eval("(= people (f/from people))"));
        Assert.Equal("#<frame 0 rows>", Eval("(f/from '())"));
    }

    [Theory]
    [InlineData("(count people)", "2")]
    [InlineData("(empty? people)", "false")]
    [InlineData("(empty? (f/columns :a #()))", "true")]
    [InlineData("(get (first people) :name)", "\"ann\"")]
    [InlineData("(count (rest people))", "1")]
    [InlineData("(get (nth 1 people) :name)", "\"bob\"")]
    [InlineData("(map (lambda (r) (get r :name)) people)", "(\"ann\" \"bob\")")]
    [InlineData("(map (lambda (r) (get r :age)) (filter (lambda (r) (get r :age)) people))", "(41)")]
    [InlineData("(reduce (lambda (n r) (inc n)) 0 people)", "2")]
    [InlineData("(= people (list {:name \"ann\" :age 41} {:name \"bob\" :age nil}))", "true")]
    public void AFrameIsASequenceOfRowMaps(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(immutable? people)", "true")]
    [InlineData("(immutable? (rest people))", "true")]
    [InlineData("(immutable? (f/columns :d (list (new System.DateOnly 2026 1 2))))", "true")]
    [InlineData("(immutable? (f/columns :a (list (new System.Text.StringBuilder))))", "false")]
    public void AFrameOfValuesCanBeShared(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void SpawnAcceptsAFrame()
    {
        using var evaluator = new Evaluator { SharingCheck = SharingCheck.Strict };
        evaluator.EvalAll(Require + People + "(spawn (lambda (df) (count df)) people)");
    }

    [Fact]
    public void AMethodCanBeWrittenForFrames() =>
        Assert.Equal("2", Eval("(defgeneric height (x))\n(defmethod height ((x frame)) (count x))\n(height people)"));

    [Fact]
    public void TheExportsAreCompletedUnderTheAlias()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Require);
        Assert.Contains("columns", new Completer(evaluator).Complete("(f/colu", 7).Items);
    }

    [Fact]
    public void EveryExportHasASignatureAndADocstring()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Require);
        foreach (var name in evaluator.ExportsOfAlias("f"))
            Assert.False(string.IsNullOrWhiteSpace(evaluator.DocOf("f/" + name)), name);
    }
}

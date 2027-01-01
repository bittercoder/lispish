using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What reads code without running it understands def, defn, fn and binding vectors.</summary>
[LooseByDefault]
public sealed class NewSyntaxCheckTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("(def total 1) (+ total 1)")]
    [InlineData("(defn f [a] (+ (g a) 1)) (defn g \"doc\" [a] a) (f 1)")]
    [InlineData("(defn f [a &optional (b a) &key (c b)] (list a b c)) (f 1 2 3)")]
    [InlineData("(defn f [] (def y 1) (defn g [] (+ y (h))) (defn h [] 1) (g)) (f)")]
    [InlineData("(defn-async f [ms] (await (delay-async ms))) (.Result (f 1))")]
    [InlineData("(map (fn [a] a) (list 1))")]
    [InlineData("(def f (fn-async [a] a)) (.Result (f 1))")]
    [InlineData("(let [a 1 b a] (+ a b))")]
    [InlineData("(using [r (new System.IO.StringReader \"a\")] (.ReadLine r))")]
    [InlineData("(doseq [x [1]] (println x)) (dotimes [i 1] (println i))")]
    [InlineData("(if-let [x 1] x 0) (when-let [y 1] y)")]
    [InlineData("((fn [a b] (+ a b)) 1 2)")]
    [InlineData("(defmacro m [[name value] & body] `(let [~name ~value] ~@body)) (m [z 1] z)")]
    [InlineData("(defrecord p [x y]) (defexception Bad [(Code int)]) (:x (p 1 2)) (new Bad \"m\" 1)")]
    [InlineData("(defgeneric area [shape]) (defmethod area [(shape int)] shape) (area 1)")]
    [InlineData("(defprotocol Show (show [x])) (extend int Show (show [value] value)) (show 1)")]
    [InlineData("(defclass C (field F int) (constructor [this (n int)] (set! (.F this) n)) (method M [this (a int)] int a) (static S [(b int)] int b)) (C:S 1) (new C 1)")]
    [InlineData("(definterface I (M [this (a int)] int)) (reify (:implements I (M [this a] a)))")]
    [InlineData("(def c (chan 1)) (>! c 1) (select ((<! c) [v from] (list v from)))")]
    [InlineData("(defserver s (init [a] a) (call :get state (reply state state))) (spawn s 1)")]
    [InlineData("(match (list 1 2) [a b] (+ a b))")]
    public void NothingIsReported(string source)
    {
        _folder.Write("app.lsp", source);
        var (output, errors) = (new StringWriter(), new StringWriter());

        Lispish.Check.Run(Path.Combine(_folder.Path, "app.lsp"), output, errors);

        Assert.Equal("", _folder.Said(errors));
    }

    [Theory]
    [InlineData("(defn f [«a»] (+ «a» 1))")]
    [InlineData("(fn [«a»] «a»)")]
    [InlineData("(let [«a» 1] «a»)")]
    [InlineData("(defn «f» [] 1) («f»)")]
    [InlineData("(def «x» 1) (+ «x» 1)")]
    [InlineData("(defn g [] («f») (defn «f» [] 1))")]
    [InlineData("(doseq [«x» [1]] «x»)")]
    [InlineData("(defmacro m [[«n»] & body] «n»)")]
    public void EveryUseOfANameIsFound(string marked)
    {
        var source = marked.Replace("«", "").Replace("»", "");
        var expected = new List<int>();
        for (int i = 0, markers = 0; i < marked.Length; i++)
        {
            if (marked[i] == '«') expected.Add(i - markers);
            if (marked[i] is '«' or '»') markers++;
        }

        var resolution = SymbolResolver.TryCreate(source)!.Resolve(expected[0])!;

        Assert.Equal(expected, resolution.Occurrences.Select(o => o.Range.Start).Order());
    }
}

using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public class BindingTests
{
    [Theory]
    [InlineData("(let (x 1 y (f 2)) y)", "(let [x 1 y (f 2)] y)")]
    [InlineData("(let () 1)", "(let [] 1)")]
    [InlineData("(when-let (x (f)) x)", "(when-let [x (f)] x)")]
    [InlineData("(if-let (x (f)) x 0)", "(if-let [x (f)] x 0)")]
    [InlineData("(doseq (x xs) x)", "(doseq [x xs] x)")]
    [InlineData("(doseq-chan (x in) x)", "(doseq-chan [x in] x)")]
    [InlineData("(dotimes (i 10 i) i)", "(dotimes [i 10 i] i)")]
    [InlineData("(using (r (open)) r)", "(using [r (open)] r)")]
    [InlineData("(for-range (i 0 10) i)", "(for-range [i 0 10] i)")]
    [InlineData("(with-all (x 1) x)", "(with-all [x 1] x)")]
    public void RewritesBindings(string before, string after) => Assert.Equal(after, Rewriter.Rewrite(before).Text);

    [Theory]
    [InlineData("(defmacro m (a (b c) & d) a)", "(defmacro m [a [b c] & d] a)")]
    [InlineData("(defmacro m (a &optional (b 1)) a)", "(defmacro m [a &optional (b 1)] a)")]
    [InlineData("(defpattern p (a) a)", "(defpattern p [a] a)")]
    [InlineData("(defgeneric g (x))", "(defgeneric g [x])")]
    [InlineData("(defmethod g ((x list)) x)", "(defmethod g [(x list)] x)")]
    [InlineData("(defrecord r (a b))", "(defrecord r [a b])")]
    [InlineData("(defexception E (A))", "(defexception E [A])")]
    [InlineData("(defexception E :base System.Exception ((A string) B))", "(defexception E :base System.Exception [(A string) B])")]
    [InlineData("(defprotocol P (f (x) \"doc\") (g (x y)))", "(defprotocol P (f [x] \"doc\") (g [x y]))")]
    [InlineData("(extend r P (f (x) x))", "(extend r P (f [x] x))")]
    [InlineData("(defclass C (method M (this (x Int32)) Int32 x) (static S () void nil) (constructor (this (n string)) (:base n) n))",
        "(defclass C (method M [this (x Int32)] Int32 x) (static S [] void nil) (constructor [this (n string)] (:base n) n))")]
    [InlineData("(defclass C (:extends B (:args (f 1)) (M (this) 1)) (:implements I (N (this a) a)) (field F int))",
        "(defclass C (:extends B (:args (f 1)) (M [this] 1)) (:implements I (N [this a] a)) (field F int))")]
    [InlineData("(defclass C (property P int (get (this) 1) (set (this v) v)) (event E (add (this h) h) (remove (this h) h)))",
        "(defclass C (property P int (get [this] 1) (set [this v] v)) (event E (add [this h] h) (remove [this h] h)))")]
    [InlineData("(definterface I (M (this (x int)) int) (property P int get))", "(definterface I (M [this (x int)] int) (property P int get))")]
    [InlineData("(reify (:implements I (M (this) 1)))", "(reify (:implements I (M [this] 1)))")]
    [InlineData("(defunion u (:members (M (this) 1)) A B)", "(defunion u (:members (M [this] 1)) A B)")]
    [InlineData("(defunion shape (circle r))", "(defunion shape (circle r))")]
    [InlineData("(defserver s (init (a) a) (call (list :x y) n (reply y n)))", "(defserver s (init [a] a) (call (list :x y) n (reply y n)))")]
    [InlineData("(defendpoints E (get \"/a\" ((id int)) string id))", "(defendpoints E (get \"/a\" [(id int)] string id))")]
    [InlineData("(select ((<! in) (v c) v) (:default (let (a 1) a)))", "(select ((<! in) [v c] v) (:default (let [a 1] a)))")]
    [InlineData("(match x (let y) (let (a 1) a) :else 2)", "(match x (let y) (let [a 1] a) :else 2)")]
    [InlineData("(match x n :when (let (a 1) a) n)", "(match x n :when (let [a 1] a) n)")]
    [InlineData("(receive (list :a x) x (after 10 (let (a 1) a)))", "(receive (list :a x) x (after 10 (let [a 1] a)))")]
    [InlineData("(case x (let y) (let (a 1) a) (let (b 2) b))", "(case x (let y) (let [a 1] a) (let [b 2] b))")]
    [InlineData("(cond (a) (let (b 1) b))", "(cond (a) (let [b 1] b))")]
    [InlineData("(declare (shape (:name x) (:example (let (a 1) a))))", "(declare (shape (:name x) (:example (let [a 1] a))))")]
    public void RewritesEveryFormThatBindsNames(string before, string after) =>
        Assert.Equal(after, Rewriter.Rewrite(before).Text);
}

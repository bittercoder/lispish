; The definitions every program starts with. They are evaluated, in order, when an Evaluator is created, so a
; definition can use only the built-ins and what is above it.
;
; New capabilities belong here when they can be written in Lispish, with macros and .NET interop. C# is for what
; cannot be.

(defmacro when (test & body)
  "Evaluates the body if test is true, and gives nil if not."
  `(if ,test (do ,@body)))

(defmacro unless (test & body)
  "Evaluates the body if test is false, and gives nil if not."
  `(if ,test nil (do ,@body)))

; (-> x (f a) g) is (g (f x a)): each step takes what came before as its first argument.
(defmacro -> (x & steps)
  "Threads x through the steps, each taking what came before as its first argument: (-> x (f a) g) is (g (f x a))."
  (if (empty? steps)
      x
      (let (step (first steps))
        `(-> ,(if (list? step) `(,(first step) ,x ,@(rest step)) (list step x))
             ,@(rest steps)))))

; Like ->, but as the last argument.
(defmacro ->> (x & steps)
  "Like ->, but each step takes what came before as its last argument."
  (if (empty? steps)
      x
      (let (step (first steps))
        `(->> ,(if (list? step) `(,@step ,x) (list step x))
              ,@(rest steps)))))

; (=> x body...) is (lambda (x) body...), and (=> (a b) body...) is (lambda (a b) body...).
(defmacro => (parameters & body)
  "Short for lambda: (=> x body...) is (lambda (x) body...), and (=> (a b) body...) is (lambda (a b) body...)."
  `(lambda ,(if (list? parameters) parameters (list parameters)) ,@body))

; Does each step to x, as -> would, and gives back x. Useful for setting up a .NET object.
(defmacro doto (x & steps)
  "Does each step to x, as -> would, and gives back x. Useful for setting up a .NET object."
  (let (target (gensym "doto"))
    `(let (,target ,x)
       ,@(map (lambda (step)
                (if (list? step) `(,(first step) ,target ,@(rest step)) (list step target)))
              steps)
       ,target)))

; A loop is a function that calls itself. await cannot be used in a function written inside an async one, so where the
; body awaits, the loop is an async function instead. An await of a call in tail position carries on with its body, so
; that uses neither stack nor a chain of tasks. awaits? looks at the body with its macros expanded.

; (dotimes (i n) body...) evaluates the body with i counting up from 0 to n - 1. (dotimes (i n result) body...) then
; gives the result form, as Common Lisp does.
(defmacro dotimes ((i n & result) & body)
  "Evaluates the body with i counting up from 0 to n - 1. With a result form, gives that at the end."
  (let (async? (awaits? `(let (,i nil) ,@body))
        limit# (gensym "limit")
        finish (if (empty? result) nil `((let (,i ,limit#) ,@result))))
    `(let (,limit# ,n)
       ,(if async?
            `(let (loop# (async-lambda (,i)
                           (when (< ,i ,limit#)
                             ,@body
                             (await (loop# (+ ,i 1))))))
               (await (loop# 0)))
            `(let (loop# (lambda (,i)
                           (when (< ,i ,limit#)
                             ,@body
                             (loop# (+ ,i 1)))))
               (loop# 0)))
       ,@finish)))

; (while test body...) evaluates the body again and again for as long as the test is true, and gives nil. The loop
; is a call in tail position, so it can run any number of times. Change what the test reads with set!.
(defmacro while (test & body)
  "Evaluates the body again and again for as long as the test is true, and gives nil. Change what the test reads with set!."
  (if (awaits? `(do ,test ,@body))
      `(let (loop# (async-lambda ()
                     (when ,test
                       ,@body
                       (await (loop#)))))
         (await (loop#))
         nil)
      `(let (loop# (lambda ()
                     (when ,test
                       ,@body
                       (loop#))))
         (loop#)
         nil)))

; (define-async (name parameter...) body...) defines a function that can await, and gives a task when called.
(defmacro define-async ((name & parameters) & body)
  "Defines a function that can await, and gives a task when called."
  `(define ,name (async-lambda ,parameters ,@body)))

; (delay-async ms) waits ms milliseconds without blocking the thread. It awaits, so it is used in an async function.
(defmacro delay-async (ms)
  "Waits ms milliseconds without blocking the thread. It awaits, so it is used in an async function."
  `(await (System.Threading.Tasks.Task:Delay ,ms)))

; ---- errors

; (check-arg parameter test expected option...) raises an error that blames the argument the caller wrote for the
; parameter, unless the test is true. The options are those of raise-error.
(defmacro check-arg (parameter test expected & options)
  "Raises an error that blames the argument the caller wrote for the parameter, unless the test is true. The options are those of raise-error."
  `(unless ,test (raise-error nil :blame ,parameter :expected ,expected ,@options)))

; ---- functions

(define (not x)
  "True if x is false or nil, and otherwise false."
  (if x false true))

(define (identity x)
  "Gives x."
  x)

; nil? is true only of nil, and not of the empty list. The Common Lisp null, which is true of both, is in the common-lisp module.
(define (nil? x)
  "True only of nil."
  (equals x nil))

; A function that gives x whatever it is called with.
(define (constantly x)
  "Makes a function that gives x whatever it is called with."
  (lambda (& ignored) x))

; The opposite of a predicate.
(define (complement f)
  "Makes a function that gives the opposite of what f gives."
  (lambda (& args) (not (apply f args))))

; ((comp f g) x) is (f (g x)).
(define (comp & fs)
  "Makes a function from functions: ((comp f g) x) is (f (g x))."
  (cond (empty? fs) identity
        (empty? (rest fs)) (first fs)
        :else (let (f (first fs)
                    g (apply comp (rest fs)))
                (lambda (& args) (f (apply g args))))))

; f with its first arguments already given.
(define (partial f & given)
  "Makes f with its first arguments already given."
  (lambda (& args) (apply f `(,@given ,@args))))

; ---- numbers

; Whether a value is a number of any kind, or a whole one.
(defgeneric number? (x))
(defmethod number? (x) false)
(defmethod number? ((x byte)) true)
(defmethod number? ((x int)) true)
(defmethod number? ((x bigint)) true)
(defmethod number? ((x decimal)) true)
(defmethod number? ((x ratio)) true)
(defmethod number? ((x float)) true)
(defmethod number? ((x double)) true)

(defgeneric integer? (x))
(defmethod integer? (x) false)
(defmethod integer? ((x byte)) true)
(defmethod integer? ((x int)) true)
(defmethod integer? ((x bigint)) true)

(define (inc x)
  "x plus 1."
  (+ x 1))
(define (dec x)
  "x minus 1."
  (- x 1))
(define (zero? x)
  "True if x is 0."
  (= x 0))
(define (pos? x)
  "True if x is greater than 0."
  (> x 0))
(define (neg? x)
  "True if x is less than 0."
  (< x 0))
(define (abs x)
  "The size of x without its sign."
  (if (neg? x) (- x) x))

; Division that drops the fraction, towards zero.
(define (quot a b)
  "Division that drops the fraction, towards zero."
  (if (and (integer? a) (integer? b))
      (System.Numerics.BigInteger:Divide a b)
      (System.Math:Truncate (double (/ a b)))))

; The remainder after quot, so it has the sign of a. Use mod for the sign of b.
(define (rem a b)
  "The remainder after quot, so it has the sign of a. Use mod for the sign of b."
  (- a (* b (quot a b))))

(define (mod a b)
  "The remainder of a divided by b, with the sign of b. Use rem for the sign of a."
  (let (r (rem a b))
    (if (and (not (zero? r)) (not (= (neg? r) (neg? b)))) (+ r b) r)))

(define (even? x)
  "True if x divides by 2 with nothing left over."
  (zero? (rem x 2)))
(define (odd? x)
  "True if x does not divide by 2 evenly."
  (not (even? x)))

; ---- sequences

(define (second coll)
  "The second item of coll."
  (first (rest coll)))

; A .NET collection is enumerated again by every call to empty?, first and rest, which loses or repeats the items of
; one that can only be read once. What walks a collection with those calls reads it through this, which enumerates it
; once and remembers what it gave.
(defgeneric cached-seq (coll))
(defmethod cached-seq (coll) coll)
(defmethod cached-seq ((coll enumerable)) (drop 0 coll))

(define (last coll)
  "The last item of coll, or nil if there are none."
  (let (items (cached-seq coll))
    (cond (empty? items) nil
          (empty? (rest items)) (first items)
          :else (last (rest items)))))

; The first true value that pred gives, or nil if there is none.
(define (some pred coll)
  "The first true value that pred gives for an item of coll, or nil if there is none."
  (let (items (cached-seq coll))
    (if (empty? items)
        nil
        (or (pred (first items)) (some pred (rest items))))))

(define (every? pred coll)
  "True if pred is true of every item of coll, as it is of none."
  (let (items (cached-seq coll))
    (cond (empty? items) true
          (pred (first items)) (every? pred (rest items))
          :else false)))

; (reduce f items) or (reduce f initial items) folds the items into one value: f is given the total so far and the next
; item. Without an initial value the first item is the start, and no items at all give nil.
(define (reduce f x & more)
  "Folds the items into one value: f is given the total so far and the next item. Without an initial value the first item is the start, and no items give nil."
  (let (loop (lambda (total items)
               (if (empty? items) total (loop (f total (first items)) (rest items)))))
    (if (empty? more)
        (let (items (cached-seq x))
          (if (empty? items) nil (loop (first items) (rest items))))
        (loop x (cached-seq (first more))))))

; (range), (range end), (range start end) or (range start end step): numbers counting up, or down for a negative
; step, stopping before end. With no end it never stops, so take what is needed.
(define (range & bounds)
  "Numbers counting up, or down for a negative step, stopping before end: (range), (range end), (range start end) or (range start end step). With no end it never stops, so take what is needed."
  (let (count (.Count bounds)
        start (if (< count 2) 0 (first bounds))
        end (cond (= count 0) nil
                  (= count 1) (first bounds)
                  :else (second bounds))
        step (if (< count 3) 1 (first (rest (rest bounds))))
        walk (lambda (n)
               (lazy-seq
                (when (or (equals end nil) (if (neg? step) (> n end) (< n end)))
                  (cons n (walk (+ n step)))))))
    (walk start)))

; The items of each collection in turn. It is lazy, so the collections after the first are not read until they are
; reached.
(define (concat & colls)
  "The items of each collection in turn. It is lazy, so the collections after the first are not read until they are reached."
  (lazy-seq
   (if (empty? colls)
       nil
       (let (items (cached-seq (first colls)))
         (if (empty? items)
             (apply concat (rest colls))
             (cons (first items) (apply concat (cons (rest items) (rest colls)))))))))

; The traditional name.
(define append concat)

; How many items: nil has none, and a string has its characters.
(defgeneric count (x))
(defmethod count (x) (System.Linq.Enumerable:Count x))
(defmethod count ((x nil)) 0)
(defmethod count ((x string)) (.Length x))
(defmethod count ((x list)) (.Count x))
(defmethod count ((x lazy-seq))
  (let (loop (lambda (items n) (if (empty? items) n (loop (rest items) (+ n 1)))))
    (loop x 0)))
(defmethod count ((x enumerable)) (.Count x))

; Whether flatten goes into a value: only lists and lazy sequences, not strings or .NET collections.
(defgeneric nested? (x))
(defmethod nested? (x) false)
(defmethod nested? ((x list)) true)
(defmethod nested? ((x lazy-seq)) true)

; The items of the lists inside lists, at any depth, in order.
(define (flatten coll)
  "The items of the lists inside lists, at any depth, in order. Strings and .NET collections are not looked into."
  (lazy-seq
   (let (items (cached-seq coll))
     (if (empty? items)
         nil
         (let (x (first items))
           (if (nested? x)
               (concat (flatten x) (flatten (rest items)))
               (cons x (flatten (rest items)))))))))

; Numbers go by value, and anything else by its own IComparable ordering, as strings do.
(define (ordered? a b)
  "True if a comes before b: numbers go by value, and anything else by its own IComparable ordering."
  (if (and (number? a) (number? b)) (< a b) (< (.CompareTo a b) 0)))

; (sort items) puts them in order, smallest first. (sort before? items) uses before?, which says whether its first
; argument comes before its second, as > does for largest first. Equal items stay in their original order.
(define (sort x & more)
  "Puts the items in order, smallest first. With before?, which says whether its first argument comes before its second, uses that instead. Equal items stay in their original order."
  (let (before? (if (empty? more) ordered? x)
        items (if (empty? more) x (first more))
        merge (lambda (a b done)
                (cond (empty? a) (concat (reverse done) b)
                      (empty? b) (concat (reverse done) a)
                      (before? (first b) (first a)) (merge a (rest b) (cons (first b) done))
                      :else (merge (rest a) b (cons (first a) done))))
        split (lambda (xs)
                (if (<= (count xs) 1)
                    xs
                    (let (half (/ (count xs) 2)
                          middle (int half))
                      (merge (split (take middle xs)) (split (drop middle xs)) (list))))))
    (apply list (split (apply list (cached-seq items))))))

; The smallest or largest of one or more numbers.
(define (min x & more)
  "The smallest of one or more numbers."
  (reduce (lambda (a b) (if (< b a) b a)) x more))
(define (max x & more)
  "The largest of one or more numbers."
  (reduce (lambda (a b) (if (> b a) b a)) x more))

; ---- logic

(define (not= & args)
  "True unless all the arguments are equal, as = would say."
  (not (apply = args)))

; Whether exactly one of the two is true.
(define (xor a b)
  "True if exactly one of the two is true."
  (if a (not b) (if b true false)))

; ---- the traditional names for combinations of first and rest, read from the right: cadr is the first of the rest.
(define (caar x)
  "The traditional name for (first (first x))."
  (first (first x)))
(define (cadr x)
  "The traditional name for (first (rest x))."
  (first (rest x)))
(define (cdar x)
  "The traditional name for (rest (first x))."
  (rest (first x)))
(define (cddr x)
  "The traditional name for (rest (rest x))."
  (rest (rest x)))
(define (caaar x)
  "The traditional name for (first (first (first x)))."
  (first (caar x)))
(define (caadr x)
  "The traditional name for (first (first (rest x)))."
  (first (cadr x)))
(define (cadar x)
  "The traditional name for (first (rest (first x)))."
  (first (cdar x)))
(define (caddr x)
  "The traditional name for (first (rest (rest x)))."
  (first (cddr x)))
(define (cdaar x)
  "The traditional name for (rest (first (first x)))."
  (rest (caar x)))
(define (cdadr x)
  "The traditional name for (rest (first (rest x)))."
  (rest (cadr x)))
(define (cddar x)
  "The traditional name for (rest (rest (first x)))."
  (rest (cdar x)))
(define (cdddr x)
  "The traditional name for (rest (rest (rest x)))."
  (rest (cddr x)))
(define (cadddr x)
  "The traditional name for (first (rest (rest (rest x))))."
  (first (cdddr x)))
(define (cddddr x)
  "The traditional name for (rest (rest (rest (rest x))))."
  (rest (cdddr x)))

; ---- dictionaries and sets

; These work on the .NET collections that dict and hash-set make, and on others like them. nil counts as empty.

; Some dictionaries, such as ExpandoObject, have their members only through the interface, so they are read through it.
; The cast has to be written where the member is used, as it does not last through a function's result.

; Whether a dictionary has the key, or a set the item. nil is never a key.
(define (has? coll x)
  "True if a dictionary has the key, or a set the item. nil is never a key."
  (cond (equals coll nil) false
        (or (hash-map? coll) (set? coll)) (%map-has? coll x)
        (as System.Collections.Generic.IDictionary<string,object> coll)
        (and (not (equals x nil)) (.ContainsKey (as System.Collections.Generic.IDictionary<string,object> coll) x))
        (.GetMethod (.GetType coll) "ContainsKey") (and (not (equals x nil)) (.ContainsKey coll x))
        ; A set, or a dictionary such as OrderedDictionary.
        :else (check-on-error coll (as System.Collections.IEnumerable coll) "a dictionary or set"
                              (.Contains coll x))))

; The value for a key, or else the default, which is nil if none is given.
(define (get dictionary key & default)
  "The value for a key in a dictionary, or else the default, which is nil if none is given."
  (cond (hash-map? dictionary) (%map-get dictionary key (if (empty? default) nil (first default)))
        (check-on-error dictionary (as System.Collections.IEnumerable dictionary) "a dictionary"
                        (has? dictionary key))
        (if (as System.Collections.Generic.IDictionary<string,object> dictionary)
            (.Item (as System.Collections.Generic.IDictionary<string,object> dictionary) key)
            (.Item dictionary key))
        (empty? default) nil
        :else (first default)))

; Adds the key or replaces its value, and gives back the value.
(define (put! dictionary key value)
  "Adds the key to a dictionary or replaces its value, and gives back the value."
  (if (as System.Collections.Generic.IDictionary<string,object> dictionary)
      (set! (.Item (as System.Collections.Generic.IDictionary<string,object> dictionary) key) value)
      (check-on-error dictionary (as System.Collections.IEnumerable dictionary) "a dictionary"
                      (set! (.Item dictionary key) value)))
  value)

; ---- binding

; (if-let (name value) then else) binds name for then, if value is true.
(defmacro if-let ((name value) then & else)
  "Binds name to the value, and evaluates then with it if the value is true, and otherwise else."
  `(let (value# ,value)
     (if value#
         (let (,name value#) ,then)
         ,@else)))

(defmacro when-let ((name value) & body)
  "Binds name to the value, and evaluates the body with it if the value is true, and otherwise gives nil."
  `(if-let (,name ,value) (do ,@body)))

; (case x value result... default) compares x with each value, which is not evaluated. A list of values matches any
; of them. With no match and no default it throws NoMatchingClause.
(defexception NoMatchingClause :base System.ArgumentException (Value))

(defmacro case (x & clauses)
  "Compares x with each value, which is not evaluated, and gives the result of the one that matches. A list of values matches any of them. A last form with no value is the default. With no match and no default it throws NoMatchingClause."
  (let (value (gensym "case")
        test (lambda (constant)
               (if (list? constant)
                   `(or ,@(map (lambda (item) `(equals ,value ',item)) constant))
                   `(equals ,value ',constant)))
        build (lambda (remaining)
                (cond (empty? remaining)
                      `(throw (new NoMatchingClause
                                   (System.String:Concat "case: no clause matches " (pr-str ,value))
                                   ,value))
                      (empty? (rest remaining)) (first remaining)
                      :else `(if ,(test (first remaining))
                                 ,(second remaining)
                                 ,(build (rest (rest remaining)))))))
    `(let (,value ,x) ,(build clauses))))

; (doseq (x coll) body...) evaluates the body for each item of coll in turn.
(defmacro doseq ((x coll) & body)
  "Evaluates the body for each item of coll in turn, with x bound to it."
  (if (awaits? `(let (,x nil) ,@body))
      `(let (loop# (async-lambda (items#)
                     (unless (empty? items#)
                       (let (,x (first items#)) ,@body)
                       (await (loop# (rest items#))))))
         (await (loop# (cached-seq ,coll))))
      `(let (loop# (lambda (items#)
                     (unless (empty? items#)
                       (let (,x (first items#)) ,@body)
                       (loop# (rest items#)))))
         (loop# (cached-seq ,coll)))))

(define (reverse coll)
  "A list of the items of coll in the opposite order."
  (let (loop (lambda (items done)
               (if (empty? items) done (loop (rest items) (cons (first items) done)))))
    (loop (cached-seq coll) (list))))

; ---- strings

; How str shows a value. Add a method to say how one of your own types is shown:
; (defmethod to-str ((p point)) ...)
(defgeneric to-str (x))
(defmethod to-str (x) (System.String:Concat "" x))
(defmethod to-str ((x nil)) "")
(defmethod to-str ((x boolean)) (if x "true" "false"))
(defmethod to-str ((x list)) (pr-str x))
(defmethod to-str ((x lazy-seq)) (pr-str x))
; numbers are written the same way wherever the program runs
(defmethod to-str ((x float)) (.ToString x System.Globalization.CultureInfo:InvariantCulture))
(defmethod to-str ((x double)) (.ToString x System.Globalization.CultureInfo:InvariantCulture))
(defmethod to-str ((x decimal)) (.ToString x System.Globalization.CultureInfo:InvariantCulture))

; The values as text, one after another. nil adds nothing.
(define (str & xs)
  "The values as text, one after another. nil adds nothing."
  (System.String:Join "" (map to-str xs)))

; (join coll) or (join separator coll).
(define (join x & more)
  "The items of coll as text: (join coll), or (join separator coll) with the separator between each."
  (if (empty? more)
      (System.String:Join "" (map to-str x))
      (System.String:Join (to-str x) (map to-str (first more)))))

; print and println write their arguments with a space between each, and nil as nil.
(define (%spaced xs) (join " " (map (lambda (x) (if (equals x nil) "nil" x)) xs)))
(define (print & xs)
  "Writes the arguments to the console with a space between each, and nil as nil."
  (System.Console:Write (%spaced xs)))
;; (doc name) prints the signature of what name is bound to, and what it does if that was written.
(defmacro doc (name)
  "Prints the signature of a name, and what it does if that was written."
  (list 'println (list 'doc-string (list 'quote name))))

(define (println & xs)
  "Writes the arguments to the console with a space between each, and nil as nil, then a new line."
  (System.Console:WriteLine (%spaced xs)))

; Padding to a width. The character to pad with is a space unless one is given.
(define (pad-left width x & fill)
  "x as text, padded on the left to the width. The character to pad with is a space unless one is given."
  (.PadLeft (str x) width (if (empty? fill) #\space (first fill))))

(define (pad-right width x & fill)
  "x as text, padded on the right to the width. The character to pad with is a space unless one is given."
  (.PadRight (str x) width (if (empty? fill) #\space (first fill))))

; Where the space cannot be even, the extra is on the right.
(define (center width x & fill)
  "x as text, padded on both sides to the width. Where the space cannot be even, the extra is on the right."
  (let (text (str x)
        length (.Length text)
        left (System.Convert:ToInt32 (System.Math:Floor (double (/ (+ width length) 2)))))
    (pad-right width (apply pad-left left text fill) (if (empty? fill) #\space (first fill)))))

; ---- cj-format, with Clojure's % directives

(define (%format-fail & parts) (throw (new System.FormatException (apply str parts))))

; x shown with a .NET format string, the same way wherever the program runs
(defgeneric net-format (spec x))
(defmethod net-format (spec x)
  (System.String:Format System.Globalization.CultureInfo:InvariantCulture (str "{0:" spec "}") x))
(defmethod net-format (spec (x ratio)) (net-format spec (double x)))

(define (%needs-integer name x)
  (if (integer? x) x (%format-fail "cj-format: " name " needs an integer, got " (pr-str x))))

(define (%needs-number name x)
  (if (number? x) x (%format-fail "cj-format: " name " needs a number, got " (pr-str x))))

; What a directive makes of its argument, before it is padded.
(define (%format-value conversion commas precision x)
  (case conversion
    "s" (let (text (if (equals x nil) "nil" (str x)))
          (if precision (.Substring text 0 (System.Math:Min (.Length text) precision)) text))
    "S" (.ToUpperInvariant (%format-value "s" commas precision x))
    "c" (str x)
    "d" (net-format (if commas "N0" "D") (%needs-integer "%d" x))
    ("x" "X") (net-format conversion (%needs-integer (str "%" conversion) x))
    "o" (System.Convert:ToString (%needs-integer "%o" x) 8)
    "b" (if x "true" "false")
    "f" (net-format (str (if commas "N" "F") (or precision 6)) (%needs-number "%f" x))
    "e" (net-format (str "0." (.PadLeft "" (or precision 6) #\0) "e+00") (%needs-number "%e" x))
    (%format-fail "cj-format: unknown directive %" conversion)))

; A number padded with zeros keeps its sign in front of them.
(define (zero-pad width text)
  "The text padded with zeros on the left to the width, which keep its sign in front of them."
  (if (or (.StartsWith text "-") (.StartsWith text "+"))
      (str (.Substring text 0 1) (pad-left (- width 1) (.Substring text 1) #\0))
      (pad-left width text #\0)))

; One directive, such as "%-8.2f". Returns what it writes and the arguments it has left.
(define (%format-directive directive args control)
  (let (match (System.Text.RegularExpressions.Regex:Match directive "^%([-+0,]*)(\\d*)(?:\\.(\\d+))?([A-Za-z%])$")
        group (lambda (n) (.Value (first (drop n (.Groups match))))))
    (cond (not (.Success match)) (%format-fail "cj-format: incomplete directive in " (pr-str control))
          (equals (group 4) "%") (list "%" args)
          (equals (group 4) "n") (list "\n" args)
          (empty? args) (%format-fail "cj-format: not enough arguments for " (pr-str control))
          :else
          (let (flag? (lambda (flag) (.Contains (group 1) flag))
                width (if (equals (group 2) "") 0 (System.Int32:Parse (group 2)))
                precision (if (equals (group 3) "") nil (System.Int32:Parse (group 3)))
                value (%format-value (group 4) (flag? ",") precision (first args))
                signed (if (and (flag? "+") (not (.StartsWith value "-"))) (str "+" value) value))
            (list (cond (flag? "-") (pad-right width signed)
                        (flag? "0") (zero-pad width signed)
                        :else (pad-left width signed))
                  (rest args))))))

; Splitting on the directives leaves them at the odd places, between the text to keep.
(define (%format-pieces pieces args out control)
  (let (text (first pieces))
    (when (.Contains text "%") (%format-fail "cj-format: incomplete directive in " (pr-str control)))
    (.Append out text)
    (if (empty? (rest pieces))
        (.ToString out)
        (let (done (%format-directive (second pieces) args control))
          (.Append out (first done))
          (%format-pieces (rest (rest pieces)) (second done) out control)))))

; (cj-format "%s is %d" name age)
(define (cj-format control & args)
  "Formats the arguments with Clojure-style % directives, such as (cj-format \"%s is %d\" name age)."
  (%format-pieces (drop 0 (System.Text.RegularExpressions.Regex:Split control "(%[-+0,]*\\d*(?:\\.\\d+)?[A-Za-z%])"))
                  args
                  (new System.Text.StringBuilder)
                  control))

(define (printf control & args)
  "Writes what cj-format would give to the console."
  (System.Console:Write (apply cj-format control args)))

; ---- format, which is .NET's String.Format

;   (format "{0} owes {1:N2}" name total)
;   (format culture "{0} owes {1:N2}" name total)
; The culture is the invariant one, as for the other ways of formatting, unless one comes first.

(define (%format-provider? x) (not (equals (as System.IFormatProvider x) nil)))

(define (%format-with culture control args)
  ; .NET takes a single null to be no arguments at all, so nil is given as the empty text it would show as
  (apply System.String:Format culture control (map (lambda (x) (if (equals x nil) "" x)) args)))

; A destination of nil or true in place of the control string, as in (format nil "~a" x), is cl-format: the text, or
; written to the console with nil given back.
(define (format control & args)
  "Formats with .NET String.Format, as (format \"{0} owes {1:N2}\" name total), in the invariant culture unless a culture comes first. A destination of nil or true in place of the control string is cl-format: the text, or written to the console."
  (if (or (equals control nil) (equals control true))
      (if control
          (do (apply cl-format control args) nil)
          (apply cl-format control args))
      (if (%format-provider? control)
          (%format-with control (first args) (rest args))
          (%format-with System.Globalization.CultureInfo:InvariantCulture control args))))

; ---- $: format with expressions in the braces, as C#'s $"..." has

;   ($ "{name} has {(+ n 1)} new")
;   ($ (name "sam") (total 1234.5) "{name} owes {total,10:N2}")
;   ($ :culture culture "{total:N2}")
; The bindings are made in order, as by let. The template has to be written out, as the expressions in it are read
; when the code is expanded. A name followed by a colon is a name and a format, so write (do Math:PI) for a member.

(defgeneric string? (x))
(defmethod string? (x) false)
(defmethod string? ((x string)) true)

(defgeneric symbol? (x))
(defmethod symbol? (x) false)
(defmethod symbol? ((x symbol)) true)

(define (%format-in culture control & args)
  (unless (%format-provider? culture) (%format-fail "$: :culture needs a culture, got " (pr-str culture)))
  (%format-with culture control args))

; What comes before the template: (bindings culture), where culture is a list of one expression or of none.
(define (%interpolation-options options bindings culture)
  (if (empty? options)
      (list bindings culture)
      (let (option (first options))
        (cond (and (equals option :culture) (not (empty? (rest options))))
              (%interpolation-options (rest (rest options)) bindings (list (second options)))
              (and (list? option) (equals (.Count (drop 0 option)) 2) (symbol? (first option)))
              (%interpolation-options (rest options) `(,@bindings ,@option) culture)
              :else (%format-fail "$: expected (name value) or :culture, got " (pr-str option))))))

(defmacro $ (& parts)
  "Formats a string template with expressions in its braces, as C# $\"...\" does: ($ \"{name} has {(+ n 1)} new\"). Bindings and :culture may come before the template."
  (when (empty? parts) (%format-fail "$ needs a template"))
  (let (backwards (reverse parts)
        template (first backwards))
    (unless (string? template) (%format-fail "$: the template must be a string, got " (pr-str template)))
    (let (options (%interpolation-options (reverse (rest backwards)) (list) (list))
          read (%read-interpolation template)
          call (if (empty? (second options))
                   `(format ,@read)
                   `(%format-in ,@(second options) ,@read)))
      (if (empty? (first options)) call `(let ,(first options) ,call)))))

; ---- cl-format, with Common Lisp's ~ directives

; A control string is split into text and directives. A directive is read as (parameters colon? at? character), and
; one that encloses others, such as ~{ ... ~}, as (opening clauses closing) once they have been matched up.
(define (%cl-directive token)
  (let (match (System.Text.RegularExpressions.Regex:Match
               token "^~((?:'.|[-+]?\\d+|,)*)([:@]*)([\\s\\S])$")
        group (lambda (n) (.Value (first (drop n (.Groups match))))))
    (unless (.Success match) (%format-fail "cl-format: incomplete directive " token))
    (list (drop 0 (System.Text.RegularExpressions.Regex:Split (group 1) ",(?<!',)"))
          (.Contains (group 2) ":")
          (.Contains (group 2) "@")
          (.ToLowerInvariant (group 3)))))

(define (%cl-tokens pieces text?)
  (if (empty? pieces)
      (list)
      (let (piece (first pieces)
            others (%cl-tokens (rest pieces) (not text?)))
        (cond (not text?) (cons (%cl-directive piece) others)
              (.Contains piece "~") (%format-fail "cl-format: incomplete directive in " (pr-str piece))
              (equals piece "") others
              :else (cons piece others)))))

(define (%cl-closer opener) (case opener "{" "}" "[" "]" "(" ")" nil))

(define (%cl-character token) (if (list? token) (nth 3 token) nil))

(define (nth n coll)
  "The item of coll at index n, counting from 0."
  (first (drop n coll)))

; Reads nodes until the closing directive, or ~; when inside another. Returns (nodes closing-token tokens-left).
; The nodes are gathered backwards.
(define (%cl-read tokens closing done)
  (cond (empty? tokens)
        (if closing
            (%format-fail "cl-format: ~" (case closing "}" "{" "]" "[" ")" "(") " has no ~" closing)
            (list (reverse done) nil tokens))
        :else
        (let (token (first tokens)
              character (%cl-character token))
          (cond (and closing (or (equals character closing) (equals character ";")))
                (list (reverse done) token (rest tokens))
                (case character ("}" "]" ")" ";") true false)
                (%format-fail "cl-format: unexpected ~" character)
                (%cl-closer character)
                (let (block (%cl-read-clauses (rest tokens) (%cl-closer character) (list)))
                  (%cl-read (second block) closing (cons (list token (first block)) done)))
                :else (%cl-read (rest tokens) closing (cons token done))))))

; The clauses of a block, each with whether its ~; said it is the default: ((clauses) tokens-left).
(define (%cl-read-clauses tokens closing clauses)
  (let (read (%cl-read tokens closing (list))
        end (second read)
        all (cons (first read) clauses))
    (if (equals (%cl-character end) ";")
        (%cl-read-clauses (nth 2 read) closing all)
        (list (reverse all) (nth 2 read)))))

(define (%cl-need args)
  (if (empty? args) (%format-fail "cl-format: not enough arguments") (first args)))

; The nth parameter as a number, or the character after a ', or the default.
(define (%cl-parameter parameters n default)
  (let (text (if (empty? (drop n parameters)) "" (nth n parameters)))
    (cond (equals text "") default
          (.StartsWith text "'") (first (.ToCharArray (.Substring text 1)))
          :else (System.Int32:Parse text))))

(define (%cl-integer value parameters colon? at? radix)
  (let (digits (cond (not (integer? value)) (str value)
                     (equals radix 10) (net-format (if colon? "N0" "D") value)
                     (equals radix 16) (net-format "x" value)
                     :else (System.Convert:ToString value radix))
        signed (if (and at? (integer? value) (>= value 0)) (str "+" digits) digits))
    (pad-left (%cl-parameter parameters 0 0) signed (%cl-parameter parameters 1 #\space))))

(define (%cl-fixed value parameters at?)
  (let (places (%cl-parameter parameters 1 nil)
        digits (if places
                   (net-format (str "F" places) (%needs-number "~f" value))
                   (str value))
        signed (if (and at? (not (.StartsWith digits "-"))) (str "+" digits) digits))
    (pad-left (%cl-parameter parameters 0 0) signed)))

(define (title-case text)
  "The text with the first letter of each word in capitals and the rest lower case, in the invariant culture."
  (.ToTitleCase (.TextInfo System.Globalization.CultureInfo:InvariantCulture) (.ToLowerInvariant text)))

; Writes one directive and returns the arguments left. previous is the argument last taken, for ~:p.
(define (%cl-simple node args previous out)
  (let (parameters (first node)
        colon? (second node)
        at? (nth 2 node)
        character (nth 3 node)
        take (lambda (text) (.Append out text) (list (rest args) (first args)))
        keep (lambda (text) (.Append out text) (list args previous)))
    (case character
      ("a" "s") (let (value (%cl-need args)
                      text (cond (equals character "s") (pr-str value)
                                 (equals value nil) "nil"
                                 :else (str value))
                      width (%cl-parameter parameters 0 0))
                  (take (if at? (pad-left width text) (pad-right width text))))
      "d" (take (%cl-integer (%cl-need args) parameters colon? at? 10))
      "x" (take (%cl-integer (%cl-need args) parameters colon? at? 16))
      "o" (take (%cl-integer (%cl-need args) parameters colon? at? 8))
      "b" (take (%cl-integer (%cl-need args) parameters colon? at? 2))
      "f" (take (%cl-fixed (%cl-need args) parameters at?))
      "$" (take (net-format "F2" (%needs-number "~$" (%cl-need args))))
      "%" (keep "\n")
      "~" (keep "~")
      "p" (let (count (if colon? previous (%cl-need args))
                suffix (if (equals count 1) (if at? "y" "") (if at? "ies" "s")))
            (.Append out suffix)
            (if colon? (list args previous) (list (rest args) (first args))))
      (%format-fail "cl-format: unknown directive ~" character))))

; The text of ~{ ... ~}: the clause over and over, taking from items. ~^ stops when there is nothing left.
(define (%cl-repeat nodes items each? out)
  (unless (empty? items)
    (if each?
        (do (%cl-run nodes (cached-seq (first items)) nil out)
          (%cl-repeat nodes (rest items) each? out))
        (let (state (%cl-run nodes items nil out))
          (unless (nth 2 state)
            (%cl-repeat nodes (first state) each? out))))))

(define (%cl-block node args previous out)
  (let (opening (first node)
        clauses (second node)
        colon? (second opening)
        at? (nth 2 opening)
        run (lambda (nodes remaining) (%cl-run nodes remaining previous out)))
    (case (nth 3 opening)
      "{" (if at?
              (do (%cl-repeat (first clauses) args colon? out) (list (list) previous))
              (do (%cl-repeat (first clauses) (cached-seq (%cl-need args)) colon? out)
                (list (rest args) previous)))
      "(" (let (inner (new System.Text.StringBuilder)
                state (%cl-run (first clauses) args previous inner)
                text (.ToString inner))
            (.Append out (cond (and colon? at?) (.ToUpperInvariant text)
                               colon? (title-case text)
                               at? (let (lower (.ToLowerInvariant text))
                                     (if (equals lower "")
                                         lower
                                         (str (.ToUpperInvariant (.Substring lower 0 1)) (.Substring lower 1))))
                               :else (.ToLowerInvariant text)))
            state)
      "[" (cond
           colon? (run (if (%cl-need args) (second clauses) (first clauses)) (rest args))
           at? (if (%cl-need args) (run (first clauses) args) (list (rest args) previous))
           :else (let (index (%needs-integer "~[" (%cl-need args))
                       ; the last clause is the default if the one before it ended with ~:;
                       chosen (if (and (>= index 0) (not (empty? (drop index clauses))))
                                  (nth index clauses)
                                  nil))
                   (run (or chosen (%cl-default clauses)) (rest args)))))))

(define (%cl-default clauses) (if (empty? (rest (rest clauses))) (list) (last clauses)))

; Returns (arguments-left previous-argument stopped?).
(define (%cl-run nodes args previous out)
  (if (empty? nodes)
      (list args previous false)
      (let (node (first nodes))
        (cond (not (list? node)) (do (.Append out node) (%cl-run (rest nodes) args previous out))
              (equals (%cl-character node) "^")
              (if (empty? args)
                  (list args previous true)
                  (%cl-run (rest nodes) args previous out))
              :else (let (state (if (list? (second node))
                                    (%cl-block node args previous out)
                                    (%cl-simple node args previous out)))
                      (%cl-run (rest nodes) (first state) (second state) out))))))

; (cl-format nil "~{~a~^, ~}" items) gives the text; with true as the destination it is written to the console.
(define (cl-format destination control & args)
  "Formats the arguments with Common Lisp ~ directives: with nil as the destination it gives the text, and with true it is written to the console."
  (unless (or (equals destination nil) (equals destination true))
    (%format-fail "cl-format: the destination must be nil or true"))
  (let (pieces (drop 0 (System.Text.RegularExpressions.Regex:Split
                        control "(~(?:'.|[-+]?\\d+|,)*[:@]*[\\s\\S])"))
        out (new System.Text.StringBuilder))
    (%cl-run (first (%cl-read (%cl-tokens pieces true) nil (list))) args nil out)
    (if destination
        (System.Console:Write (.ToString out))
        (.ToString out))))

; ---- fstr: a string built from forms

; (fstr part...) puts its parts together as str does. A list that starts with a keyword is a directive:
;   (:fmt "N2" x)             x with a .NET format string
;   (:pr x)                   x as it would be written
;   (:left 8 part...)         the parts padded to a width; also :right and :center
;   (:when test part...)      the parts, if test is true
;   (:if test then else)      one part or the other
;   (:each (x coll) part...)  the parts for each item; (x coll :sep ", ") puts something between
;   (:lines part...)          the parts, each on its own line
; Anything else is an expression, and its value is shown.

(defgeneric keyword? (x))
(defmethod keyword? (x) false)
(defmethod keyword? ((x keyword)) true)

(define (%fstr-parts parts) (map %fstr-part parts))

(define (%fstr-part part)
  (if (and (list? part) (not (empty? part)) (keyword? (first part)))
      (let (arguments (rest part))
        (case (first part)
          :fmt `(net-format ,(first arguments) ,(second arguments))
          :pr `(pr-str ,(first arguments))
          :left `(pad-right ,(first arguments) (str ,@(%fstr-parts (rest arguments))))
          :right `(pad-left ,(first arguments) (str ,@(%fstr-parts (rest arguments))))
          :center `(center ,(first arguments) (str ,@(%fstr-parts (rest arguments))))
          :if `(if ,(first arguments)
                   ,(%fstr-part (second arguments))
                   ,(%fstr-part (nth 2 arguments)))
          :each (%fstr-each (first arguments) (rest arguments))
          :when `(if ,(first arguments) (str ,@(%fstr-parts (rest arguments))) "")
          :lines `(join "\n" (list ,@(%fstr-parts arguments)))
          (%format-fail "fstr: unknown directive " (first part))))
      part))

(define (%fstr-each binding parts)
  (let (name (first binding)
        coll (second binding)
        options (rest (rest binding))
        separator (if (empty? options) "" (second options)))
    `(join ,separator (map (lambda (,name) (str ,@(%fstr-parts parts))) (cached-seq ,coll)))))

(defmacro fstr (& parts)
  "Makes a string like str, with directives, which are lists that start with a keyword, such as (:fmt \"N2\" x) and (:each (x coll :sep \", \") part...)."
  `(str ,@(%fstr-parts parts)))

; ---- unions

; A union is a type that is exactly one of its cases, each a record. These say what each union and case is, so that match
; can check that every case is dealt with, and read the fields of each. They are filled in as defunion is expanded, so
; that what follows it in the same file already knows. A case is known by its name alone, so no two unions share one.
(define union-cases (mutable-dict))   ; the name of a union -> its cases, each a list of the case's name and fields
(define case-unions (mutable-dict))   ; the name of a case -> a list of its union's name and the case's fields

; Forgets the cases of an earlier union of the name, which a new one of that name replaces.
(define (%union-forget name)
  (doseq (c (get union-cases (str name)))
    (.Remove case-unions (first c)))
  (.Remove union-cases (str name)))

(define (%union-fail who message) (raise-error (str who ": " message)))

; "a", "a and b", "a, b and c"
(define (%union-names names)
  (if (< (count names) 2)
      (join names)
      (str (join ", " (take (- (count names) 1) names)) " and " (last names))))

; The first name that comes again after it, or nil.
(define (%union-first-duplicate names)
  (cond (empty? names) nil
        (some (lambda (m) (equals m (first names))) (rest names)) (first names)
        :else (%union-first-duplicate (rest names))))

; The names of each case, and of its fields, are checked as defunion reads them.
(define (%union-check-case c seen)
  (unless (and (list? c) (not (empty? c)) (symbol? (first c)))
    (%union-fail "defunion" (str "expected (case field...), got " (pr-str c))))
  (let (fields (rest c))
    (doseq (f fields)
      (unless (symbol? f)
        (%union-fail "defunion" (str "field names must be symbols, got " (pr-str f)))))
    (when-let (twice (%union-first-duplicate (map str fields)))
      (%union-fail "defunion" (str "duplicate field: " twice)))
    (when (some (lambda (s) (equals s (str (first c)))) seen)
      (%union-fail "defunion" (str "duplicate case: " (str (first c)))))))

(define (%union-check-cases name cases seen)
  (unless (empty? cases)
    (let (c (first cases))
      (%union-check-case c seen)
      (let (owner (get case-unions (str (first c))))
        (when (and owner (not (equals (first owner) (str name))))
          (%union-fail "defunion" (str (first c) " is already a case of " (first owner)))))
      (%union-check-cases name (rest cases) (cons (str (first c)) seen)))))

; (defunion name (case field...)...) defines a record for each case, as (defrecord case (field...)) would, and name? to
; test for a value of any of them. match takes such a value apart.
(defmacro defunion (name & written)
  "Defines a record for each case, as defrecord would, and name? to test for a value of any of them. match takes such a value apart."
  (unless (symbol? name)
    (%union-fail "defunion" (str "expected a symbol to name the union, got " (pr-str name))))
  (let (struct? (equals (first written) :struct)
        rest-written (if struct? (rest written) written)
        members? (lambda (c) (and (list? c) (not (empty? c)) (equals (first c) :members)))
        members (filter members? rest-written)
        cases (filter (lambda (c) (not (members? c))) rest-written))
    (when (empty? cases)
      (%union-fail "defunion" (str name " needs at least one case")))
    (when (some keyword? cases)
      (%union-fail "defunion" ":struct is written first, straight after the name"))
    (when (> (count members) 1)
      (%union-fail "defunion" "write the members of the union once, in one (:members ...)"))
    (cond (every? symbol? cases)
          ; The old cases' names can be types again, such as long, so they stop being records, but only when this is run.
          (let (old (map first (get union-cases (str name))))
            (%union-forget name)
            `(do ,@(map (lambda (c) `(forget-record ,c)) old)
               (defunion-types ,name ,@(if struct? '(:struct) '()) ,@cases ,@members)))
          (or struct? (not (empty? members)))
          (%union-fail "defunion" "only a union of .NET types takes :struct or :members")
          (some symbol? cases)
          (%union-fail "defunion"
                       (str "cannot mix cases with fields and .NET types: write (" (first (filter symbol? cases))
                            ") for a case with no fields"))
          :else (%union-define-records name cases))))

(define (%union-define-records name cases)
  (%union-check-cases name cases '())
  (%union-forget name)
  (put! union-cases (str name) (map (lambda (c) (map str c)) cases))
  (doseq (c cases)
    (put! case-unions (str (first c)) (cons (str name) (map str (rest c)))))
  (let (x (gensym "x"))
    `(do ,@(map (lambda (c) `(defrecord ,(first c) ,(rest c))) cases)
       (define (,(symbol (str name "?")) ,x)
         (or ,@(map (lambda (c) `(,(symbol (str (first c) "?")) ,x)) cases)))
       ',name)))

; (match x pattern result... :else result) evaluates the result of the clause whose pattern fits x.
;
; A pattern can be a case of a union that defunion made of records, with a name for each of its fields, such as (rect w h).
; Where :else is not written, each case of the union has to be, and what is missing is an error before the code runs.
;
; Or it can be a type, written (Type name), which fits a value of that type and names it. The value of a .NET union, such as
; one that C# 15's union makes, is what it holds, and a nil pattern fits one that holds nothing. A union's case types all
; have to be covered, by the types or by one that they derive from or implement, where :else is not written. Any other value
; is matched by its own type, as typecase does in Common Lisp.
;
; _ binds nothing. A value that fits no clause throws NoMatchingClause.

;  Patterns that are written as another pattern. (defpattern name (parameter...) body...) says how a pattern that starts with name
; is rewritten: the body is evaluated with the parts of the pattern, and gives the pattern it stands for, which can use other
; patterns written this way. The patterns that it ends up as are the ones that the compiler knows, which are or, and, not,
; ? (a test of the value), app (a pattern of what a function gives), == (equal to a value), dict and the records and types.
(define pattern-expanders (mutable-dict))

(define (%pattern-check-name name)
  (when (some (lambda (h) (equals h name)) (append match-core-heads (list "list" "quote")))
    (%union-fail "defpattern" (str name " is a pattern that match has"))))

(defmacro defpattern (name params & body)
  "Defines a pattern for match: the body is given the parts of the pattern, and gives the pattern that it stands for."
  `(do (%pattern-check-name ,(str name))
     (put! pattern-expanders ,(str name) (lambda ,params ,@body))
     ',name))

; A list pattern (a b & rest) as the constructors that it is made of, a head and a tail, or the empty list.
(define (%match-list-pattern items)
  (cond (empty? items) '(%empty)
        (and (symbol? (first items)) (equals (str (first items)) "&"))
        (if (= (count items) 2)
            (%match-expand (second items))
            (%union-fail "match" "& takes the one pattern that follows it"))
        :else (list '%cons (%match-expand (first items)) (%match-list-pattern (rest items)))))

; Each second item of the pairs that follow a pattern's head, as a pattern.
(define (%match-expand-pairs items)
  (cond (empty? items) '()
        (empty? (rest items)) items
        :else (cons (first items) (cons (%match-expand (second items)) (%match-expand-pairs (rest (rest items)))))))

; The pattern as the ones that the compiler knows.
(define (%match-expand pattern)
  (let (head (%match-head pattern))
    (cond (not head) pattern
          (get pattern-expanders head)
          (%match-expand (apply (get pattern-expanders head) (rest pattern)))
          (equals head "list") (%match-list-pattern (rest pattern))
          (equals head "quote") (list '== pattern)
          (equals head "?")
          (cond (< (count pattern) 2) (%union-fail "match" "? takes a test")
                (= (count pattern) 2) pattern
                :else (cons 'and (cons (list '? (second pattern)) (apply list (map %match-expand (drop 2 pattern))))))
          (equals head "==") (if (= (count pattern) 2) pattern (%union-fail "match" "== takes one value"))
          (equals head "app")
          (if (= (count pattern) 3)
              (list (first pattern) (second pattern) (%match-expand (nth 2 pattern)))
              (%union-fail "match" "app takes a function and a pattern"))
          (equals head "dict")
          (if (even? (count (rest pattern)))
              (cons (first pattern) (%match-expand-pairs-of-dict (rest pattern)))
              (%union-fail "match" "dict takes a pattern for each key"))
          (%match-core? pattern) (cons (first pattern) (apply list (map %match-expand (rest pattern))))
          (%match-record? pattern) (cons (first pattern) (apply list (map %match-expand (rest pattern))))
          (> (count pattern) 1) (cons (first pattern) (cons (%match-expand (second pattern)) (%match-expand-pairs (apply list (drop 2 pattern)))))
          :else pattern)))

(define (%match-expand-pairs-of-dict items)
  (if (empty? items) '() (cons (first items) (cons (%match-expand (second items)) (%match-expand-pairs-of-dict (rest (rest items)))))))

; The clauses as (pattern result guards) lists, where guards is empty or holds the one expression that follows :when.
(define (%match-clauses clauses)
  (cond (empty? clauses) '()
        (empty? (rest clauses)) (%union-fail "match" (str (pr-str (first clauses)) " has no result"))
        (equals (second clauses) :when)
        (cond (equals (first clauses) :else) (%union-fail "match" ":else cannot have a :when")
              (< (count clauses) 4) (%union-fail "match" (str (pr-str (first clauses)) " has no result"))
              :else (cons (list (first clauses) (nth 3 clauses) (list (nth 2 clauses)))
                          (%match-clauses (drop 4 clauses))))
        :else (cons (list (first clauses) (second clauses) '()) (%match-clauses (rest (rest clauses))))))

(define (%match-else? clause) (equals (first clause) :else))

(define (%match-nil? clause) (equals (first clause) nil))

(define (%match-guarded? clause) (not (empty? (nth 2 clause))))

;  The name of the head of a pattern that is a list, as a string, or nil.
(define (%match-head pattern)
  (and (list? pattern) (not (empty? pattern)) (symbol? (first pattern)) (str (first pattern))))

; The patterns that the compiler knows, which every other pattern is rewritten to. A name cannot be given to a pattern
; of another kind, and defpattern cannot redefine them.
(define match-core-heads (list "or" "and" "not" "?" "app" "==" "dict" "%cons" "%empty"))

(define (%match-core? pattern) (and (%match-head pattern) (some (lambda (h) (equals h (%match-head pattern))) match-core-heads) true))

; Whether a pattern is a case that defunion recorded, which a type is not.
(define (%match-union-case? pattern)
  (and (%match-head pattern) (not (%match-core? pattern)) (get case-unions (%match-head pattern)) true))

; Whether a pattern names a record that defrecord made, other than as a case of a union.
(define (%match-plain-record? pattern)
  (and (%match-head pattern) (not (%match-core? pattern)) (not (%match-union-case? pattern))
       (record-fields (%match-head pattern)) true))

(define (%match-record? pattern) (or (%match-union-case? pattern) (%match-plain-record? pattern)))

; What is known of a record pattern: the name of its union, or nil, then its fields.
(define (%match-info pattern)
  (or (get case-unions (%match-head pattern)) (cons nil (record-fields (%match-head pattern)))))

; (or pattern...) fits what any of the patterns does.
(define (%match-or? pattern) (equals (%match-head pattern) "or"))

; A pattern that is not a name, a case, an or or a type is a constant, which fits what equals it.
(define (%match-constant? pattern) (not (or (symbol? pattern) (list? pattern))))

(define (%match-type? pattern)
  (and (list? pattern) (not (empty? pattern)) (not (%match-record? pattern)) (not (%match-core? pattern))))

; The patterns that an or stands for, or the one pattern if it is not an or.
(define (%match-alternatives pattern)
  (if (%match-or? pattern) (apply concat (map %match-alternatives (rest pattern))) (list pattern)))

; What defunion recorded of the case a pattern names: the name of its union, then its fields.
(define (%match-case pattern)
  (let (info (%match-info pattern))
    (unless (= (count (rest info)) (count (rest pattern)))
      (%union-fail "match" (str (first pattern) " has " (count (rest info)) " fields, but the pattern names "
                                (count (rest pattern)))))
    info))

; The names that a pattern binds, as strings. It checks the pattern as far as can be before the types are looked for.
(define (%match-names pattern)
  (cond (symbol? pattern) (if (equals (str pattern) "_") '() (list (str pattern)))
        (%match-constant? pattern) '()
        (%match-or? pattern)
        (let (alternatives (map %match-names (rest pattern)))
          (when (empty? alternatives) (%union-fail "match" "or needs a pattern to try"))
          (doseq (names (rest alternatives))
            (unless (equals (sort names) (sort (first alternatives)))
              (%union-fail "match" (str "the alternatives of " (pr-str pattern) " have to bind the same names"))))
          (first alternatives))
        (%match-core? pattern) (%match-core-names pattern)
        (%match-record? pattern)
        (do (%match-case pattern)
          (%match-distinct (apply concat (map %match-names (rest pattern)))))
        (and (%match-type? pattern) (>= (count pattern) 2) (even? (count pattern)) (symbol? (first pattern))
             (every? keyword? (%match-property-names pattern)))
        (%match-distinct (apply concat (map %match-names (%match-type-parts pattern))))
        :else (%union-fail "match" (str "a type pattern is (Type name), got " (pr-str pattern)))))

;  The names that a pattern bound by the compiler, rather than rewritten from another pattern, binds.
(define (%match-core-names pattern)
  (let (head (%match-head pattern))
    (cond (equals head "and") (%match-distinct (apply concat (map %match-names (rest pattern))))
          (equals head "not")
          (do (unless (empty? (%match-names (second pattern))) (%union-fail "match" "not cannot bind names"))
            '())
          (equals head "?") '()
          (equals head "==") '()
          (equals head "app") (%match-names (nth 2 pattern))
          (equals head "dict") (%match-distinct (apply concat (map %match-names (%match-dict-patterns pattern))))
          (equals head "%cons") (%match-distinct (apply concat (map %match-names (rest pattern))))
          (equals head "%empty") '()
          :else (%union-fail "match" (str "not a pattern: " (pr-str pattern))))))

;  (dict key pattern...): the key and pattern of each pair.
(define (%match-dict-pairs pattern)
  (let (pairs (lambda (items) (if (empty? items) '() (cons (list (first items) (second items)) (pairs (rest (rest items)))))))
    (pairs (rest pattern))))

(define (%match-dict-patterns pattern) (map second (%match-dict-pairs pattern)))

;  (Type pattern :Property pattern...): the patterns of what the type holds, then of each property.
(define (%match-type-parts pattern)
  (cons (second pattern) (%match-property-patterns pattern)))

(define (%match-property-names pattern)
  (map first (%match-property-pairs pattern)))

(define (%match-property-patterns pattern)
  (map second (%match-property-pairs pattern)))

(define (%match-property-pairs pattern)
  (let (pairs (lambda (items) (if (empty? items) '() (cons (list (first items) (second items)) (pairs (rest (rest items)))))))
    (pairs (rest (rest pattern)))))

(define (%match-distinct names)
  (when-let (twice (%union-first-duplicate names))
    (%union-fail "match" (str "duplicate field name: " twice)))
  names)

; Whether a pattern says nothing of what it fits beyond its top level: a case or a type with only names inside.
(define (%match-shallow? pattern)
  (cond (not (list? pattern)) true
        (%match-record? pattern) (every? symbol? (rest pattern))
        (%match-type? pattern) (and (= (count pattern) 2) (symbol? (second pattern)))
        :else false))

; The patterns of a clause that fit every value of the case or type that they name, which are the ones that count towards
; a match being exhaustive. A guarded clause does not, as in C#, and nor does one that looks inside a case.
(define (%match-covering clause)
  (if (or (%match-else? clause) (%match-guarded? clause))
      '()
      (filter %match-shallow? (%match-alternatives (first clause)))))

; Whether a clause fits anything at all that gets to it.
(define (%match-catch-all? clause)
  (or (%match-else? clause)
      (and (not (%match-guarded? clause)) (some symbol? (%match-alternatives (first clause))))))

;  Whether rows of patterns (each a list of n) cover every value: a name takes any, a case takes only itself, and the
; fields of a case are looked at as further columns. Types and constants cannot be counted, so only a name covers them.
(define (%match-rows rows)
  (apply concat
         (map (lambda (row)
                (if (and (not (empty? row)) (%match-or? (first row)))
                    (%match-rows (map (lambda (alt) (cons alt (rest row))) (rest (first row))))
                    (list row)))
              rows)))

; The constructor that a pattern stands for, as a list of its family, its name and its arguments, or nil if it is not one.
; The families that can be told to be covered are a union's cases, true and false, an empty or a non-empty sequence, and the
; one case that a record is.
(define (%match-ctor pattern)
  (cond (equals pattern true) (list "bool" "true" '())
        (equals pattern false) (list "bool" "false" '())
        (equals (%match-head pattern) "%empty") (list "list" "empty" '())
        (equals (%match-head pattern) "%cons") (list "list" "cons" (rest pattern))
        (%match-union-case? pattern) (list (first (%match-info pattern)) (%match-head pattern) (rest pattern))
        (%match-plain-record? pattern) (list (str "record " (%match-head pattern)) (%match-head pattern) (rest pattern))
        :else nil))

; The constructors of a family, each a list of its name and what it holds.
(define (%match-family family)
  (cond (equals family "bool") (list (list "true") (list "false"))
        (equals family "list") (list (list "empty") (list "cons" 'head 'tail))
        (.StartsWith family "record ")
        (list (cons (.Substring family 7) (record-fields (.Substring family 7))))
        :else (get union-cases family)))

(define (%match-exhaustive? rows n)
  (if (= n 0)
      (not (empty? rows))
      (let (rows (%match-rows rows)
            ctors (filter (lambda (c) c) (map (lambda (r) (%match-ctor (first r))) rows)))
        (if (empty? ctors)
            (%match-exhaustive? (map rest (filter (lambda (r) (symbol? (first r))) rows)) (- n 1))
            (every? (lambda (c) (%match-case-exhaustive? c rows n)) (%match-family (first (first ctors))))))))

; Whether the rows cover the case c, a list of its name and fields, in their first column.
(define (%match-case-exhaustive? c rows n)
  (%match-exhaustive?
   (apply concat
          (map (lambda (r)
                 (let (ctor (%match-ctor (first r)))
                   (cond (symbol? (first r)) (list (append (map (lambda (_) '_) (rest c)) (rest r)))
                         (and ctor (equals (second ctor) (first c))) (list (append (nth 2 ctor) (rest r)))
                         :else '())))
               (%match-rows rows)))
   (+ (count (rest c)) (- n 1))))

; How a missing constructor is written.
(define (%match-ctor-name family c)
  (cond (not (equals family "list")) (first c)
        (equals (first c) "empty") "(list)"
        :else "(list _ & _)"))

; The families that are not a union's, which only a match that tells the cases apart has to cover: true and false, and
; an empty and a non-empty sequence. One clause of them is only taking a value apart, and throws if it does not fit.
(define (%match-check-families alternatives rows catch-all?)
  (let (ctors (filter (lambda (c) c) (map %match-ctor alternatives)))
    (doseq (family (list "bool" "list"))
      (when (and (not catch-all?)
                 (>= (count (filter (lambda (c) (equals (first c) family)) ctors)) 2))
        (let (missing (map (lambda (c) (%match-ctor-name family c))
                           (filter (lambda (c) (not (%match-case-exhaustive? c rows 1))) (%match-family family))))
          (unless (empty? missing)
            (%union-fail "match" (str "not exhaustive, missing " (%union-names missing)))))))))

; The cases of a union that is made of records, checked against what defunion recorded.
(define (%match-check-records records covering rows catch-all?)
  (let (infos (map %match-case records)
        union (first (first infos)))
    (doseq (pair (map list records infos))
      (unless (equals (first (second pair)) union)
        (%union-fail "match" (str (first (first records)) " is a case of " union ", but "
                                  (first (first pair)) " is a case of " (first (second pair))))))
    (when-let (twice (%union-first-duplicate (map (lambda (p) (str (first p))) covering)))
      (%union-fail "match" (str twice " is matched twice")))
    (let (missing (map first (filter (lambda (c) (not (%match-case-exhaustive? c rows 1))) (get union-cases union))))
      (when (and (not catch-all?) (not (empty? missing)))
        (%union-fail "match" (str "not exhaustive, missing " (%union-names missing)))))))

; Checks the clauses, against the unions that defunion has made where their patterns are of those.
(define (%match-check clauses)
  (when (and (some %match-else? clauses) (not (%match-else? (last clauses))))
    (%union-fail "match" ":else must be the last clause"))
  (let (patterns (filter (lambda (p) (not (equals p :else))) (map first clauses)))
    (doseq (pattern patterns) (%match-names pattern))
    (let (alternatives (apply concat (map %match-alternatives patterns))
          covering (apply concat (map %match-covering clauses))
          catch-all? (some %match-catch-all? clauses))
      (let (records (filter %match-union-case? alternatives)
            types (filter %match-type? alternatives))
        (when (and (not (empty? records)) (or (not (empty? types)) (some (lambda (p) (equals p nil)) alternatives)))
          (%union-fail "match" (str (if (empty? types) "nil" (first (first types))) " is not a case of "
                                    (first (%match-info (first records))))))
        (when-let (twice (%union-first-duplicate (map (lambda (p) (str (first p))) (filter %match-type? covering))))
          (%union-fail "match" (str twice " is matched twice")))
        (unless (empty? records)
          (%match-check-records records (filter %match-union-case? covering) (%match-unguarded-rows clauses) catch-all?))
        (%match-check-families alternatives (%match-unguarded-rows clauses) catch-all?)))))

; The patterns of the clauses that fit by their pattern alone, as rows of one.
(define (%match-unguarded-rows clauses)
  (map (lambda (c) (list (first c))) (filter (lambda (c) (not (or (%match-else? c) (%match-guarded? c)))) clauses)))

; Code that evaluates to what the pattern's test says of the value v: the code of k, given the names bound so far as a list
; of (name value) pairs, if it fits, or the fail code if not. A value is only ever read into a variable of its own, and the
; names are bound at the end, so that a name cannot hide a function that a later test of the pattern calls.
(define (%match-test pattern v bound k fail)
  (cond (symbol? pattern) (k (if (equals (str pattern) "_") bound (cons (list pattern v) bound)))
        (equals pattern nil) `(if (nil? (union-value ,v)) ,(k bound) ,fail)
        (%match-constant? pattern) `(if (equals ,v ,pattern) ,(k bound) ,fail)
        (%match-core? pattern) (%match-test-core pattern v bound k fail)
        (%match-record? pattern)
        (let (info (%match-info pattern)
              parts (map (lambda (_) (gensym "part")) (rest pattern)))
          `(if (,(symbol (str (first pattern) "?")) ,v)
               (let (,@(apply concat (map (lambda (part field) (list part `(,(symbol (str (first pattern) "-" field)) ,v)))
                                          parts (rest info))))
                 ,(%match-test-all (rest pattern) parts bound k fail))
               ,fail))
        :else (let (held (gensym "held"))
                `(if (instance? (typeof ,(first pattern)) (union-value ,v))
                     (let (,held (as ,(first pattern) (union-value ,v)))
                       ,(%match-test-properties pattern held bound k fail))
                     ,fail))))

;  The patterns that the compiler knows. The others are rewritten to these before it sees them.
(define (%match-test-core pattern v bound k fail)
  (let (head (%match-head pattern))
    (cond (equals head "or") (%match-test-or pattern v bound k fail)
          (equals head "and")
          (%match-test-all (rest pattern) (map (lambda (_) v) (rest pattern)) bound k fail)
          (equals head "not")
          `(if ,(%match-test (second pattern) v '() (lambda (_) false) true) ,(k bound) ,fail)
          (equals head "?") `(if (,(second pattern) ,v) ,(k bound) ,fail)
          (equals head "==") `(if (equals ,v ,(second pattern)) ,(k bound) ,fail)
          (equals head "app")
          (let (applied (gensym "applied"))
            `(let (,applied (,(second pattern) ,v)) ,(%match-test (nth 2 pattern) applied bound k fail)))
          (equals head "dict")
          `(if (%match-dict? ,v) ,(%match-test-entries (%match-dict-pairs pattern) v bound k fail) ,fail)
          (equals head "%empty") `(if (and (%match-seq? ,v) (empty? ,v)) ,(k bound) ,fail)
          :else
          (let (item (gensym "item")
                more (gensym "more"))
            `(if (and (%match-seq? ,v) (not (empty? ,v)))
                 (let (,item (first ,v)
                       ,more (rest ,v))
                   ,(%match-test-all (rest pattern) (list item more) bound k fail))
                 ,fail)))))

; The value of each key of a dict pattern has to be there and fit the pattern that comes with the key.
(define (%match-test-entries pairs v bound k fail)
  (if (empty? pairs)
      (k bound)
      (let (key (first (first pairs))
            entry (gensym "entry"))
        `(if (has? ,v ,key)
             (let (,entry (get ,v ,key))
               ,(%match-test (second (first pairs)) entry bound
                             (lambda (b) (%match-test-entries (rest pairs) v b k fail))
                             fail))
             ,fail))))

; Whether a value is a sequence that a list pattern can take apart, which a string and a dictionary are not.
(define (%match-seq? v)
  (and (not (string? v)) (or (instance? (typeof Lispish.ISequence) v) (instance? (typeof System.Collections.IEnumerable) v))
       (not (instance? (typeof System.Collections.IDictionary) v))))

(define (%match-dict? v) (instance? (typeof System.Collections.IDictionary) v))

;  The type's own pattern is tested on what the value is as that type, then each property's on what it reads.
(define (%match-test-properties pattern held bound k fail)
  (let (props (%match-property-pairs pattern)
        parts (map (lambda (_) (gensym "prop")) props))
    `(let (,@(apply concat (map (lambda (part prop)
                                  (list part `(,(symbol (str "." (.Substring (str (first prop)) 1))) ,held)))
                                parts props)))
       ,(%match-test-all (cons (second pattern) (map second props)) (cons held parts) bound k fail))))

(define (%match-test-all patterns vs bound k fail)
  (if (empty? patterns)
      (k bound)
      (%match-test (first patterns) (first vs) bound
                   (lambda (b) (%match-test-all (rest patterns) (rest vs) b k fail))
                   fail)))

; The alternatives of an or each go to one function of the names that they bind, which holds the code that follows.
(define (%match-test-or pattern v bound k fail)
  (let (names (%match-names pattern)
        params (map (lambda (n) (gensym "alt")) names)
        done (gensym "done")
        attempt (lambda (alternatives)
                  (let (alternative (first alternatives)
                        rest-alternatives (rest alternatives)
                        pass (lambda (b)
                               `(,done ,@(map (lambda (n) (second (first (filter (lambda (pair) (equals (str (first pair)) n)) b))))
                                              names))))
                    (if (empty? rest-alternatives)
                        (%match-test alternative v '() pass fail)
                        (let (next (gensym "next"))
                          `(let (,next (lambda () ,(attempt rest-alternatives)))
                             ,(%match-test alternative v '() pass `(,next))))))))
    `(let (,done (lambda (,@params) ,(k (append (map (lambda (n p) (list (symbol n) p)) names params) bound))))
       ,(attempt (rest pattern)))))

; The code of a clause, which falls to the code of the clauses after it where its pattern or its guard does not fit.
; Where async? is true, something in the clauses awaits, so what is made of a function is an async function, which is
; awaited where it is called, as an await cannot be in a function that is not.
(define (%match-clause-code clause v after async?)
  (let (flat? (and (not (%match-guarded? clause)) (not (%match-or? (first clause))) (%match-shallow? (first clause)))
        fail (gensym "fail")
        function (if async? 'async-lambda 'lambda)
        call (lambda (code) (if async? `(await ,code) code))
        code (lambda (fail-code)
               (%match-test (first clause) v '()
                            (lambda (bound)
                              (let (result (call `((,function (,@(map first bound)) ,(second clause)) ,@(map second bound))))
                                (if (%match-guarded? clause)
                                    `(if ,(call `((,function (,@(map first bound)) ,(first (nth 2 clause))) ,@(map second bound)))
                                         ,result
                                         ,fail-code)
                                    result)))
                            fail-code)))
    (if flat?
        (code after)
        `(let (,fail (,function () ,after)) ,(code (call `(,fail)))))))

; Code that evaluates to the clauses' choice.
(define (%match-build value clauses async?)
  (if (empty? clauses)
      `(throw (new NoMatchingClause (str "match: no clause matches " (pr-str ,value)) ,value))
      (let (clause (first clauses))
        (if (%match-else? clause)
            (second clause)
            (%match-clause-code clause value (%match-build value (rest clauses) async?) async?)))))

; Code that checks that the types cover the cases of the union that is matched, if it is one.
(define (%match-covered value types)
  (let (missing (gensym "missing"))
    `(let (,missing (union-missing ,value (list ,@(map (lambda (p) `(typeof ,(first p))) types))))
       (unless (empty? ,missing)
         (%union-fail "match" (str "not exhaustive, missing " (%union-names ,missing)))))))

(defmacro match (x & clauses)
  "Looks at the shape of a value and gives the result of the first clause whose pattern fits it, naming its parts as it does. With no clause that fits, and no :else, it throws NoMatchingClause."
  (let (parsed (apply list (map (lambda (c) (cons (%match-expand (first c)) (rest c))) (%match-clauses clauses))))
    (%match-check parsed)
    (let (value (gensym "match")
          types (filter %match-type? (apply concat (map %match-covering parsed))))
      `(let (,value ,x)
         ,@(if (and (not (empty? types)) (not (some %match-catch-all? parsed))) (list (%match-covered value types)) '())
         ,(%match-build value parsed (awaits? `(do ,@(map second parsed) ,@(apply concat (map (lambda (c) (nth 2 c)) parsed)))))))))

; Patterns that are written as others.
(defpattern cons (head tail) `(%cons ,head ,tail))
(defpattern number (p) `(? number? ,p))
(defpattern integer (p) `(? integer? ,p))

; ---- processes

; The clauses of a receive as a match that says whether a message fits one: each result is true, and nothing else is false.
(define (%receive-accepting parsed)
  (concat (apply concat (map (lambda (clause)
                               (concat (list (first clause))
                                       (if (empty? (nth 2 clause)) '() (list :when (first (nth 2 clause))))
                                       (list `(async-lambda () ,(second clause)))))
                             parsed))
          (if (some %match-else? parsed) '() (list :else false))))

; (receive pattern result... [(after milliseconds body...)]) waits, in a process, for the first message that a pattern
; fits, and gives the value of its result. The patterns are those of match, and a guard may follow a pattern, as in
; match. A message that no pattern fits is left in the mailbox for a later receive, in the order it arrived. If there is
; an after, and no message that fits comes in that many milliseconds, it is the body of the after that is run. After 0
; takes a message if one is there, and does not wait if none is. It can be used where await can.
(defmacro receive (& clauses)
  "Waits, in a process, for the first message that a pattern fits, and gives the value of its result. A message that no pattern fits is left in the mailbox. An (after milliseconds body...) is run if none comes in time."
  (let (final (if (empty? clauses) nil (last clauses))
        timed? (and (list? final) (not (empty? final)) (symbol? (first final)) (equals (str (first final)) "after")
                    (odd? (count clauses)))
        arms (if timed? (take (- (count clauses) 1) clauses) clauses)
        milliseconds (if timed? (second final) nil)
        after-body (if timed? (rest (rest final)) '())
        message (gensym "message")
        each (gensym "each"))
    (when (some (lambda (clause) (and (not (empty? (nth 2 clause))) (awaits? (first (nth 2 clause)))))
                (%match-clauses arms))
      (%union-fail "receive" "a guard cannot await, as it is run for each message that comes in"))
    (when (and timed? (< (count final) 2)) (%union-fail "receive" "after expects (after milliseconds body...)"))
    (when (and (not timed?) (empty? arms)) (%union-fail "receive" "needs a pattern to wait for, or an after"))
    (if (empty? arms)
        `(do (await (receive-message (lambda (,each) false) ,milliseconds)) ,@after-body)
        (let (parsed (%match-clauses arms)
              accept `(lambda (,each) (match ,each ,@(%receive-accepting parsed)))
              ; What is accepted is the result of the clause that fits, as a function: the patterns and guards have been run
              ; once, for the message, and what is left is to run it.
              chosen `(await (,message)))
          `(let (,message (await (receive-message ,accept ,milliseconds)))
             ,(if timed?
                  `(if (receive-timeout? ,message) (do ,@after-body) ,chosen)
                  chosen))))))

; ---- servers

; What a clause of a server gives: (reply value state) answers a call, (noreply state) does not, and (stop-server reason
; state) ends the server, or (stop-server reason value state) answers a call first.
(define (reply value state)
  "What a call clause of a server gives to answer the call with the value, and go on with the state."
  (list :reply value state))
(define (noreply state)
  "What a server clause gives to go on with the state, without answering."
  (list :noreply state))
(define (stop-server reason value & more)
  "What a server clause gives to end the server with the reason: (stop-server reason state), or (stop-server reason value state) to answer a call first."
  (if (empty? more) (list :stop reason value) (list :stop-reply reason value (first more))))

; Runs the server: takes a message, has the handler answer it, and goes on with the state that gives. The terminate
; function is nil unless the server has one, and then it runs as the server ends, however it does.
(define-async (%server-handle handler terminate kind message state)
  (if (nil? terminate)
      (await (handler kind message state))
      (try (await (handler kind message state))
        (catch System.Exception e
          (await (terminate (list :error (.Message e)) state))
          (throw e)))))

(define-async (%server-end terminate reason state)
  (unless (nil? terminate) (await (terminate reason state)))
  (exit reason))

(define-async (%server-loop handler terminate state)
  (receive
    (list :call from ref request)
    (await (%server-answer handler terminate (await (%server-handle handler terminate :call request state)) from ref))
    (list :tell message)
    (await (%server-answer handler terminate (await (%server-handle handler terminate :tell message state)) nil nil))
    ; What ends a server that has a terminate is its parent ending, as it does not end by itself.
    (list :exit from reason) :when (and (not (nil? terminate)) (equals from (parent)))
    (await (%server-end terminate reason state))
    message
    (await (%server-answer handler terminate (await (%server-handle handler terminate :info message state)) nil nil))))

(define-async (%server-answer handler terminate result from ref)
  (let (tag (if (list? result) (first result) nil))
    (cond (equals tag :reply) (do (send from (list :reply ref (second result)))
                                (await (%server-loop handler terminate (nth 2 result))))
          (equals tag :noreply) (await (%server-loop handler terminate (second result)))
          (equals tag :stop) (await (%server-end terminate (second result) (nth 2 result)))
          (equals tag :stop-reply) (do (send from (list :reply ref (nth 2 result)))
                                     (await (%server-end terminate (second result) (nth 3 result))))
          :else (%union-fail "defserver"
                             (str "a clause must give (reply value state), (noreply state) or (stop-server reason state), not "
                                  (pr-str result))))))

; (defserver name (init (params) body...) (call pattern state body...) (tell pattern state body...) (info pattern state
; body...) (terminate reason state body...)) defines name as the function of a process, which is started with (spawn name
; argument...). The arguments are those of init, which gives the first state. A call is answered by (reply value state),
; a tell and any other message by (noreply state), and the state is passed on to the next. A call that no clause fits
; crashes the server, as does an error in one. The clauses are those of match, may await, and a message of no other kind
; is info. A terminate clause runs as the server ends, with the reason and the last state: when it stops itself, when
; its parent, the process that started it, ends, as a supervisor does to shut it down, and when a clause throws, which it
; does not stop. Such a server takes exit signals as messages, and those of processes other than its parent are info.
(defmacro defserver (name & clauses)
  "Defines name as the function of a process, which is started with (spawn name argument...). Its clauses are init, which gives the first state, and call, tell, info and terminate, whose patterns are those of match."
  (let (clauses-of (lambda (kind) (filter (lambda (clause) (equals (str (first clause)) kind)) clauses))
        init (first (clauses-of "init"))
        terminate (first (clauses-of "terminate"))
        handler (gensym "handler")
        kind (gensym "kind")
        message (gensym "message")
        state (gensym "state")
        args (gensym "args")
        arms (lambda (of)
               (apply concat (map (lambda (clause)
                                    (list (second clause)
                                          `(let (,(nth 2 clause) ,state) ,@(rest (rest (rest clause))))))
                                  (clauses-of of))))
        otherwise (lambda (of)
                    (if (equals of "info")
                        `(:else (noreply ,state))
                        `(:else (%union-fail "defserver" (str "no " ,of " clause fits " (pr-str ,message)))))))
    (when (nil? init) (%union-fail "defserver" "needs an (init (params) body...) clause"))
    `(define-async (,name & ,args)
       (let (,handler (async-lambda (,kind ,message ,state)
                        (cond (equals ,kind :call) (match ,message ,@(arms "call") ,@(otherwise "call"))
                              (equals ,kind :tell) (match ,message ,@(arms "tell") ,@(otherwise "tell"))
                              :else (match ,message ,@(arms "info") ,@(otherwise "info"))))
             ,state (await (apply (async-lambda ,(second init) ,@(rest (rest init))) ,args)))
         ,@(if (nil? terminate) '() '((trap-exit true)))
         (await (%server-loop ,handler
                              ,(if (nil? terminate)
                                   nil
                                   `(async-lambda (,(second terminate) ,(nth 2 terminate)) ,@(rest (rest (rest terminate)))))
                              ,state))))))

; (call server request [milliseconds]) asks a server and waits for its answer, 5 seconds unless told. The server is a pid
; or a name. It is an error if the server ends before it answers, or does not in time.
(define-async (call server request & more)
  "Asks a server, which is a pid or a registered name, and waits for its answer: 5 seconds unless told. It is an error if the server ends before it answers, or does not in time."
  (let (pid (if (pid? server) server (or (whereis server) (throw (new System.InvalidOperationException (str "call: no server is registered as " (pr-str server))))))
        ref (monitor pid)
        timeout (if (empty? more) 5000 (first more)))
    (send pid (list :call (self) ref request))
    (receive (list :reply r value) :when (equals r ref) (do (demonitor ref) value)
      (list :down r from reason) :when (equals r ref)
      (throw (new System.InvalidOperationException (str "call: the server ended before it answered: " (pr-str reason))))
      (after timeout
        (demonitor ref)
        (throw (new System.TimeoutException (str "call: no answer in " timeout " milliseconds")))))))

; (tell server message) tells a server something and does not wait. The server is a pid or a name.
(define (tell server message)
  "Tells a server, which is a pid or a registered name, something, and does not wait."
  (send server (list :tell message))
  :ok)

; ---- supervisors

; (child id function argument...) says how a supervisor starts a child, and by what name it knows it. A child is restarted
; when it ends, whatever the reason, unless it is made (transient child), which is restarted only when it ends in a
; crash, or (temporary child), which never is.
(define (child id function & args)
  "Says how a supervisor starts a child, and by what name it knows it. It is restarted whenever it ends, unless it is made transient or temporary."
  (list :child id function args :permanent))
(define (%child-with-restart spec restart) (list :child (nth 1 spec) (nth 2 spec) (nth 3 spec) restart))
(define (permanent spec)
  "Gives the child spec, made to be restarted whenever it ends."
  (%child-with-restart spec :permanent))
(define (transient spec)
  "Gives the child spec, made to be restarted only when it ends in a crash."
  (%child-with-restart spec :transient))
(define (temporary spec)
  "Gives the child spec, made never to be restarted."
  (%child-with-restart spec :temporary))

; What a supervisor knows of each child that it has: (spec pid), in the order they were started.
(define (%child-start spec)
  (list spec (apply spawn-link (concat (list (nth 2 spec)) (nth 3 spec)))))

(define (%children-start specs)
  (if (empty? specs)
      (list)
      (let (entry (%child-start (first specs)))
        (concat (list entry) (%children-start (rest specs))))))

(define (%supervisor-option options key default)
  (cond (empty? options) default
        (equals (first options) key) (second options)
        :else (%supervisor-option (rest (rest options)) key default)))

(define (%entry-index running pid at)
  (if (equals (second (first running)) pid) at (%entry-index (rest running) pid (+ at 1))))

; Ends a child, asking it to shut down and, if it has not in 5 seconds, killing it. Nothing of it is left in the mailbox.
(define-async (%child-shutdown pid)
  (unlink pid)
  (let (ref (monitor pid))
    (exit pid :shutdown)
    (receive
      (list :down r from reason) :when (equals r ref) nil
      (after 5000
        (exit pid :kill)
        (receive (list :down r from reason) :when (equals r ref) nil)))
    (receive
      (list :exit from reason) :when (equals from pid) nil
      (after 0 nil))))

; Ends the children, in the order given, which is the opposite of the order they were started in.
(define-async (%children-shutdown entries)
  (unless (empty? entries)
    (await (%child-shutdown (second (first entries))))
    (await (%children-shutdown (rest entries)))))

(define-async (%supervisor-restart strategy running entry reason restarts limit period)
  (let (restart (nth 4 (first entry))
        wanted (cond (equals restart :permanent) true
                     (equals restart :transient) (not (or (equals reason :normal) (equals reason :shutdown)))
                     :else false)
        others (filter (lambda (e) (not (equals (second e) (second entry)))) running))
    (if (not wanted)
        (await (%supervisor-loop strategy others restarts limit period))
        (let (now System.Environment:TickCount64
              recent (concat (filter (lambda (at) (< (- now at) period)) restarts) (list now)))
          (if (> (count recent) limit)
              (do (await (%children-shutdown (reverse running))) (exit :shutdown))
              (let (index (%entry-index running (second entry) 0)
                    from (if (equals strategy :one-for-all) 0 index)
                    to (if (equals strategy :one-for-one) (+ index 1) (count running))
                    segment (apply list (take (- to from) (drop from running)))
                    ended (filter (lambda (e) (equals (second e) (second entry))) segment)
                    stopping (filter (lambda (e) (not (equals (second e) (second entry)))) segment)
                    starting (concat ended (filter (lambda (e) (not (equals (nth 4 (first e)) :temporary))) stopping)))
                (do (await (%children-shutdown (reverse stopping)))
                  (await (%supervisor-loop strategy
                                           (concat (take from running)
                                                   (%children-start (apply list (map first (apply list starting))))
                                                   (drop to running))
                                           recent limit period)))))))))

(define-async (%supervisor-loop strategy running restarts limit period)
  (receive
    (list :exit from reason)
    (let (entry (first (filter (lambda (e) (equals (second e) from)) running)))
      (if (nil? entry)
          (do (await (%children-shutdown (reverse running))) (exit reason))
          (await (%supervisor-restart strategy running entry reason restarts limit period))))
    (list :call from ref :which-children)
    (do (send from (list :reply ref (apply list (map (lambda (e) (list (nth 1 (first e)) (second e))) running))))
      (await (%supervisor-loop strategy running restarts limit period)))
    other (await (%supervisor-loop strategy running restarts limit period))))

; (supervisor strategy children option...) is the function of a process that starts the children, linked to it, and
; starts one again when it ends. The strategy is :one-for-one, which restarts the child that ended, :one-for-all, which
; ends the others too and restarts all, or :rest-for-one, which restarts it and those started after it. A supervisor
; that has restarted more than :max-restarts (3) children in :per (5000) milliseconds gives up, and ends them and itself
; with the reason :shutdown. It ends its children when it is told to, as by (exit supervisor :shutdown), or when the
; process that started it ends. (call supervisor :which-children) gives (id pid) of those that are running.
(define-async (supervisor strategy children & options)
  "The function of a process that starts the children, linked to it, and starts one again when it ends. The strategy is :one-for-one, :one-for-all or :rest-for-one."
  (unless (some (lambda (s) (equals strategy s)) (list :one-for-one :one-for-all :rest-for-one))
    (throw (new System.ArgumentException (str "supervisor: the strategy is :one-for-one, :one-for-all or :rest-for-one, not " (pr-str strategy)))))
  (trap-exit true)
  (let (running (%children-start children))
    (await (%supervisor-loop strategy running (list)
                             (%supervisor-option options :max-restarts 3)
                             (%supervisor-option options :per 5000)))))

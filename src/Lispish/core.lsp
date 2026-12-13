; The definitions every program starts with. They are evaluated, in order, when an Evaluator is created, so a
; definition can use only the built-ins and what is above it.
;
; New capabilities belong here when they can be written in Lispish, with macros and .NET interop. C# is for what
; cannot be.

(defmacro when (test & body)
  `(if ,test (do ,@body)))

(defmacro unless (test & body)
  `(if ,test nil (do ,@body)))

; (-> x (f a) g) is (g (f x a)): each step takes what came before as its first argument.
(defmacro -> (x & steps)
  (if (empty? steps)
      x
      (let (step (first steps))
        `(-> ,(if (list? step) `(,(first step) ,x ,@(rest step)) (list step x))
             ,@(rest steps)))))

; Like ->, but as the last argument.
(defmacro ->> (x & steps)
  (if (empty? steps)
      x
      (let (step (first steps))
        `(->> ,(if (list? step) `(,@step ,x) (list step x))
              ,@(rest steps)))))

; (=> x body...) is (lambda (x) body...), and (=> (a b) body...) is (lambda (a b) body...).
(defmacro => (parameters & body)
  `(lambda ,(if (list? parameters) parameters (list parameters)) ,@body))

; Does each step to x, as -> would, and gives back x. Useful for setting up a .NET object.
(defmacro doto (x & steps)
  (let (target (gensym "doto"))
    `(let (,target ,x)
       ,@(map (lambda (step)
                (if (list? step) `(,(first step) ,target ,@(rest step)) (list step target)))
              steps)
       ,target)))

; A loop is a function that calls itself. await cannot be used in a function written inside an async one, so where the
; body awaits, the loop is an async function instead. An await of a call in tail position carries on with its body, so
; that uses neither stack nor a chain of tasks. awaits? looks at the body with its macros expanded.

; (dotimes (i n) body...) evaluates the body with i counting up from 0 to n - 1.
(defmacro dotimes ((i n) & body)
  (if (awaits? `(let (,i nil) ,@body))
      `(let (limit# ,n
             loop# (async-lambda (,i)
                     (when (< ,i limit#)
                       ,@body
                       (await (loop# (+ ,i 1))))))
         (await (loop# 0)))
      `(let (limit# ,n
             loop# (lambda (,i)
                     (when (< ,i limit#)
                       ,@body
                       (loop# (+ ,i 1)))))
         (loop# 0))))

; (define-async (name parameter...) body...) defines a function that can await, and gives a task when called.
(defmacro define-async ((name & parameters) & body)
  `(define ,name (async-lambda ,parameters ,@body)))

; ---- functions

(define (not x) (if x false true))

(define (identity x) x)

; A function that gives x whatever it is called with.
(define (constantly x) (lambda (& ignored) x))

; The opposite of a predicate.
(define (complement f) (lambda (& args) (not (apply f args))))

; ((comp f g) x) is (f (g x)).
(define (comp & fs)
  (cond (empty? fs) identity
        (empty? (rest fs)) (first fs)
        :else (let (f (first fs)
                    g (apply comp (rest fs)))
                (lambda (& args) (f (apply g args))))))

; f with its first arguments already given.
(define (partial f & given)
  (lambda (& args) (apply f `(,@given ,@args))))

; ---- sequences

(define (second coll) (first (rest coll)))

; A .NET collection is enumerated again by every call to empty?, first and rest, which loses or repeats the items of
; one that can only be read once. What walks a collection with those calls reads it through this, which enumerates it
; once and remembers what it gave.
(defgeneric cached-seq (coll))
(defmethod cached-seq (coll) coll)
(defmethod cached-seq ((coll enumerable)) (drop 0 coll))

(define (last coll)
  (let (items (cached-seq coll))
    (cond (empty? items) nil
          (empty? (rest items)) (first items)
          :else (last (rest items)))))

; The first true value that pred gives, or nil if there is none.
(define (some pred coll)
  (let (items (cached-seq coll))
    (if (empty? items)
        nil
        (or (pred (first items)) (some pred (rest items))))))

(define (every? pred coll)
  (let (items (cached-seq coll))
    (cond (empty? items) true
          (pred (first items)) (every? pred (rest items))
          :else false)))

; ---- binding

; (if-let (name value) then else) binds name for then, if value is true.
(defmacro if-let ((name value) then & else)
  `(let (value# ,value)
     (if value#
         (let (,name value#) ,then)
         ,@else)))

(defmacro when-let ((name value) & body)
  `(if-let (,name ,value) (do ,@body)))

; (case x value result... default) compares x with each value, which is not evaluated. A list of values matches any
; of them. With no match and no default it throws NoMatchingClause.
(defexception NoMatchingClause :base System.ArgumentException (Value))

(defmacro case (x & clauses)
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
(define (str & xs) (System.String:Join "" (map to-str xs)))

; (join coll) or (join separator coll).
(define (join x & more)
  (if (empty? more)
      (System.String:Join "" (map to-str x))
      (System.String:Join (to-str x) (map to-str (first more)))))

; print and println write their arguments with a space between each, and nil as nil.
(define (spaced xs) (join " " (map (lambda (x) (if (equals x nil) "nil" x)) xs)))
(define (print & xs) (System.Console:Write (spaced xs)))
(define (println & xs) (System.Console:WriteLine (spaced xs)))

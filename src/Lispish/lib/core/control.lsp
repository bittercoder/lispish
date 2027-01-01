; The definitions every program starts with. They are evaluated, in order, when an Evaluator is created, so a
; definition can use only the built-ins and what is above it.
;
; New capabilities belong here when they can be written in Lispish, with macros and .NET interop. C# is for what
; cannot be.
(defmacro when [test & body]
  "Evaluates the body if test is true, and gives nil if not."
  (declare (shape (:expr test Boolean) & (:body body R) (:forall [R]) (:returns (or R nil))
                  (:example (when (> n 0) (println n)))))
  `(if ~test (do ~@body)))

(defmacro unless [test & body]
  "Evaluates the body if test is false, and gives nil if not."
  (declare (shape (:expr test Boolean) & (:body body R) (:forall [R]) (:returns (or R nil))
                  (:example (unless (> n 0) (println "none")))))
  `(if ~test nil (do ~@body)))

(defmacro ?? [x & others]
  "Gives the first of the values that is not nil, so false is kept. What comes after it is not evaluated."
  (if (empty? others)
      x
      `(let [value# ~x]
         (if (equals value# nil) (?? ~@others) value#))))

; For a function that takes one optional argument by way of & more, which would otherwise ignore the rest.
(defn %too-many [who shape]
  (raise-error (str who ": too many arguments")
               :title "Wrong number of arguments" :label "too many arguments" :hint (str "It is written " shape ".")))

; (-> x (f a) g) is (g (f x a)): each step takes what came before as its first argument.
(defmacro -> [x & steps]
  "Threads x through the steps, each taking what came before as its first argument: (-> x (f a) g) is (g (f x a))."
  (if (empty? steps)
      x
      (let [step (first steps)]
        `(-> ~(if (list? step) `(~(first step) ~x ~@(rest step)) (list step x))
             ~@(rest steps)))))

; Like ->, but as the last argument.
(defmacro ->> [x & steps]
  "Like ->, but each step takes what came before as its last argument."
  (if (empty? steps)
      x
      (let [step (first steps)]
        `(->> ~(if (list? step) `(~@step ~x) (list step x))
              ~@(rest steps)))))

; (=> x body...) is (fn [x] body...), and (=> [a b] body...) is (fn [a b] body...).
(defmacro => [parameters & body]
  "Short for fn: (=> x body...) is (fn [x] body...), and (=> [a b] body...) is (fn [a b] body...)."
  `(fn ~(if (or (list? parameters) (vector? parameters)) parameters (list parameters)) ~@body))

; Does each step to x, as -> would, and gives back x. Useful for setting up a .NET object.
(defmacro doto [x & steps]
  "Does each step to x, as -> would, and gives back x. Useful for setting up a .NET object."
  (let [target (gensym "doto")]
    `(let [~target ~x]
       ~@(map (fn [(step :type Any)]
                (if (list? step) `(~(first step) ~target ~@(rest step)) (list step target)))
              steps)
       ~target)))

; A loop is a function that calls itself. await cannot be used in a function written inside an async one, so where the
; body awaits, the loop is an async function instead. An await of a call in tail position carries on with its body, so
; that uses neither stack nor a chain of tasks. awaits? looks at the body with its macros expanded.

; (dotimes [i n] body...) evaluates the body with i counting up from 0 to n - 1. (dotimes [i n result] body...) then
; gives the result form, as Common Lisp does.
(defmacro dotimes [[i n & result] & body]
  "Evaluates the body with i counting up from 0 to n - 1. With a result form, gives that at the end, and otherwise nil."
  (declare (shape [(:name i Integer) (:expr n Integer) & result] & body
                  (:example (dotimes [i 10] (println i)))))
  (let [async? (awaits? `(let [~i nil] ~@body))
        limit# (gensym "limit")
        finish (if (empty? (expect (Seq Any) result)) nil `((let [~i ~limit#] ~@result)))]
    `(let [~limit# (%count-of ~n "dotimes")]
       ~(if async?
            `(let [loop# (fn-async [~i] "%helper"
                           (when (< ~i ~limit#)
                             ~@body
                             (await (loop# (+ ~i 1)))))]
               (await (loop# 0)))
            `(let [loop# (fn [~i] "%helper"
                           (when (< ~i ~limit#)
                             ~@body
                             (loop# (+ ~i 1))))]
               (loop# 0)))
       ~@finish)))

; (while test body...) evaluates the body again and again for as long as the test is true, and gives nil. The loop
; is a call in tail position, so it can run any number of times. Change what the test reads with set!.
(defmacro while [test & body]
  "Evaluates the body again and again for as long as the test is true, and gives nil. Change what the test reads with set!."
  (declare (shape (:expr test Boolean) & (:body forms R) (:forall [R]) (:returns nil)
                  (:example (while (< i 3) (set! i (+ i 1))))))
  (if (awaits? `(do ~test ~@body))
      `(let [loop# (fn-async [] "%helper"
                     (when ~test
                       ~@body
                       (await (loop#))))]
         (await (loop#))
         nil)
      `(let [loop# (fn [] "%helper"
                     (when ~test
                       ~@body
                       (loop#)))]
         (loop#)
         nil)))

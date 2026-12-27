(needs sequences)

; (if-let [name value] then else) binds name for then, if value is true.
(defmacro if-let [[name value] then & else]
  "Binds name to the value, and evaluates then with it if the value is true, and otherwise else."
  (declare (shape [(:binding name) (:outside value)] then &optional (:outside else)
                  (:example (if-let [x (first items)] x :none))))
  `(let [value# ~value]
     (if value#
         (let [~name value#] ~then)
         ~@else)))

(defmacro when-let [[name value] & body]
  "Binds name to the value, and evaluates the body with it if the value is true, and otherwise gives nil."
  (declare (shape [(:binding name) (:outside value)] & body
                  (:example (when-let [x (first items)] (println x)))))
  `(if-let [~name ~value] (do ~@body)))

; (case x value result... default) compares x with each value, which is not evaluated. A list of values matches any
; of them. With no match and no default it throws NoMatchingClause.
(defexception NoMatchingClause :base System.ArgumentException [Value])

(defmacro case [x & clauses]
  "Compares x with each value, which is not evaluated, and gives the result of the one that matches. A list of values matches any of them. A last form with no value is the default. With no match and no default it throws NoMatchingClause."
  (let [value (gensym "case")
        test (fn [constant]
               (if (list? constant)
                   `(or ~@(map (fn [item] `(equals ~value '~item)) constant))
                   `(equals ~value '~constant)))
        build (fn [remaining]
                (cond (empty? remaining)
                      `(throw (new NoMatchingClause
                                   (System.String:Concat "case: no clause matches " (pr-str ~value))
                                   ~value))
                      (empty? (rest remaining)) (first remaining)
                      :else `(if ~(test (first remaining))
                                 ~(second remaining)
                                 ~(build (rest (rest remaining))))))]
    `(let [~value ~x] ~(build clauses))))

; (doseq [x coll] body...) evaluates the body for each item of coll in turn.
(defmacro doseq [[x coll] & body]
  "Evaluates the body for each item of coll in turn, with x bound to it."
  (declare (shape [(:binding x) (:outside coll)] & body
                  (:example (doseq [x items] (println x)))))
  (if (awaits? `(let [~x nil] ~@body))
      `(let [loop# (fn-async [items#] "%helper"
                     (unless (empty? items#)
                       (let [~x (first items#)] ~@body)
                       (await (loop# (rest items#)))))]
         (await (loop# (cached-seq (%walkable ~coll "doseq")))))
      `(let [loop# (fn [items#] "%helper"
                     (unless (empty? items#)
                       (let [~x (first items#)] ~@body)
                       (loop# (rest items#))))]
         (loop# (cached-seq (%walkable ~coll "doseq"))))))

; A loop is a function called straight away, so recur in its body goes round it. The names are bound one after another,
; each able to use the ones before it, and each is held under a name of its own to give to the function.
(defmacro loop [bindings & body]
  "Binds the names to the values, one after another, and evaluates the body. (recur value...) in tail position goes round again with new values."
  (declare (shape (:each (:binding name) (:outside value)) & body
                  (:example (loop [i 0] (when (< i 3) (recur (inc i)))))))
  (let [parts (%loop-parts (%list-items bindings))
        temps (first parts)
        params (apply vector (second parts))
        lets (apply vector (nth parts 2))
        body (if (empty? body) '(nil) body)]
    (if (awaits? `(do ~@body))
        `(let ~lets (await ((fn-async ~params ~@body) ~@temps)))
        `(let ~lets ((fn ~params ~@body) ~@temps)))))

; The names that hold the values, the names and patterns that were written, and the bindings that give them both.
(defn %loop-parts [bindings]
  (if (empty? bindings)
      (list (list) (list) (list))
      (let [temp (gensym "loop")
            name (first bindings)
            more (%loop-parts (rest (rest bindings)))]
        (list (cons temp (first more))
              (cons name (second more))
              `(~temp ~(second bindings) ~name ~temp ~@(nth more 2))))))

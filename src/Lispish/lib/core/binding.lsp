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

; for and doseq take [pattern coll modifier...], any number of times. Each pattern and coll is a level of its own, and
; the :when, :let and :while after it are read for each of its items.

(defn %comprehension-fail [form at message hint]
  (%syntax-error at "Wrong binding" (str form ": " message) message hint))

; The bindings as a list of (pattern coll modifiers) levels.
(defn %levels [bindings form]
  ; A list here is refused as one is anywhere names are bound, with the vector it should be.
  (when (list? bindings) (%binding-list bindings form))
  (unless (vector? bindings)
    (%comprehension-fail form bindings "the bindings are written in a vector"
                         (str "Write them in square brackets, as in (" form " [x items] x).")))
  (let [items (%list-items bindings)]
    (when (empty? items)
      (%comprehension-fail form bindings "there is nothing to go through"
                           (str "Give a name and a collection, as in (" form " [x items] x).")))
    (when (keyword? (first items))
      (%comprehension-fail form bindings (str (pr-str (first items)) " has no name and collection before it")
                           (str "Start with a name and a collection, as in (" form " [x items :when (pos? x)] x).")))
    (%read-levels items bindings form)))

(defn %read-levels [items bindings form]
  (if (empty? items)
      (list)
      (do (when (empty? (rest items))
            (%comprehension-fail form bindings (str (pr-str (first items)) " has no collection after it")
                                 (str "Give each name a collection, as in (" form " [x items] x).")))
        (let [read (%read-modifiers (rest (rest items)) bindings form)]
          (cons (list (first items) (second items) (first read))
                (%read-levels (second read) bindings form))))))

; The modifiers at the front of the items, and what is left.
(defn %read-modifiers [items bindings form]
  (if (or (empty? items) (not (keyword? (first items))))
      (list (list) items)
      (let [kind (first items)]
        (unless (or (equals kind :when) (equals kind :while) (equals kind :let))
          (%comprehension-fail form bindings (str (pr-str kind) " is not a modifier")
                               "The modifiers are :when, :while and :let."))
        (when (empty? (rest items))
          (%comprehension-fail form bindings (str (pr-str kind) " has nothing after it")
                               (str "Write what goes with it, as in (" form " [x items :when (pos? x)] x).")))
        (when (and (equals kind :let) (not (vector? (second items))))
          (%comprehension-fail form bindings ":let takes a vector of names and values"
                               (str "Write it in square brackets, as in (" form " [x items :let [y (inc x)]] y).")))
        (let [more (%read-modifiers (rest (rest items)) bindings form)]
          (list (cons (list kind (second items)) (first more)) (second more))))))

; The code of the modifiers around inner. A :while that fails gives stopped, and a :when that fails gives skipped.
(defn %modified [modifiers inner skipped stopped]
  (if (empty? modifiers)
      inner
      (let [kind (first (first modifiers))
            code (second (first modifiers))
            within (%modified (rest modifiers) inner skipped stopped)]
        (cond (equals kind :when) `(if ~code ~within ~skipped)
              (equals kind :while) `(if ~code ~within ~stopped)
              :else `(let ~code ~within)))))

; Whether anything but the first collection, which is read where the form is, awaits. The names are bound to nil, so that
; a macro of the same name is not taken for one.
(defn %levels-await? [levels body]
  (awaits? `(let ~(apply vector (apply concat (map (fn [level] (list (first level) nil)) levels)))
              ~@body
              ~@(map second (rest levels))
              ~@(apply concat (map (fn [level] (map (fn [modifier] (second modifier)) (nth level 2))) levels)))))

; Each level is a loop whose next turn is a call in tail position. A level that is over gives true, so that a :while
; ends its own level only. The body is evaluated as it is in a do, not in the test of an if, to keep the stack shallow.
(defn %doseq-level [levels body async?]
  (if (empty? levels)
      `(do ~@body)
      (let [level (first levels)
            step-fn (gensym "loop")
            items (gensym "items")
            again (if async? `(await (~step-fn (rest ~items))) `(~step-fn (rest ~items)))
            inner (%doseq-level (rest levels) body async?)
            step `(if (empty? ~items)
                      true
                      (let [~(first level) (first ~items)]
                        ~(%modified (nth level 2) `(do ~inner ~again) again true)))
            start `(~step-fn (cached-seq (%walkable ~(second level) "doseq")))]
        `(let [~step-fn (~(if async? 'fn-async 'fn) [~items] "%helper" ~step)]
           ~(if async? `(await ~start) start)))))

(defmacro doseq [bindings & body]
  "Evaluates the body for each item of a collection, with a name or pattern bound to it. More names and collections nest, and :when, :let and :while work as in for. Gives nil."
  (declare (shape (:data bindings) & body
                  (:example (doseq [x items] (println x)))))
  (let [levels (%levels bindings "doseq")]
    `(do ~(%doseq-level levels body (%levels-await? levels body)) nil)))

(defn %for-level [levels body]
  (if (empty? levels)
      `(list ~body)
      (let [level (first levels)
            item (gensym "item")]
        `(%for-each (fn [~item] "%helper"
                      (let [~(first level) ~item]
                        ~(%modified (nth level 2) (%for-level (rest levels) body) `(list) :%stop)))
                    (cached-seq (%walkable ~(second level) "for"))))))

(defmacro for [bindings body]
  "A lazy sequence of the body for each item of a collection. More names and collections nest, the last changing fastest. :when keeps items, :let binds names and :while stops a collection."
  (declare (shape (:data bindings) body
                  (:example (for [x items :when (pos? x)] (* x x)))))
  (%for-level (%levels bindings "for") body))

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

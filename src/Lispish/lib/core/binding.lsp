(needs sequences assume)

; (if-let [name value] then else) binds name for then, unless value is nil.
(defmacro if-let [[name value] then & else]
  "Binds name to the value, and evaluates then with it unless the value is nil, and otherwise else. A false value is bound. With no else, gives nil when the value is nil."
  (declare (shape [(:binding name T) (:expr value (or T nil))] (:body then R) &optional (:outside else E)
                  (:forall [T R E]) (:returns (or R E))
                  (:example (if-let [x (first items)] x :none))))
  `(let [value# ~value]
     (if (equals value# nil)
         ~(if (empty? else) nil (first else))
         (let [~name value#] ~then))))

(defmacro when-let [[name value] & body]
  "Binds name to the value, and evaluates the body with it unless the value is nil, and otherwise gives nil. A false value is bound."
  (declare (shape [(:binding name T) (:expr value (or T nil))] & (:body body R)
                  (:forall [T R]) (:returns (or R nil))
                  (:example (when-let [x (first items)] (println x)))))
  `(if-let [~name ~value] (do ~@body)))

; (case x value result... default) compares x with each value, which is not evaluated. A list of values matches any
; of them. With no match and no default it throws NoMatchingClause.
(defexception NoMatchingClause :base System.ArgumentException [Value])

(defmacro case [x & clauses]
  "Compares x with each value, which is not evaluated unless it names a .NET member, and gives the result of the one that matches. A list of values matches any of them. A last form with no value is the default. With no match and no default it throws NoMatchingClause."
  (let [value (gensym "case")
        ; A .NET member, such as System.DayOfWeek:Monday, stands for its value. All else is data.
        matches (fn [constant]
                  (if (and (symbol? constant) (.Contains (pr-str constant) ":"))
                      `(equals ~value ~constant)
                      `(%matches ~value '~constant "case")))
        test (fn [constant]
               (if (list? constant)
                   `(or ~@(map matches constant))
                   (matches constant)))
        build (fn [left]
                (let [remaining (%assume Seq left)]
                  (cond (empty? remaining)
                        `(throw (new NoMatchingClause
                                     (System.String:Concat "case: no clause matches " (pr-str ~value))
                                     ~value))
                        (empty? (rest remaining)) (first remaining)
                        :else `(if ~(test (first remaining))
                                   ~(second remaining)
                                   ~(build (rest (rest remaining)))))))]
    `(let [~value ~x] ~(build clauses))))

; for and doseq take [pattern coll modifier...], any number of times. Each pattern and coll is a level of its own, and
; the :when, :let and :while after it are read for each of its items. Their shape has checked the bindings.

; The bindings as a list of (pattern coll modifiers) levels.
(defn %levels [bindings] :returns Seq (%read-levels (%assume Seq (%list-items bindings))))

(defn %read-levels [(items :type Seq)] :returns Seq
  (if (empty? items)
      (list)
      (let [read (%read-modifiers (rest (rest items)))]
        (cons (list (first items) (second items) (first read))
              (%read-levels (%assume Seq (second read)))))))

; The modifiers at the front of the items, and what is left.
(defn %read-modifiers [(items :type Seq)] :returns (List Any)
  (if (or (empty? items) (not (keyword? (first items))))
      (list (list) items)
      (let [more (%read-modifiers (rest (rest items)))]
        (list (cons (list (first items) (second items)) (%assume Seq (first more))) (second more)))))

; The code of the modifiers around inner. A :while that fails gives stopped, and a :when that fails gives skipped.
(defn %modified [(modifiers :type Seq) inner skipped stopped] :returns Any
  (if (empty? modifiers)
      inner
      (let [modifier (%assume (List Any) (first modifiers))
            kind (first modifier)
            code (second modifier)
            within (%modified (rest modifiers) inner skipped stopped)]
        (cond (equals kind :when) `(if ~code ~within ~skipped)
              (equals kind :while) `(if ~code ~within ~stopped)
              :else `(let ~code ~within)))))

; Whether anything but the first collection, which is read where the form is, awaits. The names are bound to nil, so that
; a macro of the same name is not taken for one.
(defn %levels-await? [(levels :type Seq) body] :returns Boolean
  (awaits? `(let ~(apply vector (apply concat (map (fn [level] (list (first (%assume (List Any) level)) nil)) levels)))
              ~@body
              ~@(map second (rest levels))
              ~@(apply concat (map (fn [level] (map second (%assume Seq (nth (%assume (List Any) level) 2)))) levels)))))

; Each level is a loop whose next turn is a call in tail position. A level that is over gives true, so that a :while
; ends its own level only. The body is evaluated as it is in a do, not in the test of an if, to keep the stack shallow.
(defn %doseq-level [(levels :type Seq) body async?] :returns List
  (%assume List
           (if (empty? levels)
               `(do ~@body)
               (let [level (%assume (List Any) (first levels))
                     step-fn (gensym "loop")
                     items (gensym "items")
                     again (if async? `(await (~step-fn (rest ~items))) `(~step-fn (rest ~items)))
                     inner (%doseq-level (rest levels) body async?)
                     step `(if (empty? ~items)
                               true
                               (let [~(first level) (first ~items)]
                                 ~(%modified (%assume Seq (nth level 2)) `(do ~inner ~again) again true)))
                     start `(~step-fn (cached-seq (%walkable ~(second level) "doseq")))]
                 `(let [~step-fn (~(if async? 'fn-async 'fn) [~items] "%helper" ~step)]
                    ~(if async? `(await ~start) start))))))

(defmacro doseq [bindings & body]
  "Evaluates the body for each item of a collection, with a name or pattern bound to it. More names and collections nest, and :when, :let and :while work as in for. Gives nil."
  (declare (shape (:in-turn (:binding name T) (:expr collection (or (Seq T) String (Map Any Any) nil)) :when :while :let) & body (:returns nil)
                  (:forall [T])
                  (:example (doseq [x items] (println x)))))
  (let [levels (%levels bindings)]
    `(do ~(%doseq-level levels body (%levels-await? levels body)) nil)))

(defn %for-level [(levels :type Seq) body] :returns List
  (%assume List
           (if (empty? levels)
               `(list ~body)
               (let [level (%assume (List Any) (first levels))
                     item (gensym "item")]
                 `(%for-each (fn [~item] "%helper"
                               (let [~(first level) ~item]
                                 ~(%modified (%assume Seq (nth level 2)) (%for-level (rest levels) body) `(list) :%stop)))
                             (cached-seq (%walkable ~(second level) "for")))))))

(defmacro for [bindings body]
  "A lazy sequence of the body for each item of a collection. More names and collections nest, the last changing fastest. :when keeps items, :let binds names and :while stops a collection."
  (declare (shape (:in-turn (:binding name T) (:expr collection (or (Seq T) String (Map Any Any) nil)) :when :while :let) (:body body R)
                  (:forall [T R]) (:returns (Seq R))
                  (:example (for [x items :when (pos? x)] (* x x)))))
  (%for-level (%levels bindings) body))

; A loop is a function called straight away, so recur in its body goes round it. The names are bound one after another,
; each able to use the ones before it, and each is held under a name of its own to give to the function.
(defmacro loop [bindings & body]
  "Binds the names to the values, one after another, and evaluates the body. (recur value...) in tail position goes round again with new values."
  (declare (shape (:in-turn name value) & body
                  (:example (loop [i 0] (when (< i 3) (recur (inc i)))))))
  (let [parts (%loop-parts (%assume Seq (%list-items bindings)))
        temps (first parts)
        params (apply vector (second parts))
        lets (apply vector (nth parts 2))
        body (if (empty? body) '(nil) body)]
    (if (%loop-awaits? `(do ~@body))
        `(let ~lets (await ((fn-async ~params ~@body) ~@temps)))
        `(let ~lets ((fn ~params ~@body) ~@temps)))))

; The names that hold the values, the names and patterns that were written, and the bindings that give them both.
(defn %loop-parts [(bindings :type Seq)] :returns (List Any)
  (if (empty? bindings)
      (list (list) (list) (list))
      (let [temp (gensym "loop")
            name (first bindings)
            more (%loop-parts (rest (rest bindings)))]
        (list (cons temp (%assume Seq (first more)))
              (cons name (%assume Seq (second more)))
              `(~temp ~(second bindings) ~name ~temp ~@(nth more 2))))))

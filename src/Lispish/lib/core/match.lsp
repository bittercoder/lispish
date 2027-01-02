(needs patterns assume)

; Code that evaluates to what the pattern's test says of the value v: the code of k, given the names bound so far as a list
; of (name value) pairs, if it fits, or the fail code if not. A value is only ever read into a variable of its own, and the
; names are bound at the end, so that a name cannot hide a function that a later test of the pattern calls.
(defn %match-test [pattern v bound k fail] :returns Any
  (cond (symbol? pattern) (k (if (equals (str pattern) "_") bound (cons (list pattern v) (%assume (or Seq nil) bound))))
        (equals pattern nil) `(if (nil? (union-value ~v)) ~(k bound) ~fail)
        (%match-constant? pattern) `(if (%matches ~v ~pattern "match") ~(k bound) ~fail)
        (%match-core? pattern) (%match-test-core pattern v bound k fail)
        (%match-record? pattern)
        (let [info (%match-info pattern)
              parts (map (fn [_] (gensym "part")) (rest (%assume (or Seq nil) pattern)))]
          `(if (~(symbol (str (first (%assume (or Seq nil) pattern)) "?")) ~v)
               (let [~@(apply concat (map (fn [part field] (list part `(%field ~v ~field)))
                                          parts (rest info)))]
                 ~(%match-test-all (rest (%assume (or Seq nil) pattern)) parts bound k fail))
               ~fail))
        :else (%match-test-type pattern v bound k fail)))

; A type pattern takes what fits its type. For a type that .NET has, what it binds is what a parameter of that type
; gets. instance? is asked first, as typeof says what is wrong with a name that is no type.
(defn %match-test-type [pattern v bound k fail] :returns Any
  (let [held (gensym "held")
        value `(union-value ~v)
        type (first (%assume (or Seq nil) pattern))
        own? (some? (%pattern-types type))]
    `(if ~(if own?
              `(matches? ~type ~value)
              `(or (instance? (typeof ~type) ~value) (matches? ~type ~value)))
         (let [~held ~(if own?
                          ; A sized integer type gives what it binds that size, as expect does.
                          (if (or (equals (str type) "Byte") (equals (str type) "Int16") (equals (str type) "Int32") (equals (str type) "Int64")) `(expect ~type ~value) value)
                          `(if (instance? (typeof ~type) ~value) (as ~type ~value) (expect ~type ~value)))]
           ~(%match-test-properties pattern held bound k fail))
         ~fail)))

;  The patterns that the compiler knows. The others are rewritten to these before it sees them.
(defn %match-test-core [pattern v bound k fail] :returns Any
  (let [head (%match-head pattern)]
    (cond (equals head "or") (%match-test-or pattern v bound k fail)
          (equals head "and")
          (%match-test-all (rest (%assume (or Seq nil) pattern)) (map (fn [_] v) (rest (%assume (or Seq nil) pattern))) bound k fail)
          (equals head "not")
          `(if ~(%match-test (second (%assume (or Seq nil) pattern)) v '() (fn [_] false) true) ~(k bound) ~fail)
          (equals head "?") `(if (~(second (%assume (or Seq nil) pattern)) ~v) ~(k bound) ~fail)
          (equals head "==") `(if (equals ~v ~(second (%assume (or Seq nil) pattern))) ~(k bound) ~fail)
          (equals head "app")
          (let [applied (gensym "applied")]
            `(let [~applied (~(second pattern) ~v)] ~(%match-test (nth 2 pattern) applied bound k fail)))
          (equals head "dict")
          `(if (%match-dict? ~v) ~(%match-test-entries (%match-dict-pairs pattern) v bound k fail) ~fail)
          (equals head "%empty") `(if (and (%match-seq? ~v) (empty? ~v)) ~(k bound) ~fail)
          :else
          (let [item (gensym "item")
                more (gensym "more")]
            `(if (and (%match-seq? ~v) (not (empty? ~v)))
                 (let [~item (first ~v)
                       ~more (rest ~v)]
                   ~(%match-test-all (rest (%assume (or Seq nil) pattern)) (list item more) bound k fail))
                 ~fail)))))

; The value of each key of a dict pattern has to be there and fit the pattern that comes with the key.
(defn %match-test-entries [pairs v bound k fail] :returns Any
  (if (empty? (%assume (or Seq nil) pairs))
      (k bound)
      (let [key (first (%assume (or Seq nil) (first (%assume (or Seq nil) pairs))))
            entry (gensym "entry")]
        `(if (has? ~v ~key)
             (let [~entry (get ~v ~key)]
               ~(%match-test (second (%assume (or Seq nil) (first (%assume (or Seq nil) pairs)))) entry bound
                             (fn [b] (%match-test-entries (rest (%assume (or Seq nil) pairs)) v b k fail))
                             fail))
             ~fail))))

; Whether a value is a sequence that a list pattern can take apart, which a string and a dictionary are not.
(defn %match-seq? [v]
  (and (not (string? v)) (or (instance? (typeof Lispish.ISequence) v) (instance? (typeof System.Collections.IEnumerable) v))
       (not (instance? (typeof System.Collections.IDictionary) v))))

(defn %match-dict? [v] (instance? (typeof System.Collections.IDictionary) v))

;  The type's own pattern is tested on what the value is as that type, then each property's on what it reads.
(defn %match-test-properties [pattern held bound k fail] :returns Any
  (let [props (%match-property-pairs pattern)
        parts (map (fn [_] (gensym "prop")) (%assume (or Seq nil) props))]
    `(let [~@(apply concat (map (fn [part prop]
                                  (list part `(~(symbol (str "." (.Substring (str (first prop)) 1))) ~held)))
                                parts props))]
       ~(%match-test-all (cons (second (%assume (or Seq nil) pattern)) (map second (%assume (or Seq nil) props))) (cons held parts) bound k fail))))

(defn %match-test-all [patterns vs bound k fail] :returns Any
  (if (empty? (%assume (or Seq nil) patterns))
      (k bound)
      (%match-test (first (%assume (or Seq nil) patterns)) (first (%assume (or Seq nil) vs)) bound
                   (fn [b] (%match-test-all (rest (%assume (or Seq nil) patterns)) (rest (%assume (or Seq nil) vs)) b k fail))
                   fail)))

; The alternatives of an or each go to one function of the names that they bind, which holds the code that follows.
(defn %match-test-or [pattern v bound k fail] :returns Any
  (let [names (%match-names pattern)
        params (map (fn [n] (gensym "alt")) (%assume (or Seq nil) names))
        done (gensym "done")
        attempt (fn [alternatives]
                  (let [alternative (first (%assume (or Seq nil) alternatives))
                        rest-alternatives (rest (%assume (or Seq nil) alternatives))
                        pass (fn [b]
                               `(~done ~@(map (fn [n] (second (%assume (or Seq nil) (first (filter (fn [pair] (equals (str (first (%assume (or Seq nil) pair))) n)) (%assume (or Seq nil) b))))))
                                              (%assume (or Seq nil) names))))]
                    (if (empty? rest-alternatives)
                        (%match-test alternative v '() pass fail)
                        (let [next (gensym "next")]
                          `(let [~next (fn [] "%helper" ~(attempt rest-alternatives))]
                             ~(%match-test alternative v '() pass `(~next)))))))]
    `(let [~done (fn [~@params] "%helper" ~(k (append (map (fn [n p] (list (symbol n) p)) names params) bound)))]
       ~(attempt (rest (%assume (or Seq nil) pattern))))))

; The code of a clause, which falls to the code of the clauses after it where its pattern or its guard does not fit.
; Where async? is true, something in the clauses awaits, so what is made of a function is an async function, which is
; awaited where it is called, as an await cannot be in a function that is not.
(defn %match-clause-code [clause v after async?] :returns Any
  (let [flat? (and (not (%assume Boolean (%match-guarded? clause))) (not (%assume Boolean (%match-or? (first (%assume (or Seq nil) clause))))) (%match-shallow? (first (%assume (or Seq nil) clause))))
        fail (gensym "fail")
        function (if async? `fn-async `fn)
        call (fn [code] (if async? `(await ~code) code))
        code (fn [fail-code]
               (%match-test (first (%assume (or Seq nil) clause)) v '()
                            (fn [bound]
                              (let [result (call `((~function [~@(map first bound)] "%helper" ~(second (%assume (or Seq nil) clause))) ~@(map second (%assume (or Seq nil) bound))))]
                                (if (%match-guarded? clause)
                                    `(if ~(call `((~function [~@(map first bound)] "%helper" ~(first (%assume (or Seq nil) (nth 2 clause)))) ~@(map second (%assume (or Seq nil) bound))))
                                         ~result
                                         ~fail-code)
                                    result)))
                            fail-code))]
    (if flat?
        (code after)
        `(let [~fail (~function [] "%helper" ~after)] ~(code (call `(~fail)))))))

; Whether a pattern says nothing of what it fits beyond its top level: a case or a type with only names inside.
(defn %match-shallow? [pattern]
  (cond (not (list? pattern)) true
        (%match-record? pattern) (every? symbol? (rest pattern))
        (%match-type? pattern) (and (= (count pattern) 2) (symbol? (second pattern)))
        :else false))

; The patterns of a clause that fit every value of the case or type that they name, which are the ones that count towards
; a match being exhaustive. A guarded clause does not, as in C#, and nor does one that looks inside a case.
(defn %match-covering [clause]
  (if (or (%match-else? clause) (%match-guarded? clause))
      '()
      (filter %match-shallow? (%assume (or Seq nil) (%match-alternatives (first (%assume (or Seq nil) clause)))))))

; Whether a clause fits anything at all that gets to it.
(defn %match-catch-all? [clause] :returns Boolean
  (%assume Boolean
           (or (%match-else? clause)
               (and (not (%assume Boolean (%match-guarded? clause))) (any? symbol? (%assume (or Seq nil) (%match-alternatives (first (%assume (or Seq nil) clause)))))))))

; A match that leaves cases out, with the pattern of a clause for each of them.
(defn %match-incomplete [missing patterns]
  (raise-error (str "match: not exhaustive, missing " (%union-names missing))
               :title "Match does not cover every case"
               :label (str "nothing here fits " (%union-names missing))
               :hint (str "Add a clause for " (join " and " patterns) ", or :else with a result for the rest.")))

; Checks the clauses by their patterns: that they are of one union, say nothing twice and leave no case of it out.
(defn %match-check [clauses value] :returns Any
  (when (and (any? %match-else? (%assume (or Seq nil) clauses)) (not (%assume Boolean (%match-else? (last (%assume (or Seq nil) clauses))))))
    (%union-fail "match" ":else must be the last clause"))
  (doseq [clause clauses]
    (unless (%match-else? clause) (%match-names (first (%assume (or Seq nil) clause)))))
  (when-let [found (%match-coverage clauses value)]
    (if (equals (first (%assume (or Seq nil) found)) "wrong")
        (raise-error (str "match: " (second (%assume (or Seq nil) found)))
                     :title "Wrong pattern"
                     :label (second (%assume (or Seq nil) found))
                     :hint (if (> (count (%assume (or Seq nil) found)) 2)
                               (%assume String (nth 2 found))
                               "Each case is matched once, and all the patterns are of one union."))
        (%match-incomplete (second (%assume (or Seq nil) found)) (nth 2 found)))))

; Code that checks that the types cover the cases of the union that is matched, if it is one.
(defn %match-covered [value types] :returns Any
  (let [missing (gensym "missing")]
    `(let [~missing (union-missing ~value (concat ~@(map (fn [p]
                                                           (let [own (%pattern-types (first p))]
                                                             (if (nil? own) `(list (typeof ~(first p))) own)))
                                                         types)))]
       (unless (empty? ~missing)
         (%match-incomplete ~missing (map (fn [name#] (str "(" name# " x)")) ~missing))))))

(defn %match-nothing [value]
  (let [message (str "match: no clause matches " (pr-str value))]
    (raise-error message
                 :title "No clause fits the value"
                 :label (str "no pattern here fits " (pr-str value))
                 :hint "Add a clause for it, or :else with a result for any other value, as in (match x 1 :one :else :other)."
                 :exception (new NoMatchingClause message value))))

; Code that evaluates to the clauses' choice.
(defn %match-build [value clauses async?] :returns Any
  (if (empty? (%assume (or Seq nil) clauses))
      `(%match-nothing ~value)
      (let [clause (first (%assume (or Seq nil) clauses))]
        (if (%match-else? clause)
            (second (%assume (or Seq nil) clause))
            (%match-clause-code clause value (%match-build value (rest (%assume (or Seq nil) clauses)) async?) async?)))))

(defmacro match [x & clauses]
  "Looks at the shape of a value and gives the result of the first clause whose pattern fits it, naming its parts as it does. With no clause that fits, and no :else, it throws NoMatchingClause."
  (let [parsed (apply list (map (fn [c] (cons (%match-expand (first (%assume (or Seq nil) c))) (rest (%assume (or Seq nil) c)))) (%assume (or Seq nil) (%match-clauses clauses))))]
    (%match-check parsed x)
    (let [value (gensym "match")
          types (filter %match-type? (%assume (or Seq nil) (apply concat (map %match-covering (%assume (or Seq nil) parsed)))))]
      `(let [~value ~x]
         ~@(if (and (not (empty? types)) (not (any? %match-catch-all? (%assume (or Seq nil) parsed)))) (list (%match-covered value types)) '())
         ~(%match-build value parsed (awaits? `(do ~@(map second (%assume (or Seq nil) parsed)) ~@(apply concat (map (fn [c] (nth 2 c)) (%assume (or Seq nil) parsed))))))))))

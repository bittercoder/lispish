(needs ordering unions assume)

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

;  Patterns that are written as another pattern. (defpattern name [parameter...] body...) says how a pattern that starts with name
; is rewritten: the body is evaluated with the parts of the pattern, and gives the pattern it stands for, which can use other
; patterns written this way. The patterns that it ends up as are the ones that the compiler knows, which are or, and, not,
; ? (a test of the value), app (a pattern of what a function gives), == (equal to a value), dict and the records and types.
(def %pattern-expanders (mutable-dict))

(defn %pattern-check-name [name] :returns Any
  (when (any? (fn [h] (equals h name)) (append %match-core-heads (list "list" "quote")))
    (%union-fail "defpattern" (str name " is a pattern that match has"))))

(defmacro defpattern [name params & body]
  "Defines a pattern for match: the body is given the parts of the pattern, and gives the pattern that it stands for."
  ; The fn that is made of these would name itself in the error.
  (%binding-list params "defpattern")
  `(do (%pattern-check-name ~(str name))
     (put! %pattern-expanders ~(str name) (fn ~params ~@body))
     '~name))

; A vector pattern [a b & rest], which is also written (list a b & rest), as the constructors that it is made of, a head and a tail, or the empty list.
(defn %match-list-pattern [items] :returns Any
  (cond (empty? (%assume (or Seq nil) items)) '(%empty)
        (and (symbol? (first (%assume (or Seq nil) items))) (equals (str (first (%assume (or Seq nil) items))) "&"))
        (if (= (count (%assume (or Seq nil) items)) 2)
            (%match-expand (second (%assume (or Seq nil) items)))
            (%union-fail "match" "& takes the one pattern that follows it"))
        :else (list '%cons (%match-expand (first (%assume (or Seq nil) items))) (%match-list-pattern (rest (%assume (or Seq nil) items))))))

; Each second item of the pairs that follow a pattern's head, as a pattern.
(defn %match-expand-pairs [items] :returns Any
  (cond (empty? (%assume (or Seq nil) items)) '()
        (empty? (rest (%assume (or Seq nil) items))) items
        :else (cons (first (%assume (or Seq nil) items)) (cons (%match-expand (second (%assume (or Seq nil) items))) (%match-expand-pairs (rest (rest (%assume (or Seq nil) items))))))))

;  #(a b) was a vector pattern, and is now read as a function, which prints as it was written.
(defn %match-old-vector? [pattern]
  (and (some? (%match-head pattern)) (.StartsWith (pr-str pattern) "#(")))

(defn %match-old-vector [pattern] :returns Any
  (let [written (pr-str (apply vector (nth 2 pattern)))]
    (%syntax-error pattern "Unknown pattern"
                   (str "match: " (pr-str pattern) " is a function, not a pattern, as in " written)
                   "#() makes a function"
                   (str "A vector pattern is written in square brackets: " written))))

; The pattern as the ones that the compiler knows.
(defn %match-expand [pattern] :returns Any
  (let [head (%match-head pattern)]
    (cond (%match-old-vector? pattern) (%match-old-vector pattern)
          (vector? pattern) (%match-list-pattern (%list-items pattern))
          (nil? head) pattern
          (some? (get %pattern-expanders head))
          (%match-expand (apply (get %pattern-expanders head) (rest (%assume (or Seq nil) pattern))))
          (equals head "list") (%match-list-pattern (rest (%assume (or Seq nil) pattern)))
          (equals head "quote") (list '== pattern)
          (equals head "?")
          (cond (< (count (%assume (or Seq nil) pattern)) 2) (%union-fail "match" "? takes a test")
                (= (count (%assume (or Seq nil) pattern)) 2) pattern
                :else (cons 'and (cons (list '? (second (%assume (or Seq nil) pattern))) (apply list (map %match-expand (drop 2 (%assume (or Seq nil) pattern)))))))
          (equals head "==") (if (= (count (%assume (or Seq nil) pattern)) 2) pattern (%union-fail "match" "== takes one value"))
          (equals head "app")
          (if (= (count (%assume (or Seq nil) pattern)) 3)
              (list (first (%assume (or Seq nil) pattern)) (second (%assume (or Seq nil) pattern)) (%match-expand (nth 2 pattern)))
              (%union-fail "match" "app takes a function and a pattern"))
          (equals head "dict")
          (if (even? (count (rest (%assume (or Seq nil) pattern))))
              (cons (first (%assume (or Seq nil) pattern)) (%match-expand-pairs-of-dict (rest (%assume (or Seq nil) pattern))))
              (%union-fail "match" "dict takes a pattern for each key"))
          (%match-core? pattern) (cons (first (%assume (or Seq nil) pattern)) (apply list (map %match-expand (rest (%assume (or Seq nil) pattern)))))
          (%match-record? pattern) (cons (first (%assume (or Seq nil) pattern)) (apply list (map %match-expand (rest (%assume (or Seq nil) pattern)))))
          (> (count (%assume (or Seq nil) pattern)) 1) (cons (first (%assume (or Seq nil) pattern)) (cons (%match-expand (second (%assume (or Seq nil) pattern))) (%match-expand-pairs (apply list (drop 2 (%assume (or Seq nil) pattern))))))
          :else pattern)))

(defn %match-expand-pairs-of-dict [items] :returns Any
  (if (empty? (%assume (or Seq nil) items)) '() (cons (first (%assume (or Seq nil) items)) (cons (%match-expand (second (%assume (or Seq nil) items))) (%match-expand-pairs-of-dict (rest (rest (%assume (or Seq nil) items))))))))

; The clauses as (pattern result guards) lists, where guards is empty or holds the one expression that follows :when.
(defn %match-no-result [who pattern] :returns Any
  (%syntax-error pattern "Missing result" (str who ": " (pr-str pattern) " has no result")
                 "this pattern has no result after it"
                 "Clauses are a pattern and then its result, one after another, as in (match x 1 :one :else :other)."))

(defn %match-clauses [clauses &optional (who "match")] :returns Any
  (cond (empty? (%assume (or Seq nil) clauses)) '()
        (empty? (rest (%assume (or Seq nil) clauses))) (%match-no-result who (first (%assume (or Seq nil) clauses)))
        (equals (second (%assume (or Seq nil) clauses)) :when)
        (cond (equals (first (%assume (or Seq nil) clauses)) :else) (%union-fail who ":else cannot have a :when")
              (< (count (%assume (or Seq nil) clauses)) 4) (%match-no-result who (first (%assume (or Seq nil) clauses)))
              :else (cons (list (first (%assume (or Seq nil) clauses)) (nth 3 clauses) (list (nth 2 clauses)))
                          (%match-clauses (drop 4 (%assume (or Seq nil) clauses)) who)))
        :else (cons (list (first (%assume (or Seq nil) clauses)) (second (%assume (or Seq nil) clauses)) '()) (%match-clauses (rest (rest (%assume (or Seq nil) clauses))) who))))

(defn %match-else? [clause] (equals (first (%assume (or Seq nil) clause)) :else))

(defn %match-nil? [clause] (equals (first (%assume (or Seq nil) clause)) nil))

(defn %match-guarded? [clause] (not (empty? (%assume (or Seq nil) (nth 2 clause)))))

;  The name of the head of a pattern that is a list, as a string, or nil.
(defn %match-head [pattern]
  (if (and (list? pattern) (not (empty? pattern)) (symbol? (first pattern)))
      (str (first pattern))
      nil))

; The patterns that the compiler knows, which every other pattern is rewritten to. A name cannot be given to a pattern
; of another kind, and defpattern cannot redefine them.
(def %match-core-heads (list "or" "and" "not" "?" "app" "==" "dict" "%cons" "%empty"))

(defn %match-core? [pattern] (and (some? (%match-head pattern)) (any? (fn [h] (equals h (%match-head pattern))) %match-core-heads)))

;  The record that the head of a pattern names where the match is, as record-of describes it, or nil.
(defn %match-record-of [pattern]
  (when (and (some? (%match-head pattern)) (not (%match-core? pattern)))
    (when-let [record (record-of (first (%assume (or Seq nil) pattern)))]
      (unless (some? (get %union-retired (first record)))
        record))))

(defn %match-union-of [record] :returns Any (get %union-of (first (%assume (or Seq nil) record))))

; Whether a pattern is a case of a union, which a type is not.
(defn %match-union-case? [pattern]
  (let [record (%match-record-of pattern)]
    (and (some? record) (some? (%match-union-of record)))))

; Whether a pattern names a record that defrecord made, other than as a case of a union.
(defn %match-plain-record? [pattern]
  (let [record (%match-record-of pattern)]
    (and (some? record) (nil? (%match-union-of record)))))

(defn %match-record? [pattern] (some? (%match-record-of pattern)))

; What is known of a record pattern: its union, or nil, then its fields.
(defn %match-info [pattern] :returns Any
  (let [record (%match-record-of pattern)]
    (cons (%match-union-of record) (rest (rest record)))))

; (or pattern...) fits what any of the patterns does.
(defn %match-or? [pattern] (equals (%match-head pattern) "or"))

; A pattern that is not a name, a case, an or or a type is a constant, which fits what equals it.
(defn %match-constant? [pattern] (not (or (symbol? pattern) (list? pattern))))

(defn %match-type? [pattern]
  (and (list? pattern) (not (empty? pattern)) (not (%match-record? pattern)) (not (%match-core? pattern))))

; The patterns that an or stands for, or the one pattern if it is not an or.
(defn %match-alternatives [pattern] :returns Any
  (if (%match-or? pattern) (apply concat (map %match-alternatives (rest (%assume (or Seq nil) pattern)))) (list pattern)))

; The union and fields of the record a pattern names, once it is known to name every field.
(defn %match-case [pattern] :returns Any
  (let [info (%match-info pattern)]
    (unless (= (count (rest (%assume (or Seq nil) info))) (count (rest (%assume (or Seq nil) pattern))))
      (%union-fail "match" (str (first (%assume (or Seq nil) pattern)) " has " (count (rest (%assume (or Seq nil) info))) " fields, but the pattern names "
                                (count (rest (%assume (or Seq nil) pattern))))))
    info))

;  A pattern that has been expanded, with its vector patterns written as vectors again, for an error to show.
(defn %match-written [pattern] :returns Any
  (let [head (%match-head pattern)]
    (cond (or (equals head "%cons") (equals head "%empty")) (apply vector (%match-written-items pattern))
          (and (list? pattern) (not (empty? pattern))) (apply list (map %match-written pattern))
          :else pattern)))

(defn %match-written-items [pattern] :returns Any
  (let [head (%match-head pattern)]
    (cond (equals head "%empty") '()
          (equals head "%cons") (cons (%match-written (second (%assume (or Seq nil) pattern))) (%match-written-items (nth 2 pattern)))
          :else (list (symbol "&") (%match-written pattern)))))

; The names that a pattern binds, as strings. It checks the pattern as far as can be before the types are looked for.
(defn %match-names [pattern] :returns Any
  (cond (symbol? pattern) (if (equals (str pattern) "_") '() (list (str pattern)))
        (%match-constant? pattern) '()
        (%match-or? pattern)
        (let [alternatives (map %match-names (rest (%assume (or Seq nil) pattern)))]
          (when (empty? alternatives) (%union-fail "match" "or needs a pattern to try"))
          (doseq [names (rest alternatives)]
            (unless (equals (sort names) (sort (first alternatives)))
              (%syntax-error pattern "Names differ"
                             (str "match: the alternatives of " (pr-str (%match-written pattern)) " have to bind the same names")
                             (str "the alternatives of " (pr-str (%match-written pattern)) " bind different names")
                             "The result can use a name only if every alternative binds it. Bind the same names in each, or write a clause for each.")))
          (first alternatives))
        (%match-core? pattern) (%match-core-names pattern)
        (%match-record? pattern)
        (do (%match-case pattern)
          (%match-distinct (apply concat (map %match-names (rest (%assume (or Seq nil) pattern))))))
        (and (%match-type? pattern) (keyword? (first pattern)))
        (let [shown (%match-written pattern)
              written (pr-str (cons 'list shown))]
          (%syntax-error pattern "Unknown pattern"
                         (str "a list is matched with " written ", got " (pr-str shown))
                         "a list in a pattern starts with list"
                         (str "To match a list that starts with " (pr-str (first (%assume (or Seq nil) shown))) ", write " written ".")))
        (and (%match-type? pattern) (>= (count pattern) 2) (even? (count pattern)) (symbol? (first pattern))
             (every? keyword? (%match-property-names pattern)))
        (%match-distinct (apply concat (map %match-names (%assume (or Seq nil) (%match-type-parts pattern)))))
        :else (%syntax-error pattern "Unknown pattern"
                             (str "match: a type pattern is (Type name), got " (pr-str (%match-written pattern)))
                             (str (pr-str (%match-written pattern)) " is not a pattern")
                             "A type pattern is a type and one name, such as (String s).")))

;  The names that a pattern bound by the compiler, rather than rewritten from another pattern, binds.
(defn %match-core-names [pattern] :returns Any
  (let [head (%match-head pattern)]
    (cond (equals head "and") (%match-distinct (apply concat (map %match-names (rest (%assume (or Seq nil) pattern)))))
          (equals head "not")
          (do (unless (empty? (%assume (or Seq nil) (%match-names (second (%assume (or Seq nil) pattern))))) (%union-fail "match" "not cannot bind names"))
            '())
          (equals head "?") '()
          (equals head "==") '()
          (equals head "app") (%match-names (nth 2 pattern))
          (equals head "dict") (%match-distinct (apply concat (map %match-names (%match-dict-patterns pattern))))
          (equals head "%cons") (%match-distinct (apply concat (map %match-names (rest (%assume (or Seq nil) pattern)))))
          (equals head "%empty") '()
          :else (%union-fail "match" (str "not a pattern: " (pr-str (%match-written pattern)))))))

;  (dict key pattern...): the key and pattern of each pair.
(defn %match-dict-pairs [pattern] :returns Any
  (let [pairs (fn [items] (if (empty? (%assume (or Seq nil) items)) '() (cons (list (first (%assume (or Seq nil) items)) (second (%assume (or Seq nil) items))) (pairs (rest (rest (%assume (or Seq nil) items)))))))]
    (pairs (rest (%assume (or Seq nil) pattern)))))

(defn %match-dict-patterns [pattern] (map second (%assume (or Seq nil) (%match-dict-pairs pattern))))

;  (Type pattern :Property pattern...): the patterns of what the type holds, then of each property.
(defn %match-type-parts [pattern] :returns Any
  (cons (second (%assume (or Seq nil) pattern)) (%match-property-patterns pattern)))

(defn %match-property-names [pattern]
  (map first (%assume (or Seq nil) (%match-property-pairs pattern))))

(defn %match-property-patterns [pattern]
  (map second (%assume (or Seq nil) (%match-property-pairs pattern))))

(defn %match-property-pairs [pattern] :returns Any
  (let [pairs (fn [items] (if (empty? (%assume (or Seq nil) items)) '() (cons (list (first (%assume (or Seq nil) items)) (second (%assume (or Seq nil) items))) (pairs (rest (rest (%assume (or Seq nil) items)))))))]
    (pairs (rest (rest (%assume (or Seq nil) pattern))))))

(defn %match-distinct [names] :returns Any
  (when-let [twice (%union-first-duplicate names)]
    (%union-fail "match" (str "duplicate field name: " twice)))
  names)

; Patterns that are written as others.
(defpattern cons [head tail] `(%cons ~head ~tail))

(defpattern number [p] `(? number? ~p))

(defpattern integer [p] `(? integer? ~p))

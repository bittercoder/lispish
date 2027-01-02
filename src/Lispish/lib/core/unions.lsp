(needs binding collections strings assume)

;  A union is a type that is exactly one of its cases, each a record. These say which union each case's record belongs to,
; so that match can check that every case is dealt with. They are filled in as the code that defunion expands to is run.
; A case is found through the name it has where it is used (see record-of), so unions in different modules stay apart,
; whatever they or their cases are called.

; the number of a case's record type -> ("union" module union-name cases), each case a list of its name and fields
(def %union-of (mutable-dict))

; "module/union-name" -> the number and name of each of its cases' records
(def %union-cases (mutable-dict))

; the numbers of the record types that are no longer records to match, as their union is now one of .NET types
(def %union-retired (mutable-dict))

(defn %union-key [name] (str (calling-module) "/" name))

; The union that a case of the name, as seen from here, belongs to, or nil.
(defn %union-owner [case-name] :returns Any
  (?? (when-let [record (record-of (symbol (str case-name)))]
        (when-let [union (get %union-of (first record))]
          (nth 2 union)))
      (%noted-union (str case-name))))

; Forgets the cases of an earlier union of the key, which a new one replaces.
(defn %union-forget [key] :returns Any
  (doseq [c (get %union-cases key)]
    (.Remove %union-of (first (%assume (or Seq nil) c))))
  (.Remove %union-cases key))

; Stops the cases of a union of records being records, when a union of .NET types replaces it.
(defn %union-retire [key] :returns Any
  (doseq [c (get %union-cases key)]
    (put! %union-retired (first (%assume (or Seq nil) c)) true)
    (forget-record (%assume String (second (%assume (or Seq nil) c)))))
  (%union-forget key))

; Records a union of records, once they are defined, from the test of each case.
(defn %union-made [home name tests]
  (let [records (map record-of (%assume (or Seq nil) tests))
        union (list "union" home name (map rest records))
        key (str home "/" name)]
    (%union-forget key)
    (put! %union-cases key (map (fn [r] (take 2 r)) records))
    (doseq [r records]
      (put! %union-of (first r) union))))

(defn %union-fail [who message] (raise-error (str who ": " message)))

; "a", "a and b", "a, b and c"
(defn %union-names [names]
  (if (< (count (%assume (or Seq nil) names)) 2)
      (join names)
      (str (join ", " (take (- (count (%assume (or Seq nil) names)) 1) (%assume (or Seq nil) names))) " and " (last (%assume (or Seq nil) names)))))

; The first name that comes again after it, or nil.
(defn %union-first-duplicate [names] :returns Any
  (cond (empty? (%assume (or Seq nil) names)) nil
        (any? (fn [m] (equals m (first (%assume (or Seq nil) names)))) (rest (%assume (or Seq nil) names))) (first (%assume (or Seq nil) names))
        :else (%union-first-duplicate (rest (%assume (or Seq nil) names)))))

; A clause of a union starts with a keyword, which lispish check also reads.
(defn %union-check-clause [clause] :returns Any
  (when (and (list? clause) (not (empty? clause)) (keyword? (first clause))
             (not (equals (first clause) :members)) (not (equals (first clause) :meta)))
    (%old-option clause "defunion")
    (%unknown-word (first clause) "Unknown clause"
                   (str "defunion: unknown clause " (pr-str (first clause)))
                   (str "defunion has no " (pr-str (first clause)) " clause") '(":members" ":meta") "clauses")))

; (name :type T), and any options after the type.
(defn %union-typed-field? [f]
  (and (list? f) (>= (count f) 3) (odd? (count f)) (symbol? (first f)) (equals (second f) :type)))

(defn %union-field-name [f] (str (if (symbol? f) f (first (%assume (or Seq nil) f)))))

; The names of each case, and of its fields, are checked as defunion reads them.
(defn %union-check-case [c seen] :returns Any
  (unless (and (list? c) (not (empty? c)) (symbol? (first c)))
    (%union-fail "defunion" (str "expected (case field...), got " (pr-str c))))
  (let [fields (rest (%assume (or Seq nil) c))]
    (doseq [f fields]
      (unless (or (symbol? f) (%union-typed-field? f))
        (%union-fail "defunion" (str "field names must be symbols, got " (pr-str f)))))
    (when-let [twice (%union-first-duplicate (map %union-field-name fields))]
      (%union-fail "defunion" (str "duplicate field: " twice)))
    (when (any? (fn [s] (equals s (str (first (%assume (or Seq nil) c))))) (%assume (or Seq nil) seen))
      (%union-fail "defunion" (str "duplicate case: " (str (first (%assume (or Seq nil) c))))))))

;  A union of several cases has a test called name?, and so does each case. So a union's name and another's case cannot
; be the same, or the second test would replace the first.
(defn %union-check-name [name] :returns Any
  (let [owner (%union-owner name)]
    (when (and (some? owner) (not (equals owner (str name))))
      (%union-fail "defunion" (str name " is already a case of " owner)))))

(defn %union-check-cases [name cases seen] :returns Any
  (unless (empty? (%assume (or Seq nil) cases))
    (let [c (first (%assume (or Seq nil) cases))]
      (%union-check-case c seen)
      (let [owner (%union-owner (first (%assume (or Seq nil) c)))]
        (when (and (some? owner) (not (equals owner (str name))))
          (%union-fail "defunion" (str (first (%assume (or Seq nil) c)) " is already a case of " owner))))
      (when (and (not (equals (str (first (%assume (or Seq nil) c))) (str name)))
                 (or (some? (get %union-cases (%union-key (first (%assume (or Seq nil) c)))))
                     (%noted-union? (str (first (%assume (or Seq nil) c))))))
        (%union-fail "defunion" (str (first (%assume (or Seq nil) c)) " is already the name of a union")))
      (%union-check-cases name (rest (%assume (or Seq nil) cases)) (cons (str (first (%assume (or Seq nil) c))) (%assume (or Seq nil) seen))))))

; (defunion name (case field...)...) defines a record for each case, as (defrecord case [field...]) would, and name? to
; test for a value of any of them. match takes such a value apart.
(defmacro defunion [name & written]
  "Defines a record for each case, as defrecord would, and name? to test for a value of any of them. match takes such a value apart. (:members ...) gives every case its methods, and a case of a generic union may end :as with the instance that it makes."
  (unless (symbol? name)
    (%union-fail "defunion" (str "expected a symbol to name the union, got " (pr-str name))))
  ; Name<A,B> is Name, and a field of a variable's type takes anything when it runs.
  (let [as-written name
        written-cases (filter (fn [c] (and (list? c) (not (empty? c)) (symbol? (first c))))
                              written)
        generic (%union-generics name written (calling-module))
        name (first (%assume (or Seq nil) generic))
        written (second (%assume (or Seq nil) generic))]
    (let [struct? (equals (first (%assume (or Seq nil) written)) :struct)
          rest-written (if struct? (rest (%assume (or Seq nil) written)) written)
          members? (fn [c] (and (list? c) (not (empty? c)) (equals (first c) :members)))
          members (filter members? (%assume (or Seq nil) rest-written))
          said (filter %meta-clause? (%assume (or Seq nil) rest-written))
          cases (filter (fn [c] (not (%assume Boolean (or (members? c) (%meta-clause? c))))) (%assume (or Seq nil) rest-written))]
      (doseq [c cases] (%union-check-clause c))
      (when (string? (first cases))
        (raise-error "defunion takes no doc string"
                     :title "No place for a doc string" :label "a union's name is followed by its cases"
                     :hint "Remove the string, and write what it says in a comment above the defunion."))
      (when (empty? cases)
        (%union-fail "defunion" (str name " needs at least one case")))
      (when (any? keyword? cases)
        (%union-fail "defunion" ":struct is written first, straight after the name"))
      (when (> (count members) 1)
        (%union-fail "defunion" "write the members of the union once, in one (:members ...)"))
      (cond (every? symbol? cases)
            ; The old cases' names can be types again, such as long, so they stop being records, but only when this is run.
            `(do ~@(if (empty? said) '() (raise-error "defunion: only a union of records takes (:meta ...)"
                                                      :title "Wrong place for metadata" :label "a union of .NET types takes no metadata"
                                                      :hint "Remove the (:meta ...), or write each case with its fields."))
               (%union-retire ~(%union-key name))
               (defunion-types ~name ~@(if struct? '(:struct) '()) ~@cases ~@members))
            struct?
            (raise-error "defunion: a union of records does not take :struct"
                         :title "Wrong place for :struct" :label "this union's cases are records, which share a base class"
                         :hint "Remove :struct. A union of .NET types can be a struct, as in (defunion Id :struct long string).")
            (any? symbol? cases)
            (%union-fail "defunion"
                         (str "cannot mix cases with fields and .NET types: write (" (first (filter symbol? cases))
                              ") for a case with no fields"))
            :else (%union-define-records name cases said members
                                         as-written (map %union-case-without-meta written-cases))))))

(defn %meta-clause? [x] (and (list? x) (not (empty? x)) (equals (first x) :meta)))

;  name? of the union would replace the test of a case of the same name, and then call itself. A lone case needs no other
; test, as it is the whole union.
(defn %union-define-records [name written said members as-written declared] :returns Any
  (when (any? (fn [m] (and (list? m) (not (empty? m)) (equals (first m) 'static))) (mapcat rest (%assume (or Seq nil) members)))
    (raise-error "defunion: a union of records takes no statics"
                 :title "No place for a static" :label "these members go to each case's record"
                 :hint "Write a function beside the union instead, as in (defn unit-shape [] (circle 1))."))
  (doseq [c written]
    (unless (list? c)
      (raise-error (str "defunion: expected (case field...), got " (pr-str c))
                   :title "Not a case" :label "each case is a list"
                   :hint "Write each case as its name and its fields in parentheses, as in (circle radius).")))
  (%union-records name (map %union-case-without-meta (%assume (or Seq nil) written))
                  (map (fn [c] (if (list? c) (filter %meta-clause? c) '())) (%assume (or Seq nil) written)) said members
                  as-written declared))

(defn %union-case-without-meta [c] :returns Any
  (if (and (list? c) (any? %meta-clause? c))
      (apply list (filter (fn [part] (not (%meta-clause? part))) c))
      c))

(defn %union-records [name cases case-meta said members as-written declared] :returns Any
  (when (and (> (count (%assume (or Seq nil) cases)) 1) (any? (fn [c] (equals (str (first (%assume (or Seq nil) c))) (str name))) (%assume (or Seq nil) cases)))
    (%union-fail "defunion" (str name " is the name of the union, so it can only name a case that is the only one")))
  (%union-check-name name)
  (%union-check-cases name cases '())
  (let [x (gensym "x")]
    `(do ~@(if (equals (str (first (%assume (or Seq nil) (first (%assume (or Seq nil) cases))))) (str name))
               '()
               (list `(%union-declare ~(calling-module) ~(str name))))
       ~@(map (fn [c meta i]
                `(defrecord ~(first (%assume (or Seq nil) c))
                   ~@(map (fn [clause] `(:meta :case ~@(rest (%assume (or Seq nil) clause)))) (%assume (or Seq nil) meta))
                   ~@(if (= i 0) (map (fn [clause] `(:meta :union ~name ~@(rest (%assume (or Seq nil) clause)))) (%assume (or Seq nil) said)) '())
                   ~@(if (empty? (%assume (or Seq nil) members)) '() '((:meta :later)))
                   [~@(rest c)]
                   ~@members))
              (%assume (or Seq nil) cases) (%assume (or Seq nil) case-meta) (range (count (%assume (or Seq nil) cases))))
       ~@(if (equals (str (first (%assume (or Seq nil) (first (%assume (or Seq nil) cases))))) (str name))
             '()
             (list `(defn ~(symbol (str name "?")) [~x]
                      (or ~@(map (fn [c] `(~(symbol (str (first (%assume (or Seq nil) c)) "?")) ~x)) (%assume (or Seq nil) cases))))))
       ~@(if (equals (str (first (%assume (or Seq nil) (first (%assume (or Seq nil) cases))))) (str name))
             '()
             (list `(%union-type ~(str name) ~@(map (fn [c] (symbol (str (first (%assume (or Seq nil) c)) "?"))) (%assume (or Seq nil) cases)))))
       (%union-made ~(calling-module) ~(str name) (list ~@(map (fn [c] (symbol (str (first (%assume (or Seq nil) c)) "?"))) (%assume (or Seq nil) cases))))
       (%union-def (quote ~as-written) (quote ~declared) ~@(map (fn [c] (symbol (str (first (%assume (or Seq nil) c)) "?"))) (%assume (or Seq nil) cases)))
       ~@(if (empty? (%assume (or Seq nil) members))
             '()
             (list `(%union-members ~@(map (fn [c] (symbol (str (first (%assume (or Seq nil) c)) "?"))) (%assume (or Seq nil) cases)))))
       '~name)))

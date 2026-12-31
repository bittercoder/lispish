(needs patterns)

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
      (filter %match-shallow? (%match-alternatives (first clause)))))

; Whether a clause fits anything at all that gets to it.
(defn %match-catch-all? [clause]
  (or (%match-else? clause)
      (and (not (%match-guarded? clause)) (any? symbol? (%match-alternatives (first clause))))))

;  Whether rows of patterns (each a list of n) cover every value: a name takes any, a case takes only itself, and the
; fields of a case are looked at as further columns. Types and constants cannot be counted, so only a name covers them.
(defn %match-rows [rows]
  (apply concat
         (map (fn [row]
                (if (and (not (empty? row)) (%match-or? (first row)))
                    (%match-rows (map (fn [alt] (cons alt (rest row))) (rest (first row))))
                    (list row)))
              rows)))

; The constructor that a pattern stands for, as a list of its family, its name and its arguments, or nil if it is not one.
; The families that can be told to be covered are a union's cases, true and false, an empty or a non-empty sequence, and the
; one case that a record is.
(defn %match-ctor [pattern]
  (cond (equals pattern true) (list "bool" "true" '())
        (equals pattern false) (list "bool" "false" '())
        (equals (%match-head pattern) "%empty") (list "list" "empty" '())
        (equals (%match-head pattern) "%cons") (list "list" "cons" (rest pattern))
        ; The name is the record's own, which the pattern may write another way, as alias/name.
        (some? (%match-record-of pattern))
        (let [record (%match-record-of pattern)]
          (list (?? (%match-union-of record) (list "record" (second record) (rest (rest record))))
                (second record)
                (rest pattern)))
        :else nil))

; The constructors of a family, each a list of its name and what it holds.
(defn %match-family [family]
  (cond (equals family "bool") (list (list "true") (list "false"))
        (equals family "list") (list (list "empty") (list "cons" 'head 'tail))
        (equals (first family) "record") (list (cons (second family) (nth 2 family)))
        :else (nth 3 family)))

(defn %match-exhaustive? [rows n]
  (if (= n 0)
      (not (empty? rows))
      (let [rows (%match-rows rows)
            ctors (filter (fn [c] (some? c)) (map (fn [r] (%match-ctor (first r))) rows))]
        (if (empty? ctors)
            (%match-exhaustive? (map rest (filter (fn [r] (symbol? (first r))) rows)) (- n 1))
            (every? (fn [c] (%match-case-exhaustive? c rows n)) (%match-family (first (first ctors))))))))

; Whether the rows cover the case c, a list of its name and fields, in their first column.
(defn %match-case-exhaustive? [c rows n]
  (%match-exhaustive?
   (apply concat
          (map (fn [r]
                 (let [ctor (%match-ctor (first r))]
                   (cond (symbol? (first r)) (list (append (map (fn [_] '_) (rest c)) (rest r)))
                         (and (some? ctor) (equals (second ctor) (first c))) (list (append (nth 2 ctor) (rest r)))
                         :else '())))
               (%match-rows rows)))
   (+ (count (rest c)) (- n 1))))

; How a missing constructor is written.
(defn %match-ctor-name [family c]
  (cond (not (equals family "list")) (first c)
        (equals (first c) "empty") "(list)"
        :else "(list _ & _)"))

; The families that are not a union's, which only a match that tells the cases apart has to cover: true and false, and
; an empty and a non-empty sequence. One clause of them is only taking a value apart, and throws if it does not fit.
(defn %match-check-families [alternatives rows catch-all?]
  (let [ctors (filter (fn [c] (some? c)) (map %match-ctor alternatives))]
    (doseq [family (list "bool" "list")]
      (when (and (not catch-all?)
                 (>= (count (filter (fn [c] (equals (first c) family)) ctors)) 2))
        (let [missing (map (fn [c] (%match-ctor-name family c))
                           (filter (fn [c] (not (%match-case-exhaustive? c rows 1))) (%match-family family)))]
          (unless (empty? missing)
            (%match-incomplete missing missing)))))))

; The cases of a union that is made of records, checked against what defunion recorded.
(defn %match-check-records [records covering rows catch-all?]
  (let [infos (map %match-case records)
        union (first (first infos))]
    (doseq [pair (map list records infos)]
      (unless (equals (first (second pair)) union)
        (%union-fail "match" (str (first (first records)) " is a case of " (nth 2 union) ", but "
                                  (first (first pair)) " is a case of " (nth 2 (first (second pair)))))))
    (when-let [twice (%union-first-duplicate (map (fn [p] (second (%match-record-of p))) covering))]
      (%union-fail "match" (str twice " is matched twice")))
    (let [cases (filter (fn [c] (not (%match-case-exhaustive? c rows 1))) (nth 3 union))]
      (when (and (not catch-all?) (not (empty? cases)))
        (%match-incomplete (map first cases)
                           (map (fn [c] (str "(" (join " " (cons (first c) (rest c))) ")")) cases))))))

; A match that leaves cases out, with the pattern of a clause for each of them.
(defn %match-incomplete [missing patterns]
  (raise-error (str "match: not exhaustive, missing " (%union-names missing))
               :title "Match does not cover every case"
               :label (str "nothing here fits " (%union-names missing))
               :hint (str "Add a clause for " (join " and " patterns) ", or :else with a result for the rest.")))

; Checks the clauses, against the unions that defunion has made where their patterns are of those.
(defn %match-check [clauses]
  (when (and (any? %match-else? clauses) (not (%match-else? (last clauses))))
    (%union-fail "match" ":else must be the last clause"))
  (let [patterns (filter (fn [p] (not (equals p :else))) (map first clauses))]
    (doseq [pattern patterns] (%match-names pattern))
    (let [alternatives (apply concat (map %match-alternatives patterns))
          covering (apply concat (map %match-covering clauses))
          catch-all? (any? %match-catch-all? clauses)]
      (let [records (filter %match-union-case? alternatives)
            types (filter %match-type? alternatives)]
        (when (and (not (empty? records)) (or (not (empty? types)) (any? (fn [p] (equals p nil)) alternatives)))
          (%union-fail "match" (str (if (empty? types) "nil" (first (first types))) " is not a case of "
                                    (nth 2 (first (%match-info (first records)))))))
        (when-let [twice (%union-first-duplicate (map (fn [p] (str (first p))) (filter %match-type? covering)))]
          (%union-fail "match" (str twice " is matched twice")))
        (unless (empty? records)
          (%match-check-records records (filter %match-union-case? covering) (%match-unguarded-rows clauses) catch-all?))
        (%match-check-families alternatives (%match-unguarded-rows clauses) catch-all?)))))

; The patterns of the clauses that fit by their pattern alone, as rows of one.
(defn %match-unguarded-rows [clauses]
  (map (fn [c] (list (first c))) (filter (fn [c] (not (or (%match-else? c) (%match-guarded? c)))) clauses)))

; Code that checks that the types cover the cases of the union that is matched, if it is one.
(defn %match-covered [value types]
  (let [missing (gensym "missing")]
    `(let [~missing (union-missing ~value (list ~@(map (fn [p] `(typeof ~(first p))) types)))]
       (unless (empty? ~missing)
         (%match-incomplete ~missing (map (fn [name#] (str "(" name# " x)")) ~missing))))))

(needs binding collections strings)

; A union is a type that is exactly one of its cases, each a record. These say what each union and case is, so that match
; can check that every case is dealt with, and read the fields of each. They are filled in as defunion is expanded, so
; that what follows it in the same file already knows. A case is known by its name alone, so no two unions share one.
(define %union-cases (mutable-dict))

; the name of a union -> its cases, each a list of the case's name and fields
(define %case-unions (mutable-dict))

; the name of a case -> a list of its union's name and the case's fields

; Forgets the cases of an earlier union of the name, which a new one of that name replaces.
(define (%union-forget name)
  (doseq (c (get %union-cases (str name)))
    (.Remove %case-unions (first c)))
  (.Remove %union-cases (str name)))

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

; A union of several cases has a test called name?, and so does each case. So a union's name and another's case cannot
; be the same, or the second test would replace the first.
(define (%union-check-name name)
  (let (owner (get %case-unions (str name)))
    (when (and owner (not (equals (first owner) (str name))))
      (%union-fail "defunion" (str name " is already a case of " (first owner))))))

(define (%union-check-cases name cases seen)
  (unless (empty? cases)
    (let (c (first cases))
      (%union-check-case c seen)
      (let (owner (get %case-unions (str (first c))))
        (when (and owner (not (equals (first owner) (str name))))
          (%union-fail "defunion" (str (first c) " is already a case of " (first owner)))))
      (when (and (not (equals (str (first c)) (str name))) (get %union-cases (str (first c))))
        (%union-fail "defunion" (str (first c) " is already the name of a union")))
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
          (let (old (map first (get %union-cases (str name))))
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

;  name? of the union would replace the test of a case of the same name, and then call itself. A lone case needs no other
; test, as it is the whole union.
(define (%union-define-records name cases)
  (when (and (> (count cases) 1) (some (lambda (c) (equals (str (first c)) (str name))) cases))
    (%union-fail "defunion" (str name " is the name of the union, so it can only name a case that is the only one")))
  (%union-check-name name)
  (%union-check-cases name cases '())
  (%union-forget name)
  (put! %union-cases (str name) (map (lambda (c) (map str c)) cases))
  (doseq (c cases)
    (put! %case-unions (str (first c)) (cons (str name) (map str (rest c)))))
  (let (x (gensym "x"))
    `(do ,@(map (lambda (c) `(defrecord ,(first c) ,(rest c))) cases)
       ,@(if (equals (str (first (first cases))) (str name))
             '()
             (list `(define (,(symbol (str name "?")) ,x)
                      (or ,@(map (lambda (c) `(,(symbol (str (first c) "?")) ,x)) cases)))))
       ',name)))

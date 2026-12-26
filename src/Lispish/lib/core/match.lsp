(needs match-check)

; Code that evaluates to what the pattern's test says of the value v: the code of k, given the names bound so far as a list
; of (name value) pairs, if it fits, or the fail code if not. A value is only ever read into a variable of its own, and the
; names are bound at the end, so that a name cannot hide a function that a later test of the pattern calls.
(define (%match-test pattern v bound k fail)
  (cond (symbol? pattern) (k (if (equals (str pattern) "_") bound (cons (list pattern v) bound)))
        (equals pattern nil) `(if (nil? (union-value ,v)) ,(k bound) ,fail)
        (%match-constant? pattern) `(if (equals ,v ,pattern) ,(k bound) ,fail)
        (%match-core? pattern) (%match-test-core pattern v bound k fail)
        (%match-record? pattern)
        (let (info (%match-info pattern)
              parts (map (lambda (_) (gensym "part")) (rest pattern)))
          `(if (,(symbol (str (first pattern) "?")) ,v)
               (let (,@(apply concat (map (lambda (part field) (list part `(,(symbol (str (first pattern) "-" field)) ,v)))
                                          parts (rest info))))
                 ,(%match-test-all (rest pattern) parts bound k fail))
               ,fail))
        :else (let (held (gensym "held"))
                `(if (instance? (typeof ,(first pattern)) (union-value ,v))
                     (let (,held (as ,(first pattern) (union-value ,v)))
                       ,(%match-test-properties pattern held bound k fail))
                     ,fail))))

;  The patterns that the compiler knows. The others are rewritten to these before it sees them.
(define (%match-test-core pattern v bound k fail)
  (let (head (%match-head pattern))
    (cond (equals head "or") (%match-test-or pattern v bound k fail)
          (equals head "and")
          (%match-test-all (rest pattern) (map (lambda (_) v) (rest pattern)) bound k fail)
          (equals head "not")
          `(if ,(%match-test (second pattern) v '() (lambda (_) false) true) ,(k bound) ,fail)
          (equals head "?") `(if (,(second pattern) ,v) ,(k bound) ,fail)
          (equals head "==") `(if (equals ,v ,(second pattern)) ,(k bound) ,fail)
          (equals head "app")
          (let (applied (gensym "applied"))
            `(let (,applied (,(second pattern) ,v)) ,(%match-test (nth 2 pattern) applied bound k fail)))
          (equals head "dict")
          `(if (%match-dict? ,v) ,(%match-test-entries (%match-dict-pairs pattern) v bound k fail) ,fail)
          (equals head "%empty") `(if (and (%match-seq? ,v) (empty? ,v)) ,(k bound) ,fail)
          :else
          (let (item (gensym "item")
                more (gensym "more"))
            `(if (and (%match-seq? ,v) (not (empty? ,v)))
                 (let (,item (first ,v)
                       ,more (rest ,v))
                   ,(%match-test-all (rest pattern) (list item more) bound k fail))
                 ,fail)))))

; The value of each key of a dict pattern has to be there and fit the pattern that comes with the key.
(define (%match-test-entries pairs v bound k fail)
  (if (empty? pairs)
      (k bound)
      (let (key (first (first pairs))
            entry (gensym "entry"))
        `(if (has? ,v ,key)
             (let (,entry (get ,v ,key))
               ,(%match-test (second (first pairs)) entry bound
                             (lambda (b) (%match-test-entries (rest pairs) v b k fail))
                             fail))
             ,fail))))

; Whether a value is a sequence that a list pattern can take apart, which a string and a dictionary are not.
(define (%match-seq? v)
  (and (not (string? v)) (or (instance? (typeof Lispish.ISequence) v) (instance? (typeof System.Collections.IEnumerable) v))
       (not (instance? (typeof System.Collections.IDictionary) v))))

(define (%match-dict? v) (instance? (typeof System.Collections.IDictionary) v))

;  The type's own pattern is tested on what the value is as that type, then each property's on what it reads.
(define (%match-test-properties pattern held bound k fail)
  (let (props (%match-property-pairs pattern)
        parts (map (lambda (_) (gensym "prop")) props))
    `(let (,@(apply concat (map (lambda (part prop)
                                  (list part `(,(symbol (str "." (.Substring (str (first prop)) 1))) ,held)))
                                parts props)))
       ,(%match-test-all (cons (second pattern) (map second props)) (cons held parts) bound k fail))))

(define (%match-test-all patterns vs bound k fail)
  (if (empty? patterns)
      (k bound)
      (%match-test (first patterns) (first vs) bound
                   (lambda (b) (%match-test-all (rest patterns) (rest vs) b k fail))
                   fail)))

; The alternatives of an or each go to one function of the names that they bind, which holds the code that follows.
(define (%match-test-or pattern v bound k fail)
  (let (names (%match-names pattern)
        params (map (lambda (n) (gensym "alt")) names)
        done (gensym "done")
        attempt (lambda (alternatives)
                  (let (alternative (first alternatives)
                        rest-alternatives (rest alternatives)
                        pass (lambda (b)
                               `(,done ,@(map (lambda (n) (second (first (filter (lambda (pair) (equals (str (first pair)) n)) b))))
                                              names))))
                    (if (empty? rest-alternatives)
                        (%match-test alternative v '() pass fail)
                        (let (next (gensym "next"))
                          `(let (,next (lambda () ,(attempt rest-alternatives)))
                             ,(%match-test alternative v '() pass `(,next))))))))
    `(let (,done (lambda (,@params) ,(k (append (map (lambda (n p) (list (symbol n) p)) names params) bound))))
       ,(attempt (rest pattern)))))

; The code of a clause, which falls to the code of the clauses after it where its pattern or its guard does not fit.
; Where async? is true, something in the clauses awaits, so what is made of a function is an async function, which is
; awaited where it is called, as an await cannot be in a function that is not.
(define (%match-clause-code clause v after async?)
  (let (flat? (and (not (%match-guarded? clause)) (not (%match-or? (first clause))) (%match-shallow? (first clause)))
        fail (gensym "fail")
        function (if async? `async-lambda 'lambda)
        call (lambda (code) (if async? `(await ,code) code))
        code (lambda (fail-code)
               (%match-test (first clause) v '()
                            (lambda (bound)
                              (let (result (call `((,function (,@(map first bound)) ,(second clause)) ,@(map second bound))))
                                (if (%match-guarded? clause)
                                    `(if ,(call `((,function (,@(map first bound)) ,(first (nth 2 clause))) ,@(map second bound)))
                                         ,result
                                         ,fail-code)
                                    result)))
                            fail-code)))
    (if flat?
        (code after)
        `(let (,fail (,function () ,after)) ,(code (call `(,fail)))))))

(define (%match-nothing value)
  (let (message (str "match: no clause matches " (pr-str value)))
    (raise-error message
                 :title "No clause fits the value"
                 :label (str "no pattern here fits " (pr-str value))
                 :hint "Add a clause for it, or :else with a result for any other value, as in (match x 1 :one :else :other)."
                 :exception (new NoMatchingClause message value))))

; Code that evaluates to the clauses' choice.
(define (%match-build value clauses async?)
  (if (empty? clauses)
      `(%match-nothing ,value)
      (let (clause (first clauses))
        (if (%match-else? clause)
            (second clause)
            (%match-clause-code clause value (%match-build value (rest clauses) async?) async?)))))

(defmacro match (x & clauses)
  "Looks at the shape of a value and gives the result of the first clause whose pattern fits it, naming its parts as it does. With no clause that fits, and no :else, it throws NoMatchingClause."
  (let (parsed (apply list (map (lambda (c) (cons (%match-expand (first c)) (rest c))) (%match-clauses clauses))))
    (%match-check parsed)
    (let (value (gensym "match")
          types (filter %match-type? (apply concat (map %match-covering parsed))))
      `(let (,value ,x)
         ,@(if (and (not (empty? types)) (not (some %match-catch-all? parsed))) (list (%match-covered value types)) '())
         ,(%match-build value parsed (awaits? `(do ,@(map second parsed) ,@(apply concat (map (lambda (c) (nth 2 c)) parsed)))))))))

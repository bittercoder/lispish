(needs flow collections sequences strings binding errors types)

; The flow and pipeline forms. Each reads its clauses when it is expanded, so a slip in the form is reported with the
; line it is on, and expands into a call that builds the graph map when it is evaluated. Nothing is started. See the
; page on flows and pipelines (site/flows.md) for the forms.

; ---- reading mistakes

; "flow g (file:12): detail"
(define (%flowm-fail name loc detail)
  (raise-error (str "flow" (if name (str " " name) "") (if loc (str " (" loc ")") "") ": " detail)))

(define %flowm-clause-help
  "a clause is (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}), (pipeline source step...) or (id descriptor [:in ref...])")

(define %flowm-node-help "(id descriptor-form [:in ref...])")

; ---- ids

(define %flowm-reserved '(defaults on-error flow pipeline))

; The id a name gives: the last part of a qualified name, without the dot of a method.
(define (%flow-symbol-id sym)
  (let (text (str sym)
        slash (.LastIndexOf text "/")
        tail (if (and (>= slash 0) (< (+ slash 1) (.Length text))) (.Substring text (+ slash 1)) text))
    (symbol (if (and (> (.Length tail) 1) (.StartsWith tail ".")) (.Substring tail 1) tail))))

(define (%flowm-numbered base n) (symbol (str base "-" n)))

; The first of base, base-2, base-3 ... that is not in the map taken.
(define (%flowm-fresh base taken)
  (if (has? taken base)
      (%flowm-fresh-from base 2 taken)
      base))

(define (%flowm-fresh-from base n taken)
  (if (has? taken (%flowm-numbered base n))
      (%flowm-fresh-from base (+ n 1) taken)
      (%flowm-numbered base n)))

(define (%flowm-take taken id) (assoc taken id true))

; ---- steps of a pipeline

; The word after the slash of ch/map or flow/map, or nil if the head is not one of those.
(define (%flowm-step-op head)
  (if (symbol? head)
      (let (text (str head))
        (cond (.StartsWith text "ch/") (.Substring text 3)
              (.StartsWith text "flow/") (.Substring text 5)
              :else nil))
      nil))

; Splits the options of a step at the :id the user may have written: (id-or-nil options-without-it).
(define (%flowm-take-id name loc opts)
  (cond (empty? opts) (list nil '())
        (empty? (rest opts)) (list nil opts)
        :else
        (let (more (%flowm-take-id name loc (drop 2 opts)))
          (if (equals (first opts) :id)
              (if (symbol? (second opts))
                  (list (second opts) (second more))
                  (%flowm-fail name loc ":id in a step needs a symbol, the id of the node"))
              (list (first more) (cons (first opts) (cons (second opts) (second more))))))))

; A step of a pipeline, read: a map of
; :desc the descriptor form, flow/ spelled, without an :id option
; :explicit the id the user gave, or nil
; :base the id the function gives, or the name of the operation
; :loc, :form
(define (%flowm-read-step name step kinds)
  (let (loc (form-loc step))
    (unless (and (list? step) (not (empty? step)))
      (%flowm-fail name loc (str "a pipeline step is a call such as (ch/map f), got " (pr-str step))))
    (let (op (%flowm-step-op (first step))
          entry (if op (flow/stage (%flow-kw op)) nil))
      (when (nil? entry)
        (%flowm-fail name loc
                     (str "a pipeline step is a call of a ch/ or flow/ stage, got " (pr-str step)
                          (if op
                              (str "; the stages are "
                                   (join " " (sort (lambda (a b) (< (System.String:CompareOrdinal a b) 0))
                                                   (map (lambda (e) (%flow-kw-name (get e :op))) (vals (flow/stages))))))
                              ""))))
      (unless (some (lambda (k) (equals k (get entry :kind))) kinds)
        (%flowm-fail name loc
                     (str op " cannot be a step of a pipeline, which is a line with one input and one output; use flow to branch")))
      (when (or (< (%flow-count (rest step)) (%flow-count (get entry :args))) (some keyword? (take (%flow-count (get entry :args)) (rest step))))
        (%flowm-fail name loc (str op " needs " (%flow-count (get entry :args)) " argument(s) before its options: " (join " " (get entry :args)) ", got " (pr-str step))))
      (let (args (rest step)
            n (%flow-count (get entry :args))
            positional (take n args)
            taken-id (%flowm-take-id name loc (drop n args))
            fn-index (if (get entry :fn-arg) (%flowm-index-of (get entry :args) (get entry :fn-arg)) nil)
            fn-form (if (and fn-index (< fn-index (%flow-count positional))) (nth fn-index positional) nil))
        (hash-map :desc (cons (symbol (str "flow/" op)) (concat positional (second taken-id)))
                  :explicit (first taken-id)
                  :base (if (symbol? fn-form) (%flow-symbol-id fn-form) (symbol op))
                  :loc loc :form (cons (symbol (str "flow/" op)) (concat positional (second taken-id))))))))

(define (%flowm-index-of xs x)
  (let (go (lambda (go i ys) (cond (empty? ys) nil (equals (first ys) x) i :else (go go (+ i 1) (rest ys)))))
    (go go 0 xs)))

; The source of a pipeline, read like a step. A call of flow/source or ch/source is the node itself; anything else is
; the expression it reads.
(define (%flowm-read-source name form)
  (if (and (list? form) (not (empty? form)) (equals (%flowm-step-op (first form)) "source"))
      (%flowm-read-step name form '(:source))
      (hash-map :desc `(flow/source ,form) :explicit nil
                :base (if (symbol? form) (%flow-symbol-id form) 'source)
                :loc (form-loc form) :form `(flow/source ,form))))

; The steps of a pipeline clause, as a list of read steps, the first being the source unless the pipeline starts from an
; :in reference. Gives (start-ref steps).
(define (%flowm-read-pipeline name clause)
  (let (loc (form-loc clause)
        body (rest clause))
    (cond (empty? body)
          (%flowm-fail name loc "pipeline needs a source: (pipeline source step...), or (pipeline :in ref step...) in a flow")
          (equals (first body) :in)
          (do
            (when (or (empty? (rest body)) (empty? (rest (rest body))))
              (%flowm-fail name loc "pipeline :in needs a reference and then at least one step: (pipeline :in ref step...)"))
            (list (second body)
                  (map (lambda (step) (%flowm-read-step name step '(:stage :sink))) (drop 2 body))))
          :else
          (list nil
                (cons (%flowm-read-source name (first body))
                      (map (lambda (step) (%flowm-read-step name step '(:stage :sink))) (rest body)))))))

; ---- clauses

(define (%flowm-head-name clause)
  (if (and (list? clause) (not (empty? clause)) (symbol? (first clause))) (str (first clause)) nil))

; The kind of a clause, with a complaint when it cannot be one.
(define (%flowm-kind name clause)
  (let (loc (form-loc clause))
    (cond (not (and (list? clause) (not (empty? clause))))
          (%flowm-fail name loc (str "unknown clause " (pr-str clause) ": " %flowm-clause-help))
          (equals (first clause) :inputs) :open
          (equals (first clause) :outputs) :open
          (not (symbol? (first clause)))
          (%flowm-fail name loc (str "unknown clause " (pr-str clause) ": " %flowm-clause-help))
          (equals (%flowm-head-name clause) "defaults") :defaults
          (equals (%flowm-head-name clause) "on-error") :on-error
          (equals (%flowm-head-name clause) "pipeline") :pipeline
          :else :node)))

; A node clause may have a docstring between its id and its descriptor: (id "what it does" descriptor :in ref...). It is one
; only if a descriptor follows it, so that (id "x") stays a descriptor that is a string, which is reported as such.
(define (%flowm-has-doc? clause)
  (and (> (%flow-count clause) 2) (string? (second clause))))

(define (%flowm-node-doc clause) (if (%flowm-has-doc? clause) (second clause) nil))

; The clause as (id descriptor :in ref...), without the docstring.
(define (%flowm-undocumented clause)
  (if (%flowm-has-doc? clause) (cons (first clause) (drop 2 clause)) clause))

(define (%flowm-check-node name clause)
  (let (malformed (lambda (detail) (%flowm-fail name (form-loc clause) (str "malformed node clause " (pr-str clause) ": " detail)))
        body (%flowm-undocumented clause))
    (when (< (%flow-count body) 2)
      (malformed (str "expected " %flowm-node-help)))
    (when (and (= (%flow-count body) 2) (string? (second body)))
      (malformed (str "this is only words, so the node has no descriptor. Write the descriptor after the docstring, as in "
                      %flowm-node-help)))
    (when (> (%flow-count body) 2)
      (unless (equals (nth 2 body) :in)
        (malformed (str "after the descriptor comes :in and the inputs, as in " %flowm-node-help
                        ". A docstring, if there is one, is a string between the id and the descriptor")))
      (when (= (%flow-count body) 3)
        (malformed ":in needs one or more input references")))))

; Pairs of forms, which must be even in number: (:key value ...).
(define (%flowm-pairs name clause what pairs)
  (when (= 1 (mod (%flow-count pairs) 2))
    (%flowm-fail name (form-loc clause) (str what " takes keyword and value pairs, but " (pr-str (last pairs)) " has no value")))
  (map (lambda (i) (list (nth (* 2 i) pairs) (nth (+ (* 2 i) 1) pairs))) (range 0 (/ (%flow-count pairs) 2))))

; The items of a graph that the clauses write, in order. A node item is (list 'id descriptor 'refs info).
(define %flowm-on-error-keys '(:retry :backoff :then))

(define (%flowm-node-item id desc refs loc form & more)
  (let (doc (first more))
    `(list ',id ,desc ',refs (hash-map :id ',id :loc ,loc :form ',form ,@(if doc (list :doc doc) '())))))

; The id every node of the clauses has, so that the macro knows the explicit ones before it makes up the others.
(define (%flowm-explicit-ids name clauses)
  (apply concat
         (map (lambda (clause)
                (let (kind (%flowm-kind name clause))
                  (cond (equals kind :node) (list (first clause))
                        (equals kind :pipeline)
                        (filter (lambda (id) id)
                                (map (lambda (s) (get s :explicit)) (second (%flowm-read-pipeline name clause))))
                        :else '())))
              clauses)))

; The node items of a pipeline clause, with the ids taken once it is made: (items taken).
(define (%flowm-pipeline-items name clause taken)
  (let (read (%flowm-read-pipeline name clause)
        start (first read))
    (reduce (lambda (state step)
              (let (items (nth 0 state) seen (nth 1 state) previous (nth 2 state)
                    id (or (get step :explicit) (%flowm-fresh (get step :base) seen))
                    refs (if (nil? previous) (if start (list start) '()) (list previous)))
                (list (append items (list (%flowm-node-item id (get step :desc) refs (get step :loc) (get step :form))))
                      (%flowm-take seen id)
                      id)))
            (list '() taken nil)
            (second read))))

(define (%flowm-defaults-form name clause ids)
  (let (pairs (%flowm-pairs name clause "defaults" (rest clause)))
    `(hash-map ,@(apply concat
                        (map (lambda (pair)
                               (let (value (second pair))
                                 (list (first pair)
                                       (if (and (equals (first pair) :dead-letter) (symbol? value) (has? ids value))
                                           `',value
                                           value))))
                             pairs)))))

(define (%flowm-on-error-item name clause)
  (let (loc (form-loc clause))
    (when (or (< (%flow-count clause) 3) (not (symbol? (second clause))))
      (%flowm-fail name loc (str "malformed on-error clause " (pr-str clause) ": expected (on-error id :retry n :backoff b :then action)")))
    (let (pairs (%flowm-pairs name clause "on-error" (drop 2 clause)))
      (doseq (pair pairs)
        (unless (some (lambda (k) (equals k (first pair))) %flowm-on-error-keys)
          (%flowm-fail name loc (str "on-error does not take " (pr-str (first pair)) "; it takes :retry, :backoff and :then"))))
      `(list ',(second clause) ',loc
             (hash-map ,@(apply concat (map (lambda (pair)
                                              (list (if (equals (first pair) :then) :on-error (first pair)) (second pair)))
                                            pairs)))))))

; ---- building the graph

(define (%flow-located-error name loc id e)
  (raise-error (str "flow" (if name (str " " name) "") (if loc (str " (" loc ")") "") ": node " id ": " (.Message e))))

(define (%flow-make-node name id desc refs info)
  (unless (and (hash-map? desc) (get desc :kind))
    (%flowm-fail name (get info :loc)
                 (str "node " id " needs a descriptor from a flow/ function such as (flow/map f), got " (pr-str desc))))
  (try (flow/node desc refs info)
    (catch System.Exception e (%flow-located-error name (get info :loc) id e))))

(define (%flow-tune-node name graph tuning)
  (let (id (first tuning)
        node (get (get graph :nodes) id))
    (when (nil? node)
      (%flowm-fail name (second tuning) (str "on-error names " (pr-str (str id)) ", which is not a node")))
    (assoc graph :nodes
           (assoc (get graph :nodes) id
                  (assoc node :opts (reduce (lambda (m k) (assoc m k (get (nth 2 tuning) k)))
                                            (or (get node :opts) {}) (keys (nth 2 tuning))))))))

; Throws FlowInvalid for the errors of the graph, each with where its node was written.
(define (%flow-check-located graph)
  (let (errors (filter (lambda (p) (equals (get p :level) :error)) (flow/validate graph)))
    (if (empty? errors)
        graph
        (%flow-throw (map (lambda (p)
                            (if (and (get p :loc) (not (.Contains (get p :message) (get p :loc))))
                                (assoc p :message (str (get p :message) " (" (get p :loc) ")"))
                                p))
                          errors)))))

(define (%flow-assemble name options items tunings)
  (doseq (side '(:inputs :outputs))
    (unless (or (nil? (get options side)) (hash-map? (get options side)))
      (%flowm-fail name nil (str side " is a map from port keyword to node id"))))
  (let (graph (reduce (lambda (g item)
                        (flow/append-node g (nth 0 item) (%flow-make-node name (nth 0 item) (nth 1 item) (nth 2 item) (nth 3 item))))
                      (apply flow/graph name (apply concat (map (lambda (k) (list k (get options k))) (keys options))))
                      items))
    (%flow-check-located (reduce (lambda (g tuning) (%flow-tune-node name g tuning)) graph tunings))))

; ---- the macros

; (flow name clause...) defines name as the graph its clauses describe, and gives the graph. A clause is
; (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}),
; (pipeline source step...) or (pipeline :in ref step...), or (id descriptor [:in ref...]) for a node.
(defmacro flow (name & body)
  "Defines name as the flow graph that its clauses describe, and gives it. A docstring may follow the name, saying what the flow is for. A clause is (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}), (pipeline source step...) or a node, (id (flow/map f) :in ref...), which may have a docstring between its id and its descriptor, (id \"what it does\" (flow/map f) :in ref...). The docstrings are shown by the renderers. The graph is data and is checked, but nothing is started."
  (unless (symbol? name)
    (%flowm-fail nil (form-loc name) (str "flow needs a name, a symbol, as in (flow name clause...), got " (pr-str name))))
  (let (doc (if (and (not (empty? body)) (string? (first body))) (first body) nil)
        clauses (if doc (rest body) body)
        kinds (map (lambda (clause) (%flowm-kind name clause)) clauses)
        pairs (map (lambda (i) (list (nth i clauses) (nth i kinds))) (range 0 (%flow-count clauses)))
        explicit (%flowm-explicit-ids name clauses)
        taken (reduce %flowm-take (reduce %flowm-take {} %flowm-reserved) explicit)
        ids (atom (reduce (lambda (m id) (assoc m id true)) {} explicit))
        items (atom '())
        tunings (atom '())
        options (atom (if doc (list (list :doc doc)) '()))
        seen (atom taken))
    (doseq (pair pairs)
      (let (clause (first pair) kind (second pair))
        (cond (equals kind :node)
              (do
                (%flowm-check-node name clause)
                (swap! items (lambda (xs) (append xs (list (%flowm-node-item (first clause) (second (%flowm-undocumented clause))
                                                                             (drop 3 (%flowm-undocumented clause)) (form-loc clause)
                                                                             (second (%flowm-undocumented clause)) (%flowm-node-doc clause)))))))
              (equals kind :pipeline)
              (let (result (%flowm-pipeline-items name clause (deref seen)))
                (swap! items (lambda (xs) (concat xs (nth 0 result))))
                (reset! seen (nth 1 result))
                (swap! ids (lambda (m) (reduce (lambda (acc item) (assoc acc (second (second item)) true)) m (nth 0 result)))))
              (equals kind :on-error) (swap! tunings (lambda (xs) (append xs (list (%flowm-on-error-item name clause)))))
              :else nil)))
    (doseq (pair pairs)
      (let (clause (first pair) kind (second pair))
        (cond (equals kind :defaults)
              (do
                (when (some (lambda (o) (equals (first o) :defaults)) (deref options))
                  (%flowm-fail name (form-loc clause) "defaults is given twice; a flow has at most one (defaults :key value ...) clause"))
                (swap! options (lambda (xs) (append xs (list (list :defaults (%flowm-defaults-form name clause (deref ids))))))))
              (equals kind :open)
              (let (side (first clause))
                (when (some (lambda (o) (equals (first o) side)) (deref options))
                  (%flowm-fail name (form-loc clause) (str side " is given twice")))
                (unless (= (%flow-count clause) 2)
                  (%flowm-fail name (form-loc clause) (str "malformed clause " (pr-str clause) ": expected (" side " {port id})")))
                (swap! options (lambda (xs) (append xs (list (list side `',(second clause)))))))
              :else nil)))
    `(do (define ,name
           (%flow-assemble ',name
                           (hash-map ,@(apply concat (deref options)))
                           (list ,@(deref items))
                           (list ,@(deref tunings))))
       ,name)))

; (pipeline name source step...) is a flow of one line: the source, then the steps, each reading the one before.
(defmacro pipeline (name & forms)
  "Defines name as a linear flow graph: (pipeline name source (ch/map f :parallel 4) (ch/filter ok?) (ch/each save)). Each step is written as in a ->> chain, with ch/ or flow/ names, and reads the one before; node ids come from the function names."
  `(flow ,name (pipeline ,@forms)))

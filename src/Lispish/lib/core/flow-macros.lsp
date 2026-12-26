(needs flow collections sequences strings binding errors types)

; The flow and pipeline forms. Each reads its clauses when it is expanded, so a slip in the form is reported with the
; line it is on, and expands into a call that builds the graph map when it is evaluated. Nothing is started. See the
; page on flows and pipelines (site/flows.md) for the forms.

; ---- reading mistakes

; Raises "flow g: detail", marked at the form it is about.
(define (%flowm-fail name form detail & more)
  (%flow-raise (str "flow" (if name (str " " name) "") ": " detail) nil
               (list (list form detail (first more) nil nil))))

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
(define (%flowm-take-id name step opts)
  (cond (empty? opts) (list nil '())
        (empty? (rest opts)) (list nil opts)
        :else
        (let (more (%flowm-take-id name step (drop 2 opts)))
          (if (equals (first opts) :id)
              (if (symbol? (second opts))
                  (list (second opts) (second more))
                  (%flowm-fail name step ":id in a step needs a symbol, the id of the node" "Write it as in :id parse."))
              (list (first more) (cons (first opts) (cons (second opts) (second more))))))))

; A step of a pipeline, read: a map of
; :desc the descriptor form, flow/ spelled, without an :id option
; :explicit the id the user gave, or nil
; :base the id the function gives, or the name of the operation
; :loc, :form
(define (%flowm-read-step name step kinds)
  (let (loc (form-loc step))
    (unless (and (list? step) (not (empty? step)))
      (%flowm-fail name step (str "a pipeline step is a call such as (ch/map f), got " (pr-str step)) "Write the step as a call, as in (ch/map f)."))
    (let (op (%flowm-step-op (first step))
          entry (if op (flow/stage (%flow-kw op)) nil))
      (when (nil? entry)
        (%flowm-fail name step
                     (str "a pipeline step is a call of a ch/ or flow/ stage, got " (pr-str step)
                          (if op
                              (str "; the stages are "
                                   (join " " (sort (lambda (a b) (< (System.String:CompareOrdinal a b) 0))
                                                   (map (lambda (e) (%flow-kw-name (get e :op))) (vals (flow/stages))))))
                              ""))
                     "Start the step with ch/ or flow/, as in (ch/map f)."))
      (unless (some (lambda (k) (equals k (get entry :kind))) kinds)
        (%flowm-fail name step
                     (str op " cannot be a step of a pipeline, which is a line with one input and one output; use flow to branch")
                     "Make it a node of a flow, as in (id (flow/...) :in ref)."))
      (when (or (< (%flow-count (rest step)) (%flow-count (get entry :args))) (some keyword? (take (%flow-count (get entry :args)) (rest step))))
        (%flowm-fail name step (str op " needs " (%flow-count (get entry :args)) " argument(s) before its options: " (join " " (get entry :args)) ", got " (pr-str step))
                     (str "Write (" op " " (join " " (get entry :args)) " ...).")))
      (let (args (rest step)
            n (%flow-count (get entry :args))
            positional (take n args)
            taken-id (%flowm-take-id name step (drop n args))
            fn-index (if (get entry :fn-arg) (%flowm-index-of (get entry :args) (get entry :fn-arg)) nil)
            fn-form (if (and fn-index (< fn-index (%flow-count positional))) (nth fn-index positional) nil))
        ; The descriptor is made from the stage, as flow/map and the rest make it, so a program's own flow/map is not used.
        (hash-map :desc `(%flow-describe (flow/stage ,(get entry :op)) (list ,@positional ,@(second taken-id)))
                  :explicit (first taken-id)
                  :base (if (symbol? fn-form) (%flow-symbol-id fn-form) (symbol op))
                  :step step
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
                :loc (form-loc form) :form `(flow/source ,form) :step form)))

; The steps of a pipeline clause, as a list of read steps, the first being the source unless the pipeline starts from an
; :in reference. Gives (start-ref steps).
(define (%flowm-read-pipeline name clause)
  (let (loc (form-loc clause)
        body (rest clause))
    (cond (empty? body)
          (%flowm-fail name clause "pipeline needs a source: (pipeline source step...), or (pipeline :in ref step...) in a flow" "Write (pipeline source step...).")
          (equals (first body) :in)
          (do
            (when (or (empty? (rest body)) (empty? (rest (rest body))))
              (%flowm-fail name clause "pipeline :in needs a reference and then at least one step: (pipeline :in ref step...)" "Write (pipeline :in ref step...)."))
            (list (second body)
                  (map (lambda (step) (%flowm-read-step name step '(:stage :sink))) (drop 2 body))))
          :else
          (list nil
                (cons (%flowm-read-source name (first body))
                      (map (lambda (step) (%flowm-read-step name step '(:stage :sink))) (rest body)))))))

; ---- clauses

(define (%flowm-head-name clause)
  (if (and (list? clause) (not (empty? clause)) (symbol? (first clause))) (str (first clause)) nil))

; The kind of a clause, with a complaint when it cannot be one. A clause that is not a list is marked where it is written.
(define (%flowm-unknown name clause)
  (%flowm-fail name clause (str "unknown clause " (pr-str clause)) (str "Each clause is in parentheses: " %flowm-clause-help ".")))

(define (%flowm-kind name clause)
  (cond (not (and (list? clause) (not (empty? clause)))) (%flowm-unknown name clause)
        (equals (first clause) :inputs) :open
        (equals (first clause) :outputs) :open
        (not (symbol? (first clause))) (%flowm-unknown name clause)
        (equals (%flowm-head-name clause) "defaults") :defaults
        (equals (%flowm-head-name clause) "on-error") :on-error
        (equals (%flowm-head-name clause) "pipeline") :pipeline
        :else :node))

; A node clause may have a docstring between its id and its descriptor: (id "what it does" descriptor :in ref...). It is one
; only if a descriptor follows it, so that (id "x") stays a descriptor that is a string, which is reported as such.
(define (%flowm-has-doc? clause)
  (and (> (%flow-count clause) 2) (string? (second clause))))

(define (%flowm-node-doc clause) (if (%flowm-has-doc? clause) (second clause) nil))

; The clause as (id descriptor :in ref...), without the docstring.
(define (%flowm-undocumented clause)
  (if (%flowm-has-doc? clause) (cons (first clause) (drop 2 clause)) clause))

(define (%flowm-check-node name clause)
  (let (malformed (lambda (at detail hint) (%flowm-fail name at (str "malformed node clause " (pr-str clause) ": " detail) hint))
        body (%flowm-undocumented clause)
        shape (str "Write " %flowm-node-help "."))
    (when (< (%flow-count body) 2)
      (malformed clause (str "expected " %flowm-node-help) shape))
    (when (and (= (%flow-count body) 2) (string? (second body)))
      (malformed clause "this is only words, so the node has no descriptor"
                 (str "Write the descriptor after the docstring, as in " %flowm-node-help ".")))
    (when (> (%flow-count body) 2)
      (unless (equals (nth 2 body) :in)
        (malformed (nth 2 body) "after the descriptor comes :in and the inputs; a docstring, if any, is a string between the id and the descriptor"
                   shape))
      (when (= (%flow-count body) 3)
        (malformed (nth 2 body) ":in needs one or more input references" shape))
      (let (word (first (filter keyword? (drop 3 body))))
        (when word
          (%flowm-fail name word (str (pr-str word) " is not an input, and everything after :in is one")
                       (cond (equals word :doc) "A node's docstring goes between its id and its descriptor, as in (id \"what it does\" descriptor :in ref)."
                             (or (equals word :buffer) (equals word :overflow)) "An edge's options are written with the input they are for, as in :in (a :buffer 5)."
                             (equals word :in) "Write :in once, followed by every input."
                             :else (str "Nothing may follow the inputs. " shape))))))))

; Pairs of forms, which must be even in number: (:key value ...).
(define (%flowm-pairs name clause what pairs)
  (when (= 1 (mod (%flow-count pairs) 2))
    (%flowm-fail name clause (str what " takes keyword and value pairs, but " (pr-str (last pairs)) " has no value")
                 (str "Give " (pr-str (last pairs)) " a value, or leave it out.")))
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

; The node items of a pipeline clause, with the ids taken once it is made and where each node is written:
; (items taken last-id places).
(define (%flowm-pipeline-items name clause taken)
  (let (read (%flowm-read-pipeline name clause)
        start (first read))
    (reduce (lambda (state step)
              (let (items (nth 0 state) seen (nth 1 state) previous (nth 2 state)
                    id (or (get step :explicit) (%flowm-fresh (get step :base) seen))
                    refs (if (nil? previous) (if start (list start) '()) (list previous)))
                (list (append items (list (%flowm-node-item id (get step :desc) refs (get step :loc) (get step :form))))
                      (%flowm-take seen id)
                      id
                      (append (nth 3 state) (list (list id (or (get step :step) clause)))))))
            (list '() taken nil '())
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
  (when (or (< (%flow-count clause) 3) (not (symbol? (second clause))))
    (%flowm-fail name clause (str "malformed on-error clause " (pr-str clause))
                 "Write (on-error id :retry n :backoff b :then action)."))
  (let (pairs (%flowm-pairs name clause "on-error" (drop 2 clause)))
    (doseq (pair pairs)
      (unless (some (lambda (k) (equals k (first pair))) %flowm-on-error-keys)
        (%flowm-fail name (first pair) (str "on-error does not take " (pr-str (first pair))) "It takes :retry, :backoff and :then.")))
    `(list ',(second clause) ',clause
           (hash-map ,@(apply concat (map (lambda (pair)
                                            (list (if (equals (first pair) :then) :on-error (first pair)) (second pair)))
                                          pairs))))))

; ---- building the graph

; A node that flow/node will not have. An error about an input already names the flow, so only what it found is said.
(define (%flow-located-error name form id e)
  (let (said (if (instance? (typeof FlowInvalid) e) (get (first (.Problems e)) :detail) (.Message e)))
    (%flowm-fail-node name form id said "Correct the node's descriptor or its inputs." nil)))

(define (%flowm-fail-node name form id detail hint wrapper)
  (%flow-raise (str "flow" (if name (str " " name) "") ": node " id ": " detail) nil
               (list (list form (str "node " id ": " detail) hint nil wrapper))))

(define (%flow-make-node name id desc refs info)
  (unless (and (hash-map? desc) (get desc :kind))
    (let (function? (%flow-code? desc))
      (%flowm-fail-node name (get info :form) id
                        (str "needs a descriptor from a flow/ function such as (flow/map f), got " (pr-str desc))
                        (if function? "Did you mean:" "Make the node with a flow/ function, as in (flow/map f).")
                        (if function? "flow/map" nil))))
  (try (flow/node desc refs info)
    (catch System.Exception e (%flow-located-error name (get info :form) id e))))

(define (%flow-tune-node name graph tuning)
  (let (id (first tuning)
        node (get (get graph :nodes) id))
    (when (nil? node)
      (%flowm-fail name (second (second tuning)) (str "on-error names " (pr-str (str id)) ", which is not a node") "Name a node of the flow."))
    (assoc graph :nodes
           (assoc (get graph :nodes) id
                  (assoc node :opts (reduce (lambda (m k) (assoc m k (get (nth 2 tuning) k)))
                                            (or (get node :opts) {}) (keys (nth 2 tuning))))))))

; The first part of a form that is wanted, looking into lists and vectors, or nil.
(define (%flow-find form wanted?)
  (cond (wanted? form) form
        (or (list? form) (vector? form))
        (first (filter (lambda (x) x) (map (lambda (part) (%flow-find part wanted?)) form)))
        :else nil))

; The code a problem is in, given the (id form) pairs of the nodes and the clauses of the flow, with the misspelt name
; and what was meant: (form written meant).
(define (%flow-place places clauses p)
  (let (place (first (filter (lambda (x) (equals (first x) (get p :node))) places))
        form (if place (second place) nil)
        data (get p :data))
    (cond (equals (get p :code) :unbound-input)
          (let (ref (%flow-find form (lambda (x) (equals x (get data :from)))))
            (list (or ref form) (if ref (str ref) nil) (if (get data :near) (str (get data :near)) nil)))
          form (list (first form) nil nil)
          ; What the flow says about its open ends is in its :inputs and :outputs.
          (get data :side)
          (list (first (filter (lambda (c) (and (list? c) (equals (first c) (get data :side)))) clauses))
                nil nil)
          :else (list nil nil nil))))

; Throws FlowInvalid for the errors of the graph, each marked where it was written.
(define (%flow-check-located graph places clauses)
  (let (errors (filter (lambda (p) (equals (get p :level) :error)) (flow/validate graph)))
    (if (empty? errors)
        graph
        (%flow-report errors (lambda (p) (%flow-place places clauses p))))))

(define (%flow-assemble name options items tunings places clauses)
  (doseq (side '(:inputs :outputs))
    (unless (or (nil? (get options side)) (hash-map? (get options side)))
      (%flowm-fail name (first (filter (lambda (c) (equals (first c) side)) clauses))
                   (str side " is a map from port keyword to node id") (str "Write (" side " {port id})."))))
  (let (graph (reduce (lambda (g item)
                        (flow/append-node g (nth 0 item) (%flow-make-node name (nth 0 item) (nth 1 item) (nth 2 item) (nth 3 item))))
                      (apply flow/graph name (apply concat (map (lambda (k) (list k (get options k))) (keys options))))
                      items))
    (%flow-check-located (reduce (lambda (g tuning) (%flow-tune-node name g tuning)) graph tunings) places clauses)))

; Two nodes of one id, both marked.
(define (%flowm-check-twice name places)
  (doseq (i (range 0 (%flow-count places)))
    (let (id (first (nth i places))
          before (first (filter (lambda (p) (equals (first p) id)) (take i places))))
      (when before
        (let (detail (str "the id " (pr-str (str id)) " is used by two nodes"))
          (%flow-raise (str "flow" (if name (str " " name) "") ": node " id ": " detail) nil
                       (list (list (first (second (nth i places))) (str detail) "Give one of them another name." nil nil)
                             (list (first (second before)) "it is used here first" nil nil nil))))))))

; ---- the macros

; (flow name clause...) defines name as the graph its clauses describe, and gives the graph. A clause is
; (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}),
; (pipeline source step...) or (pipeline :in ref step...), or (id descriptor [:in ref...]) for a node.
(defmacro flow (name & body)
  "Defines name as the flow graph that its clauses describe, and gives it. A docstring may follow the name, saying what the flow is for. A clause is (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}), (pipeline source step...) or a node, (id (flow/map f) :in ref...), which may have a docstring between its id and its descriptor, (id \"what it does\" (flow/map f) :in ref...). The docstrings are shown by the renderers. The graph is data and is checked, but nothing is started."
  (unless (symbol? name)
    (%flowm-fail nil name (str "flow needs a name, a symbol, as in (flow name clause...), got " (pr-str name))
                 "Put the name first, as in (flow work clause...)."))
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
        seen (atom taken)
        places (atom '()))
    (doseq (pair pairs)
      (let (clause (first pair) kind (second pair))
        (cond (equals kind :node)
              (do
                (%flowm-check-node name clause)
                (swap! places (lambda (xs) (append xs (list (list (first clause) clause)))))
                (swap! items (lambda (xs) (append xs (list (%flowm-node-item (first clause) (second (%flowm-undocumented clause))
                                                                             (drop 3 (%flowm-undocumented clause)) (form-loc clause)
                                                                             (second (%flowm-undocumented clause)) (%flowm-node-doc clause)))))))
              (equals kind :pipeline)
              (let (result (%flowm-pipeline-items name clause (deref seen)))
                (swap! items (lambda (xs) (concat xs (nth 0 result))))
                (swap! places (lambda (xs) (concat xs (nth 3 result))))
                (reset! seen (nth 1 result))
                (swap! ids (lambda (m) (reduce (lambda (acc item) (assoc acc (second (second item)) true)) m (nth 0 result)))))
              (equals kind :on-error) (swap! tunings (lambda (xs) (append xs (list (%flowm-on-error-item name clause)))))
              :else nil)))
    (%flowm-check-twice name (deref places))
    (doseq (pair pairs)
      (let (clause (first pair) kind (second pair))
        (cond (equals kind :defaults)
              (do
                (when (some (lambda (o) (equals (first o) :defaults)) (deref options))
                  (%flowm-fail name clause "defaults is given twice; a flow has at most one (defaults :key value ...) clause"
                               "Put all the keys in one defaults clause."))
                (swap! options (lambda (xs) (append xs (list (list :defaults (%flowm-defaults-form name clause (deref ids))))))))
              (equals kind :open)
              (let (side (first clause))
                (when (some (lambda (o) (equals (first o) side)) (deref options))
                  (%flowm-fail name clause (str side " is given twice") (str "Put all the ports in one " side " map.")))
                (unless (= (%flow-count clause) 2)
                  (%flowm-fail name clause (str "malformed clause " (pr-str clause)) (str "Write (" side " {port id}).")))
                (swap! options (lambda (xs) (append xs (list (list side `',(second clause)))))))
              :else nil)))
    `(do (define ,name
           (%flow-assemble ',name
                           (hash-map ,@(apply concat (deref options)))
                           (list ,@(deref items))
                           (list ,@(deref tunings))
                           ',(deref places)
                           ',clauses))
       ,name)))

; (pipeline name source step...) is a flow of one line: the source, then the steps, each reading the one before.
(defmacro pipeline (name & forms)
  "Defines name as a linear flow graph: (pipeline name source (ch/map f :parallel 4) (ch/filter ok?) (ch/each save)). Each step is written as in a ->> chain, with ch/ or flow/ names, and reads the one before; node ids come from the function names."
  `(flow ,name (pipeline ,@forms)))

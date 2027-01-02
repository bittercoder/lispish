(needs flow collections sequences strings binding errors types assume)

; The flow and pipeline forms. Each reads its clauses when it is expanded, so a slip in the form is reported with the
; line it is on, and expands into a call that builds the graph map when it is evaluated. Nothing is started. See the
; page on flows and pipelines (site/flows.md) for the forms.

; ---- reading mistakes

; Raises "flow g: detail", marked at the form it is about.
(defn %flowm-fail [name form detail & more] :returns Nothing
  (%assume Nothing
           (%flow-raise (str "flow" (if (some? name) (str " " name) "") ": " detail) nil
                        (list (list form detail (first more) nil nil)))))

(def %flowm-clause-help
  "a clause is (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}), (pipeline source step...) or (id descriptor [:in ref...])")

(def %flowm-node-help "(id descriptor-form [:in ref...])")

; ---- ids

(def %flowm-reserved '(defaults on-error flow pipeline))

; The id a name gives: the last part of a qualified name, without the dot of a method.
(defn %flow-symbol-id [sym]
  (let [text (str sym)
        slash (.LastIndexOf text "/")
        tail (if (and (>= slash 0) (< (+ slash 1) (.Length text))) (.Substring text (+ slash 1)) text)]
    (symbol (if (and (> (.Length tail) 1) (.StartsWith tail ".")) (.Substring tail 1) tail))))

(defn %flowm-numbered [base n] (symbol (str base "-" n)))

; The first of base, base-2, base-3 ... that is not in the map taken.
(defn %flowm-fresh [base taken] :returns Symbol
  (%assume Symbol
           (if (has? taken base)
               (%flowm-fresh-from base 2 taken)
               base)))

(defn %flowm-fresh-from [base n taken] :returns Symbol
  (if (has? taken (%flowm-numbered base n))
      (%flowm-fresh-from base (+ (%assume Number n) 1) taken)
      (%flowm-numbered base n)))

(defn %flowm-take [taken id] (assoc (%assume (or Map Vector nil) taken) id true))

; ---- steps of a pipeline

; The word after the slash of ch/map or flow/map, or nil if the head is not one of those.
(defn %flowm-step-op [head]
  (if (symbol? head)
      (let [text (str head)]
        (cond (.StartsWith text "ch/") (.Substring text 3)
              (.StartsWith text "flow/") (.Substring text 5)
              :else nil))
      nil))

; Splits the options of a step at the :id the user may have written: (id-or-nil options-without-it).
(defn %flowm-take-id [name step opts] :returns Seq
  (cond (empty? (%assume (or Seq String nil) opts)) (list nil '())
        (empty? (rest (%assume (or Seq nil) opts))) (list nil opts)
        :else
        (let [more (%flowm-take-id name step (drop 2 (%assume (or Seq nil) opts)))]
          (if (equals (first (%assume (or Seq nil) opts)) :id)
              (if (symbol? (second (%assume (or Seq nil) opts)))
                  (list (second (%assume (or Seq nil) opts)) (second (%assume (or Seq nil) more)))
                  (%flowm-fail name step ":id in a step needs a symbol, the id of the node" "Write it as in :id parse."))
              (list (first (%assume (or Seq nil) more)) (cons (first (%assume (or Seq nil) opts)) (cons (second (%assume (or Seq nil) opts)) (%assume (or Seq nil) (second (%assume (or Seq nil) more))))))))))

; A step of a pipeline, read: a map of
; :desc the descriptor form, flow/ spelled, without an :id option
; :explicit the id the user gave, or nil
; :base the id the function gives, or the name of the operation
; :loc, :form
(defn %flowm-read-step [name step kinds]
  (let [loc (form-loc step)]
    (unless (and (list? step) (not (empty? step)))
      (%flowm-fail name step (str "a pipeline step is a call such as (ch/map f), got " (pr-str step)) "Write the step as a call, as in (ch/map f)."))
    (let [op (%flowm-step-op (first (%assume (or Seq nil) step)))
          entry (if (some? op) (flow/stage (%flow-kw op)) nil)]
      (when (nil? entry)
        (%flowm-fail name step
                     (str "a pipeline step is a call of a ch/ or flow/ stage, got " (pr-str step)
                          (if (some? op)
                              (str "; the stages are "
                                   (join " " (sort (fn [a b] (< (System.String:CompareOrdinal a b) 0))
                                                   (map (fn [e] (%flow-kw-name (get e :op))) (vals (%assume (or Map nil) (flow/stages)))))))
                              ""))
                     "Start the step with ch/ or flow/, as in (ch/map f)."))
      (unless (any? (fn [k] (equals k (get entry :kind))) (%assume (or Seq nil) kinds))
        (%flowm-fail name step
                     (str op " cannot be a step of a pipeline, which is a line with one input and one output; use flow to branch")
                     "Make it a node of a flow, as in (id (flow/...) :in ref)."))
      (when (or (< (%flow-count (rest (%assume (or Seq nil) step))) (%flow-count (get entry :args))) (any? keyword? (take (%assume Number (%flow-count (get entry :args))) (rest (%assume (or Seq nil) step)))))
        (%flowm-fail name step (str op " needs " (%flow-count (get entry :args)) " argument(s) before its options: " (join " " (get entry :args)) ", got " (pr-str step))
                     (str "Write (" op " " (join " " (get entry :args)) " ...).")))
      (let [args (rest (%assume (or Seq nil) step))
            n (%flow-count (get entry :args))
            positional (take (%assume Number n) args)
            taken-id (%flowm-take-id name step (drop (%assume Number n) args))
            fn-index (if (some? (get entry :fn-arg)) (%flowm-index-of (get entry :args) (get entry :fn-arg)) nil)
            fn-form (if (and (some? fn-index) (< fn-index (%flow-count positional))) (nth fn-index positional) nil)]
        ; The descriptor is made from the stage, as flow/map and the rest make it, so a program's own flow/map is not used.
        (hash-map :desc `(%flow-describe (flow/stage ~(get entry :op)) (list ~@positional ~@(second (%assume (or Seq nil) taken-id))))
                  :explicit (first (%assume (or Seq nil) taken-id))
                  :base (if (symbol? fn-form) (%flow-symbol-id fn-form) (symbol (expect String op)))
                  :step step
                  :loc loc :form (cons (symbol (str "flow/" op)) (concat positional (%assume (or Seq nil) (second (%assume (or Seq nil) taken-id))))))))))

(defn %flowm-index-of [xs x] :returns Any
  (let [go (fn [go i ys] (cond (empty? (%assume (or Seq String nil) ys)) nil (equals (first (%assume (or Seq nil) ys)) x) i :else (go go (+ (%assume Number i) 1) (rest (%assume (or Seq nil) ys)))))]
    (go go 0 xs)))

; The source of a pipeline, read like a step. A call of flow/source or ch/source is the node itself; anything else is
; the expression it reads.
(defn %flowm-read-source [name form]
  (if (and (list? form) (not (empty? form)) (equals (%flowm-step-op (first form)) "source"))
      (%flowm-read-step name form '(:source))
      (hash-map :desc `(flow/source ~form) :explicit nil
                :base (if (symbol? form) (%flow-symbol-id form) 'source)
                :loc (form-loc form) :form `(flow/source ~form) :step form)))

; The steps of a pipeline clause, as a list of read steps, the first being the source unless the pipeline starts from an
; :in reference. Gives (start-ref steps).
(defn %flowm-read-pipeline [name clause] :returns Seq
  (let [loc (form-loc clause)
        body (rest (%assume (or Seq nil) clause))]
    (cond (empty? body)
          (%flowm-fail name clause "pipeline needs a source: (pipeline source step...), or (pipeline :in ref step...) in a flow" "Write (pipeline source step...).")
          (equals (first body) :in)
          (do
            (when (or (empty? (rest body)) (empty? (rest (rest body))))
              (%flowm-fail name clause "pipeline :in needs a reference and then at least one step: (pipeline :in ref step...)" "Write (pipeline :in ref step...)."))
            (list (second body)
                  (map (fn [step] (%flowm-read-step name step '(:stage :sink))) (drop 2 body))))
          :else
          (list nil
                (cons (%flowm-read-source name (first body))
                      (map (fn [step] (%flowm-read-step name step '(:stage :sink))) (rest body)))))))

; ---- clauses

(defn %flowm-head-name [clause]
  (if (and (list? clause) (not (empty? clause)) (symbol? (first clause))) (str (first clause)) nil))

; The kind of a clause, with a complaint when it cannot be one. A clause that is not a list is marked where it is written.
(defn %flowm-unknown [name clause] :returns Nothing
  (%flowm-fail name clause (str "unknown clause " (pr-str clause)) (str "Each clause is in parentheses: " %flowm-clause-help ".")))

(defn %flowm-kind [name clause] :returns Keyword
  (cond (not (%assume Boolean (and (list? clause) (not (empty? clause))))) (%flowm-unknown name clause)
        (equals (first (%assume (or Seq nil) clause)) :inputs) :open
        (equals (first (%assume (or Seq nil) clause)) :outputs) :open
        (not (symbol? (first (%assume (or Seq nil) clause)))) (%flowm-unknown name clause)
        (equals (%flowm-head-name clause) "defaults") :defaults
        (equals (%flowm-head-name clause) "on-error") :on-error
        (equals (%flowm-head-name clause) "pipeline") :pipeline
        :else :node))

; A node clause may have a docstring between its id and its descriptor: (id "what it does" descriptor :in ref...). It is one
; only if a descriptor follows it, so that (id "x") stays a descriptor that is a string, which is reported as such.
(defn %flowm-has-doc? [clause] :returns Boolean
  (and (> (%flow-count clause) 2) (string? (second (%assume (or Seq nil) clause)))))

(defn %flowm-node-doc [clause] :returns Any (if (%flowm-has-doc? clause) (second (%assume (or Seq nil) clause)) nil))

; The clause as (id descriptor :in ref...), without the docstring.
(defn %flowm-undocumented [clause] :returns Any
  (if (%flowm-has-doc? clause) (cons (first (%assume (or Seq nil) clause)) (drop 2 (%assume (or Seq nil) clause))) clause))

(defn %flowm-check-node [name clause] :returns Any
  (let [malformed (fn [at detail hint] (%flowm-fail name at (str "malformed node clause " (pr-str clause) ": " detail) hint))
        body (%flowm-undocumented clause)
        shape (str "Write " %flowm-node-help ".")]
    (when (< (%flow-count body) 2)
      (malformed clause (str "expected " %flowm-node-help) shape))
    (when (and (= (%flow-count body) 2) (string? (second (%assume (or Seq nil) body))))
      (malformed clause "this is only words, so the node has no descriptor"
                 (str "Write the descriptor after the docstring, as in " %flowm-node-help ".")))
    (when (> (%flow-count body) 2)
      (unless (equals (nth 2 body) :in)
        (malformed (nth 2 body) "after the descriptor comes :in and the inputs; a docstring, if any, is a string between the id and the descriptor"
                   shape))
      (when (= (%flow-count body) 3)
        (malformed (nth 2 body) ":in needs one or more input references" shape))
      (let [word (first (filter keyword? (drop 3 (%assume (or Seq nil) body))))]
        (when (some? word)
          (%flowm-fail name word (str (pr-str word) " is not an input, and everything after :in is one")
                       (cond (equals word :doc) "A node's docstring goes between its id and its descriptor, as in (id \"what it does\" descriptor :in ref)."
                             (or (equals word :buffer) (equals word :overflow)) "An edge's options are written with the input they are for, as in :in (a :buffer 5)."
                             (equals word :in) "Write :in once, followed by every input."
                             :else (str "Nothing may follow the inputs. " shape))))))))

; Pairs of forms, which must be even in number: (:key value ...).
(defn %flowm-pairs [name clause what pairs]
  (when (= 1 (mod (%assume Number (%flow-count pairs)) 2))
    (%flowm-fail name clause (str what " takes keyword and value pairs, but " (pr-str (last (%assume (or Seq nil) pairs))) " has no value")
                 (str "Give " (pr-str (last (%assume (or Seq nil) pairs))) " a value, or leave it out.")))
  (map (fn [i] (list (nth (* 2 i) pairs) (nth (+ (* 2 i) 1) pairs))) (range 0 (/ (%assume Number (%flow-count pairs)) 2))))

; The items of a graph that the clauses write, in order. A node item is (list 'id descriptor 'refs info).
(def %flowm-on-error-keys '(:retry :backoff :then))

(defn %flowm-node-item [id desc refs loc form & more] :returns Any
  (let [doc (first more)]
    `(list '~id ~desc '~refs (hash-map :id '~id :loc ~loc :form '~form ~@(if (some? doc) (list :doc doc) '())))))

; The id every node of the clauses has, so that the macro knows the explicit ones before it makes up the others.
(defn %flowm-explicit-ids [name clauses] :returns (or Seq nil)
  (%assume (or Seq nil)
           (apply concat
                  (map (fn [clause]
                         (let [kind (%flowm-kind name clause)]
                           (cond (equals kind :node) (list (first (%assume (or Seq nil) clause)))
                                 (equals kind :pipeline)
                                 (filter some?
                                         (map (fn [s] (get s :explicit)) (%assume (or Seq nil) (second (%assume (or Seq nil) (%flowm-read-pipeline name clause))))))
                                 :else '())))
                       (%assume (or Seq nil) clauses)))))

; The node items of a pipeline clause, with the ids taken once it is made and where each node is written:
; (items taken last-id places).
(defn %flowm-pipeline-items [name clause taken]
  (let [read (%flowm-read-pipeline name clause)
        start (first (%assume (or Seq nil) read))]
    (reduce (fn [state step]
              (let [items (nth 0 state) seen (nth 1 state) previous (nth 2 state)
                    id (?? (get step :explicit) (%flowm-fresh (get step :base) seen))
                    refs (if (nil? previous) (if (some? start) (list start) '()) (list previous))]
                (list (append (%assume (or Seq nil) items) (list (%flowm-node-item id (get step :desc) refs (get step :loc) (get step :form))))
                      (%flowm-take seen id)
                      id
                      (append (%assume (or Seq nil) (nth 3 state)) (list (list id (?? (get step :step) clause)))))))
            (list '() taken nil '())
            (%assume (or Seq nil) (second (%assume (or Seq nil) read))))))

(defn %flowm-defaults-form [name clause ids] :returns Any
  (let [pairs (%flowm-pairs name clause "defaults" (rest (%assume (or Seq nil) clause)))]
    `(hash-map ~@(apply concat
                        (map (fn [pair]
                               (let [value (second pair)]
                                 (list (first pair)
                                       (if (and (equals (first pair) :dead-letter) (symbol? value) (has? ids value))
                                           `'~value
                                           value))))
                             pairs)))))

(defn %flowm-on-error-item [name clause] :returns Any
  (when (or (< (%flow-count clause) 3) (not (symbol? (second (%assume (or Seq nil) clause)))))
    (%flowm-fail name clause (str "malformed on-error clause " (pr-str clause))
                 "Write (on-error id :retry n :backoff b :then action)."))
  (let [pairs (%flowm-pairs name clause "on-error" (drop 2 (%assume (or Seq nil) clause)))]
    (doseq [pair pairs]
      (unless (any? (fn [k] (equals k (first pair))) %flowm-on-error-keys)
        (%flowm-fail name (first pair) (str "on-error does not take " (pr-str (first pair))) "It takes :retry, :backoff and :then.")))
    `(list '~(second (%assume (or Seq nil) clause)) '~clause
           (hash-map ~@(apply concat (map (fn [pair]
                                            (list (if (equals (first pair) :then) :on-error (first pair)) (second pair)))
                                          pairs))))))

; ---- building the graph

; A node that flow/node will not have. An error about an input already names the flow, so only what it found is said.
(defn %flow-located-error [name form id e] :returns Nothing
  (let [said (if (instance? (typeof FlowInvalid) e) (get (first (.Problems e)) :detail) (.Message e))]
    (%flowm-fail-node name form id said "Correct the node's descriptor or its inputs." nil)))

(defn %flowm-fail-node [name form id detail hint wrapper] :returns Nothing
  (%assume Nothing
           (%flow-raise (str "flow" (if (some? name) (str " " name) "") ": node " id ": " detail) nil
                        (list (list form (str "node " id ": " detail) hint nil wrapper)))))

(defn %flow-make-node [name id desc refs info] :returns Map
  (unless (and (hash-map? desc) (some? (get desc :kind)))
    (let [function? (%flow-code? desc)]
      (%flowm-fail-node name (get info :form) id
                        (str "needs a descriptor from a flow/ function such as (flow/map f), got " (pr-str desc))
                        (if function? "Did you mean:" "Make the node with a flow/ function, as in (flow/map f).")
                        (if function? "flow/map" nil))))
  (try (flow/node (%assume (or Map nil) desc) (%assume (or Seq nil) refs) info)
    (catch System.Exception e (%flow-located-error name (get info :form) id e))))

(defn %flow-tune-node [name graph tuning]
  (let [id (first (%assume (or Seq nil) tuning))
        node (get (get graph :nodes) id)]
    (when (nil? node)
      (%flowm-fail name (second (%assume (or Seq nil) (second (%assume (or Seq nil) tuning)))) (str "on-error names " (pr-str (str id)) ", which is not a node") "Name a node of the flow."))
    (assoc (%assume (or Map Vector nil) graph) :nodes
           (assoc (%assume (or Map Vector nil) (get graph :nodes)) id
                  (assoc (%assume (or Map Vector nil) node) :opts (reduce (fn [m k] (assoc (%assume (or Map Vector nil) m) k (get (nth 2 tuning) k)))
                                                                          (?? (get node :opts) {}) (keys (%assume (or Map nil) (nth 2 tuning)))))))))

; The first part of a form that is wanted, looking into lists and vectors, or nil.
(defn %flow-find [form wanted?] :returns Any
  (cond (wanted? form) form
        (or (list? form) (vector? form))
        (first (filter some? (map (fn [part] (%flow-find part wanted?)) (%assume (or Seq nil) form))))
        :else nil))

; The code a problem is in, given the (id form) pairs of the nodes and the clauses of the flow, with the misspelt name
; and what was meant: (form written meant).
(defn %flow-place [places clauses p]
  (let [place (first (filter (fn [x] (equals (first (%assume (or Seq nil) x)) (get p :node))) (%assume (or Seq nil) places)))
        form (if (some? place) (second (%assume (or Seq nil) place)) nil)
        data (get p :data)]
    (cond (equals (get p :code) :unbound-input)
          (let [ref (%flow-find form (fn [x] (equals x (get data :from))))]
            (list (?? ref form) (if (some? ref) (str ref) nil) (if (some? (get data :near)) (str (get data :near)) nil)))
          (some? form) (list (first (%assume (or Seq nil) form)) nil nil)
          ; What the flow says about its open ends is in its :inputs and :outputs.
          (some? (get data :side))
          (list (first (filter (fn [c] (and (list? c) (equals (first c) (get data :side)))) (%assume (or Seq nil) clauses)))
                nil nil)
          :else (list nil nil nil))))

; Throws FlowInvalid for the errors of the graph, each marked where it was written.
(defn %flow-check-located [graph places clauses] :returns Map
  (%assume Map
           (let [errors (filter (fn [p] (equals (get p :level) :error)) (flow/validate (%assume Map graph)))]
             (if (empty? errors)
                 graph
                 (%flow-report errors (fn [p] (%flow-place places clauses p)))))))

(defn %flow-assemble [name options items tunings places clauses] :returns Map
  (doseq [side '(:inputs :outputs)]
    (unless (or (nil? (get options side)) (hash-map? (get options side)))
      (%flowm-fail name (first (filter (fn [c] (equals (first (%assume (or Seq nil) c)) side)) (%assume (or Seq nil) clauses)))
                   (str side " is a map from port keyword to node id") (str "Write (" side " {port id})."))))
  (let [graph (reduce (fn [g item]
                        (flow/append-node g (%assume Symbol (nth 0 item)) (%assume (or Map nil) (%flow-make-node name (nth 0 item) (nth 1 item) (nth 2 item) (nth 3 item)))))
                      (apply flow/graph name (apply concat (map (fn [k] (list k (get options k))) (keys (%assume (or Map nil) options)))))
                      (%assume (or Seq nil) items))]
    (%flow-check-located (reduce (fn [g tuning] (%flow-tune-node name g tuning)) graph (%assume (or Seq nil) tunings)) places clauses)))

; Two nodes of one id, both marked.
(defn %flowm-check-twice [name places]
  (doseq [i (range 0 (%assume Number (%flow-count places)))]
    (let [id (first (%assume (or Seq nil) (nth i places)))
          before (first (filter (fn [p] (equals (first (%assume (or Seq nil) p)) id)) (take i (%assume (or Seq nil) places))))]
      (when (some? before)
        (let [detail (str "the id " (pr-str (str id)) " is used by two nodes")]
          (%flow-raise (str "flow" (if (some? name) (str " " name) "") ": node " id ": " detail) nil
                       (list (list (first (%assume (or Seq nil) (second (%assume (or Seq nil) (nth i places))))) (str detail) "Give one of them another name." nil nil)
                             (list (first (%assume (or Seq nil) (second (%assume (or Seq nil) before)))) "it is used here first" nil nil nil))))))))

; ---- the macros

; (flow name clause...) defines name as the graph its clauses describe, and gives the graph. A clause is
; (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}),
; (pipeline source step...) or (pipeline :in ref step...), or (id descriptor [:in ref...]) for a node.
(defmacro flow [name & body]
  "Defines name as the flow graph that its clauses describe, and gives it. A docstring may follow the name, saying what the flow is for. A clause is (defaults :key value ...), (on-error id :retry n :backoff b :then action), (:inputs {port id}), (:outputs {port id}), (pipeline source step...) or a node, (id (flow/map f) :in ref...), which may have a docstring between its id and its descriptor, (id \"what it does\" (flow/map f) :in ref...). The docstrings are shown by the renderers. The graph is data and is checked, but nothing is started."
  (unless (symbol? name)
    (%flowm-fail nil name (str "flow needs a name, a symbol, as in (flow name clause...), got " (pr-str name))
                 "Put the name first, as in (flow work clause...)."))
  (let [doc (if (and (not (empty? body)) (string? (first body))) (first body) nil)
        clauses (if (some? doc) (rest body) body)
        kinds (map (fn [clause] (%flowm-kind name clause)) clauses)
        pairs (map (fn [i] (list (nth i clauses) (nth i kinds))) (range 0 (%assume Number (%flow-count clauses))))
        explicit (%flowm-explicit-ids name clauses)
        taken (reduce %flowm-take (reduce %flowm-take {} %flowm-reserved) (%assume (or Seq nil) explicit))
        ids (atom (reduce (fn [m id] (assoc m id true)) {} (%assume (or Seq nil) explicit)))
        items (atom '())
        tunings (atom '())
        options (atom (if (some? doc) (list (list :doc doc)) '()))
        seen (atom taken)
        places (atom '())]
    (doseq [pair pairs]
      (let [clause (first pair) kind (second pair)]
        (cond (equals kind :node)
              (do
                (%flowm-check-node name clause)
                (swap! places (fn [xs] (append (%assume (or Seq nil) xs) (list (list (first (%assume (or Seq nil) clause)) clause)))))
                (swap! items (fn [xs] (append (%assume (or Seq nil) xs) (list (%flowm-node-item (first (%assume (or Seq nil) clause)) (second (%assume (or Seq nil) (%flowm-undocumented clause)))
                                                                                                (drop 3 (%assume (or Seq nil) (%flowm-undocumented clause))) (form-loc clause)
                                                                                                (second (%assume (or Seq nil) (%flowm-undocumented clause))) (%flowm-node-doc clause)))))))
              (equals kind :pipeline)
              (let [result (%flowm-pipeline-items name clause (deref seen))]
                (swap! items (fn [xs] (concat (%assume (or Seq nil) xs) (%assume (or Seq nil) (nth 0 result)))))
                (swap! places (fn [xs] (concat (%assume (or Seq nil) xs) (%assume (or Seq nil) (nth 3 result)))))
                (reset! seen (nth 1 result))
                (swap! ids (fn [m] (reduce (fn [acc item] (assoc (%assume (or Map Vector nil) acc) (second (%assume (or Seq nil) (second (%assume (or Seq nil) item)))) true)) m (%assume (or Seq nil) (nth 0 result))))))
              (equals kind :on-error) (swap! tunings (fn [xs] (append (%assume (or Seq nil) xs) (list (%flowm-on-error-item name clause)))))
              :else nil)))
    (%flowm-check-twice name (deref places))
    (doseq [pair pairs]
      (let [clause (first pair) kind (second pair)]
        (cond (equals kind :defaults)
              (do
                (when (any? (fn [o] (equals (first (%assume (or Seq nil) o)) :defaults)) (deref options))
                  (%flowm-fail name clause "defaults is given twice; a flow has at most one (defaults :key value ...) clause"
                               "Put all the keys in one defaults clause."))
                (swap! options (fn [xs] (append (%assume (or Seq nil) xs) (list (list :defaults (%flowm-defaults-form name clause (deref ids))))))))
              (equals kind :open)
              (let [side (first (%assume (or Seq nil) clause))]
                (when (any? (fn [o] (equals (first (%assume (or Seq nil) o)) side)) (deref options))
                  (%flowm-fail name clause (str side " is given twice") (str "Put all the ports in one " side " map.")))
                (unless (= (%flow-count clause) 2)
                  (%flowm-fail name clause (str "malformed clause " (pr-str clause)) (str "Write (" side " {port id}).")))
                (swap! options (fn [xs] (append (%assume (or Seq nil) xs) (list (list side `'~(second (%assume (or Seq nil) clause))))))))
              :else nil)))
    `(do (def ~name
           (%flow-assemble '~name
                           (hash-map ~@(apply concat (deref options)))
                           (list ~@(deref items))
                           (list ~@(deref tunings))
                           '~(deref places)
                           '~clauses))
       ~name)))

; (pipeline name source step...) is a flow of one line: the source, then the steps, each reading the one before.
(defmacro pipeline [name & forms]
  "Defines name as a linear flow graph: (pipeline name source (ch/map f :parallel 4) (ch/filter ok?) (ch/each save)). Each step is written as in a ->> chain, with ch/ or flow/ names, and reads the one before; node ids come from the function names."
  `(flow ~name (pipeline ~@forms)))

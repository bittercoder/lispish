(needs collections sequences strings binding errors types ordering assume)

; A flow is plain data: a map of nodes and the edges between them, which nothing runs. This file builds that data and
; says what is wrong with it. See the page on the flow graph (site/flow-spec.md) for the shapes.

; ---- shapes

; What strict mode takes a graph and its parts to be. flow/validate checks a caller's data and says what is wrong with
; it, so these are only ever %assume'd, never declared on a parameter.
(deftype %Edge {:from Symbol :port (or Keyword nil) :into (or Keyword nil) :buffer (or Integer nil)
                :overflow (or Keyword nil)})
(deftype %Node {:kind Keyword :op (or Keyword nil) :in (Vector %Edge) :fn Any :loc Any :label (or String nil)
                :graph (or Map nil) :opts (or Map nil)})
(deftype %Graph {:name Any :order (Vector Symbol) :nodes (Map Symbol %Node) :defaults (or Map nil)
                 :policies (or (Vector Map) nil) :inputs (or Map nil) :outputs (or Map nil)})
; What a program calls the graph that flow and pipeline give.
(deftype Flow {:name Any :order (Vector Symbol) :nodes (Map Symbol Map) :defaults (or Map nil)
               :policies (or (Vector Map) nil) :inputs (or Map nil) :outputs (or Map nil)})
(deftype %Problem {:code Keyword :node Any :loc Any :detail String :data Any :level Keyword :message String})
(deftype %Context {:graph Map :name Any :prefix String :nodes (Map Symbol %Node) :order (Vector Symbol)
                   :edges (Seq %Edge) :readers (Map Symbol (Seq Map)) :open-in (Seq Any) :open-out (Seq Any)})

; ---- problems

; What FlowInvalid carries: a vector of problem maps, each {:code :node :message :loc :data :level}.
(defexception FlowInvalid [Problems])

; The words of a message: "flow g: node m: text", with the parts that are known.
(defn %flow-text [name node detail]
  (str "flow" (if (some? name) (str " " name) "") ": " (if (some? node) (str "node " node ": ") "") detail))

(defn %flow-problem [name code node loc detail data]
  (hash-map :code code :node node :loc loc :detail detail :data data :level :error
            :message (%flow-text name node detail)))

; What to do about each kind of problem.
(def %flow-hints
  (hash-map
   :unbound-input "The :in of a node names other nodes of the flow."
   :unread-output "Read the node from another with :in, or end the line with a sink, as in (out (flow/sink ch) :in node)."
   :cycle "Remove one of the :in references, so that items only go one way."
   :input-arity "Give the node as many :in references as its kind takes."
   :port-not-offered "Read a node as id, and one of its ports as [id :port]."
   :bad-option "Remove the option, or give it a value it takes."
   :missing-fn "Make the node with a flow/ function and its arguments, as in (flow/map f)."
   :dead-letter-no-destination "Give the flow a place for them, as in (defaults :dead-letter ch)."
   :bad-subflow "Name nodes of the flow in :inputs and :outputs, and ports of the subflow in :into."
   :unknown-kind "Make the node with one of the flow/ functions, such as flow/map."
   :bad-order "Build the graph with flow/add-node, which keeps :nodes and :order together."
   :duplicate-id "Give one of the nodes another id."
   :reserved-id "Give the node another id."
   :bad-id "Name the node with a symbol, as in (parse (flow/map f) :in source)."
   :unknown-node "Name a node of the flow as a symbol, as in 'parse."))

(defn %flow-no-place [p] (list nil nil nil nil))

; Throws FlowInvalid as one diagnostic with a mark for each problem. where gives (form written meant) for a problem: the
; code it is in, or nil, and a misspelt name with what was meant, or the function to wrap the code in. An output that goes unread because another node's
; input is misspelt is left out of what is said, though not out of the Problems.
(defn %flow-report [problems where] :returns Nothing
  (%assume Nothing
           (let [problems (%assume (Seq %Problem) problems)
                 misspelt? (any? (fn [p] (equals (get p :code) :unbound-input)) problems)
                 said (if misspelt? (filter (fn [p] (not (equals (get p :code) :unread-output))) problems) problems)
                 message (join "; " (map (fn [p] (get p :message)) said))]
             (%flow-raise message
                          (new FlowInvalid message (apply vector problems))
                          (map (fn [p]
                                 (let [at (%assume (Seq Any) (where p))]
                                   (list (first at)
                                         (str (if (some? (get p :node)) (str "node " (get p :node) ": ") "") (get p :detail))
                                         (if (some? (nth 2 at))
                                             "Did you mean:"
                                             (?? (get (get p :data) :hint) (get %flow-hints (get p :code))))
                                         (nth 1 at)
                                         (nth 2 at))))
                               said)))))

(defn %flow-throw [problems] :returns Nothing
  (%flow-report problems %flow-no-place))

(defn %flow-fail [name code node loc detail data] :returns Nothing
  (%flow-throw (list (%flow-problem name code node loc detail data))))

; ---- small helpers

; count of an empty vector fails, so this is used instead
(defn %flow-count [xs]
  (let [xs (%assume (or Seq nil) xs)]
    (if (empty? xs) 0 (count xs))))
; A function, where data is also accepted: a vector, set or other lookup is taken as data.
(defn %flow-code? [x] :returns Boolean (%assume Boolean (and (%function? x) (not (%assume Boolean (%lookup? x))))))
(defn %flow-nat? [x] :returns Boolean (and (integer? x) (not (neg? x))))
(defn %flow-pos? [x] :returns Boolean (and (integer? x) (pos? x)))
(defn %flow-bool? [x] :returns Boolean (or (equals x true) (equals x false)))
(defn %flow-vec [xs] (%assume Vector (apply vector (%assume (or Seq nil) xs))))
(defn %flow-kw-name [k] (.Substring (str k) 1))

; (:a 1 :b 2) -> {:a 1 :b 2}
(defn %flow-pairs [xs]
  (let [xs (%assume (or Seq nil) xs)]
    (cond (empty? xs) {}
          (empty? (rest xs)) (raise-error (str "flow: an option has no value: " (pr-str (first xs))))
          :else (assoc (%flow-pairs (rest (rest xs))) (first xs) (second xs)))))

; ---- input references

(def %flow-overflows #{:block :slide :drop})

(defn %flow-edge [from port into buffer overflow]
  (hash-map :from from :port port :into into :buffer buffer :overflow overflow))

(defn %flow-ref-error [original detail]
  (%flow-fail nil :bad-reference nil nil (str "input reference " (pr-str original) ": " detail) {}))

; The producer and port a reference starts with: id or [id :port].
(defn %flow-ref-head [x original] :returns Seq
  (%assume Seq
           (cond (symbol? x) (list x nil)
                 (and (vector? x) (= (%flow-count x) 2) (symbol? (nth 0 x)) (keyword? (nth 1 x))) (list (nth 0 x) (nth 1 x))
                 (vector? x) (%flow-ref-error original "a port reference is [id :port], with a keyword for the port")
                 :else (%flow-ref-error original "expected an id, [id :port] or (ref options...)"))))

(defn %flow-ref-options [edge opts original] :returns Map
  (%assume Map
           (let [opts (%assume (or Seq nil) opts)
                 edge (%assume Map edge)]
             (cond (empty? opts) edge
                   (equals (first opts) :buffer)
                   (let [n (second opts)]
                     (unless (and (not (empty? (rest opts))) (%flow-nat? n))
                       (%flow-ref-error original ":buffer needs a size of 0 or more"))
                     (let [word (if (and (not (empty? (rest (rest opts)))) (has? %flow-overflows (nth 2 opts))) (nth 2 opts) nil)]
                       (when (and (some? word) (not (equals word :block)) (zero? n))
                         (%flow-ref-error original (str word " needs a buffer of at least 1")))
                       (%flow-ref-options (assoc (assoc edge :buffer n) :overflow word)
                                          (if (some? word) (drop 3 opts) (drop 2 opts)) original)))
                   (equals (first opts) :into)
                   (if (and (not (empty? (rest opts))) (keyword? (second opts)))
                       (%flow-ref-options (assoc edge :into (second opts)) (drop 2 opts) original)
                       (%flow-ref-error original ":into needs a keyword, the input port"))
                   (has? %flow-overflows (first opts))
                   (%flow-ref-error original (str (first opts) " must follow :buffer and a size, as in :buffer 10 " (first opts)))
                   :else (%flow-ref-error original (str "unknown option " (pr-str (first opts))))))))

(defn flow/ref
  "Makes the canonical edge map of an input reference: an id, [id :port], or either in a list with :buffer n and :slide, :drop or :block, and :into port. An edge map is filled in."
  [x] :returns Map
  (%assume Map
           (cond (hash-map? x)
                 (if (symbol? (get x :from))
                     (%flow-edge (get x :from) (get x :port) (get x :into) (get x :buffer) (get x :overflow))
                     (%flow-ref-error x "an edge needs :from, the id of a node"))
                 (list? x)
                 (if (empty? x)
                     (%flow-ref-error x "expected an id, [id :port] or (ref options...)")
                     (let [head (%flow-ref-head (first x) x)]
                       (%flow-ref-options (%flow-edge (first head) (second head) nil nil nil) (rest x) x)))
                 :else (let [head (%flow-ref-head x x)]
                         (%flow-edge (first head) (second head) nil nil nil)))))

; ---- the stage table

; op -> entry. An entry says how a node is written, what it may be given, and what it makes.
(def %flow-stages (atom {}))

(defn flow/stages
  "The table of node operations: a map from op keyword to its entry, as defstage wrote it."
  [] :returns Map
  (%assume Map (deref %flow-stages)))

(defn flow/stage
  "The table entry of an op keyword, or nil."
  [op] :returns (or Map nil)
  (%assume (or Map nil) (get (deref %flow-stages) op)))

(defn %flow-register! [entry]
  (swap! %flow-stages (fn [table] (assoc (%assume Map table) (get (%assume Map entry) :op) entry))))

(defn flow/stage-run!
  "Gives the op the function that runs it. A later package attaches the eager and the running version here."
  [op f]
  (swap! %flow-stages (fn [table] (let [table (%assume (Map Keyword Map) table)]
                                    (assoc table op (assoc (?? (get table op) {}) :run f))))))

; A keyword from a name.
(defn %flow-kw [name] :returns Keyword (new Lispish.KeywordValue (str name)))

; The descriptor of a call: positional arguments in the entry's :args order, then option pairs. The argument the entry
; names as :fn-arg is the node's :fn (its :graph for a subflow), and the others go among its options, by name.
(defn %flow-describe [entry args]
  (let [entry (%assume Map entry)
        args (%assume (or Seq nil) args)
        names (%assume (or Seq nil) (get entry :args))
        n (%flow-count names)
        kind (get entry :kind)
        fn-arg (get entry :fn-arg)]
    (when (< (%flow-count args) n)
      (raise-error (str "flow/" (%flow-kw-name (get entry :op)) " needs " n " argument(s): " (join " " names))))
    (let [positional (reduce (fn [m i] (assoc m (nth i names) (nth i args))) {} (range 0 n))
          opts (reduce (fn [m name] (if (equals name fn-arg) m (assoc m (%flow-kw name) (get positional name))))
                       (%flow-pairs (drop n args)) names)
          base (if (equals kind :stage) (hash-map :kind :stage :op (get entry :op)) (hash-map :kind kind))]
      (let [node (assoc (if (some? fn-arg)
                            (assoc base (if (equals kind :subflow) :graph :fn) (get positional fn-arg))
                            base)
                        :opts (dissoc opts :ports))]
        (if (some? (get opts :ports)) (assoc node :ports (get opts :ports)) node)))))

; (defstage name :kind k :op op :args (arg...) :fn-arg arg :opts (option...) :output o :doc "..." :run f) records the
; entry in the table and defines flow/name, which makes a descriptor of the node from its arguments and options. The
; :args and :opts are not evaluated.
(defn %one-of? [x items] (any? (fn [item] (equals item x)) (%assume (or Seq nil) items)))

(defmacro defstage [name & plist]
  "Records a node operation in the stage table and defines flow/name, which gives the descriptor of such a node. Give :kind, :op, :args, :opts, :output and :doc, and optionally :fn-arg and :run."
  (let [entry (%flow-pairs plist)
        doc (get entry :doc)
        fn-name (symbol (str "flow/" name))]
    (doseq [option (keys entry)]
      (unless (%one-of? option '(:kind :op :args :fn-arg :opts :output :doc :run))
        (%unknown-word option "Unknown option" (str "defstage: unknown option " (pr-str option))
                       (str "defstage has no " (pr-str option) " option")
                       '(:kind :op :args :fn-arg :opts :output :doc :run) "options")))
    `(do (%flow-register!
          (hash-map :kind ~(get entry :kind) :op ~(get entry :op) :args '~(?? (get entry :args) '())
                    :fn-arg '~(get entry :fn-arg) :opts '~(get entry :opts) :output ~(get entry :output)
                    :doc ~doc :run ~(get entry :run)))
       (defn ~fn-name [& ~'args]
         ~doc
         (%flow-describe (flow/stage ~(get entry :op)) ~'args)))))

; ---- the nodes

(defstage source
  :kind :source :op :source :args (x) :fn-arg x
  :opts (:buffer :overflow :close-source :id :label :doc) :output :one
  :doc "A source node: x is a channel, a sequence, or an async function that gives the next item, with nil to end.")

(defstage map
  :kind :stage :op :map :args (f) :fn-arg f
  :opts (:parallel :ordered :buffer :overflow :drop-if :retry :backoff :on-error :id :label :doc) :output :one
  :doc "A stage node with one item out, (f item), for each item in.")

(defstage filter
  :kind :stage :op :filter :args (pred) :fn-arg pred
  :opts (:parallel :ordered :buffer :overflow :drop-if :retry :backoff :on-error :id :label :doc) :output :one
  :doc "A stage node that passes the items for which pred is true.")

(defstage mapcat
  :kind :stage :op :mapcat :args (f) :fn-arg f
  :opts (:parallel :ordered :buffer :overflow :drop-if :retry :backoff :on-error :id :label :doc) :output :one
  :doc "A stage node that emits the items of the sequence (f item) in order, for each item in.")

(defstage batch
  :kind :stage :op :batch :args (size)
  :opts (:size :timeout :buffer :overflow :on-error :id :label :doc) :output :one
  :doc "A stage node that emits vectors of up to size items, and the rest when its input ends; :timeout ms emits a partial one.")

(defstage distinct
  :kind :stage :op :distinct :args ()
  :opts (:by :buffer :overflow :on-error :id :label :doc) :output :one
  :doc "A stage node that passes an item the first time it is seen; :by key-fn compares (key-fn item).")

(defstage each
  :kind :stage :op :each :args (f) :fn-arg f
  :opts (:parallel :buffer :drop-if :retry :backoff :on-error :id :label :doc) :output :none
  :doc "A stage node that calls (f item) for effect and emits nothing, so it ends a branch.")

(defstage split
  :kind :split :op :split :args (classify) :fn-arg classify
  :opts (:ports :buffer :overflow :drop-if :retry :backoff :on-error :id :label :doc) :output :ports
  :doc "A split node: each item goes to the port (classify item) gives, one of the keywords of :ports.")

(defstage merge
  :kind :merge :op :merge :args ()
  :opts (:buffer :overflow :id :label :doc) :output :one
  :doc "A merge node: reads two or more inputs and emits items as they arrive.")

(defstage mult
  :kind :mult :op :mult :args ()
  :opts (:buffer :overflow :id :label :doc) :output :taps
  :doc "A mult node: copies every item to each of its consumers.")

(defstage pub
  :kind :pub :op :pub :args (key-fn) :fn-arg key-fn
  :opts (:ports :buffer :overflow :id :label :doc) :output :topics
  :doc "A pub node: sends each item to the consumers of the topic (key-fn item).")

(defstage sink
  :kind :sink :op :sink :args (x) :fn-arg x
  :opts (:close-sink :parallel :retry :backoff :on-error :id :label :doc) :output :none
  :doc "A sink node: x is a channel to put items to, or a function called for effect on each.")

(defstage subflow
  :kind :subflow :op :subflow :args (graph) :fn-arg graph
  :opts (:id :label :doc) :output :ports
  :doc "A subflow node: embeds a graph whose :inputs and :outputs name its open ends.")

; ---- nodes and graphs

(defn flow/node
  "Completes a descriptor into a node: its inputs from the input references, and from an optional map of :id, :label, :doc, :loc and :form its label, docstring, location and source form. The docstring says in a sentence what the node is for, and the renderers show it."
  [descriptor refs & more] :returns Map
  (let [descriptor (%assume (or Map nil) descriptor)
        info (%assume Map (?? (first more) {}))
        opts (%assume Map (?? (get descriptor :opts) {}))
        label (?? (get opts :label) (get info :label) (if (some? (get info :id)) (str (get info :id)) nil))
        doc (?? (get opts :doc) (get info :doc))
        node (assoc (assoc descriptor :opts (dissoc (dissoc (dissoc opts :label) :id) :doc))
                    :in (%flow-vec (map flow/ref (%assume (or Seq nil) refs))))]
    (when (and (some? doc) (not (string? doc)))
      (raise-error (str "a docstring is a string, but the :doc of " (if (some? (get info :id)) (str "node " (get info :id)) "a node") " is " (pr-str doc))
                   :label "the :doc is not a string"
                   :hint "Write the :doc in quotes, or leave it out."))
    (reduce (fn [n k] (if (some? (nth 1 k)) (assoc n (nth 0 k) (nth 1 k)) n))
            node (list (list :label label) (list :doc doc) (list :loc (get info :loc)) (list :form (get info :form))))))

(defn flow/graph
  "An empty graph of the name."
  [name
   &key (doc nil "a sentence on what the flow is for")
   (defaults {} "the policy of a node that sets none of its own")
   (policies [] "rules of policy for several nodes")
   (inputs {} "the inputs it has as a subflow, each a name and the node it feeds")
   (outputs {} "the outputs it has as a subflow, each a name and the node it is from")]
  (let [graph (hash-map :name name :order [] :nodes {}
                        :defaults (?? defaults {}) :policies (?? policies [])
                        :inputs (?? inputs {}) :outputs (?? outputs {}))]
    (when (and (some? doc) (not (string? doc)))
      (raise-error (str "a docstring is a string, but the :doc of flow " name " is " (pr-str doc))))
    (if (some? doc) (assoc graph :doc doc) graph)))

(defn %flow-graph? [x] :returns Boolean (and (hash-map? x) (has? x :nodes)))

(def %flow-reserved-ids '(defaults on-error flow))

(defn %flow-where [loc] :returns Any (?? loc "an unknown place"))

(defn flow/append-node
  "The graph with the node added last, under the id. A duplicate or reserved id fails at once, as these make the graph ill-defined."
  [graph id node] :returns Map
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume %Graph graph)
        node (%assume %Node node)
        name (get graph :name)
        loc (get node :loc)]
    (unless (symbol? id)
      (%flow-fail name :bad-id nil loc (str "a node id must be a symbol, such as parse or step-1, but this is " (pr-str id)) (hash-map :id id)))
    (when (any? (fn [r] (equals r id)) %flow-reserved-ids)
      (%flow-fail name :reserved-id id loc (str "the id " (pr-str (str id)) " cannot be used for a node: it begins a clause of the flow form. Give the node another name") (hash-map :id id)))
    (when (.Contains (str id) "/")
      (%flow-fail name :reserved-id id loc (str "the id " (pr-str (str id)) " cannot be used for a node, because / is how a subflow's nodes are told apart. Leave out the /") (hash-map :id id)))
    (when (has? (get graph :nodes) id)
      (%flow-fail name :duplicate-id id loc
                  (str "the id " (pr-str (str id)) " is used by two nodes (first at " (%flow-where (get (get (get graph :nodes) id) :loc))
                       ", again at " (%flow-where loc) "). Give one of them another name")
                  (hash-map :id id)))
    (assoc (assoc graph :nodes (assoc (get graph :nodes) id node))
           :order (%flow-vec (append (get graph :order) (list id))))))

; ---- validation

(def flow/kinds '(:source :stage :split :merge :mult :pub :sink :subflow))

(defn %flow-backoff? [x] :returns Boolean
  (or (%flow-nat? x)
      (and (hash-map? x) (every? (fn [k] (has? #{:initial :factor :max} k)) (keys (%assume Map x)))
           (every? (fn [v] (and (number? v) (not (neg? v)))) (vals (%assume Map x))))))

(defn %flow-ports? [x] :returns Boolean
  (and (vector? x) (not (empty? (%assume (Seq Any) x))) (every? keyword? (%assume (Seq Any) x)) (= (%flow-count (apply set (%assume (Seq Any) x))) (%flow-count (%assume (Seq Any) x)))))

; option -> a test, and what a value must be.
(def %flow-option-specs
  (hash-map :parallel (list %flow-pos? "a whole number of 1 or more")
            :ordered (list %flow-bool? "true or false")
            :buffer (list %flow-nat? "a whole number of 0 or more")
            :overflow (list (fn [x] (has? %flow-overflows x)) ":block, :slide or :drop")
            :drop-if (list %function? "a function")
            :retry (list %flow-nat? "a whole number of 0 or more")
            :backoff (list %flow-backoff? "milliseconds, or a map of :initial, :factor and :max")
            :on-error (list (fn [x] (has? #{:fail-flow :skip :dead-letter} x)) ":fail-flow, :skip or :dead-letter")
            :dead-letter (list (fn [x] true) "a channel or the id of a sink")
            :id (list symbol? "a symbol")
            :label (list string? "a string")
            :size (list %flow-pos? "a whole number of 1 or more")
            :timeout (list %flow-pos? "a whole number of milliseconds, 1 or more")
            :by (list %function? "a function")
            :ports (list %flow-ports? "a vector of distinct keywords")
            :close-source (list %flow-bool? "true or false")
            :close-sink (list %flow-bool? "true or false")))

(defn flow/options
  "The vocabulary of node options: a map from option keyword to a description of the values it takes."
  []
  (reduce (fn [m k] (assoc m k (second (%assume (Seq Any) (get %flow-option-specs k))))) {} (keys %flow-option-specs)))

(defn %flow-by-text [xs]
  (sort (fn [a b] (< (System.String:CompareOrdinal (str a) (str b)) 0)) (%assume (or Seq nil) xs)))

(def %flow-defaults-keys '(:buffer :overflow :on-error :dead-letter :parallel :ordered))

(def flow/default-options
  (hash-map :buffer 16 :overflow :block :on-error :fail-flow :parallel 1 :ordered true))

(defn %flow-offer
  "How a node's outputs are shaped: a map of :shape (:none :single :ports :taps :topics) and :ports."
  [node]
  (let [node (%assume %Node node)
        kind (get node :kind)]
    (cond (equals kind :sink) (hash-map :shape :none)
          (equals kind :split) (hash-map :shape :ports :ports (?? (get node :ports) []))
          (equals kind :mult) (hash-map :shape :taps)
          (equals kind :pub) (hash-map :shape :topics :ports (get node :ports))
          (equals kind :subflow)
          (hash-map :shape :ports
                    :ports (%flow-vec (%flow-by-text (keys (%assume Map (?? (get (?? (get node :graph) {}) :outputs) {}))))))
          (and (equals kind :stage) (equals (get (flow/stage (get node :op)) :output) :none)) (hash-map :shape :none)
          :else (hash-map :shape :single))))

(defn %flow-kind-word [node] :returns String (%flow-kw-name (get node :kind)))

(defn %flow-port-names [ports] (join " " (map str (%assume (or Seq nil) ports))))

(defn %flow-closest
  "The nearest of the ids within edit distance 2 of id, or nil."
  [id ids] :returns Any
  (let [scored (map (fn [other] (list other (%flow-distance (str id) (str other)))) (%assume (or Seq nil) ids))
        near (filter (fn [s] (<= (second s) 2)) scored)]
    (if (empty? near)
        nil
        (first (reduce (fn [best s] (if (< (second s) (second best)) s best)) (first near) (rest near))))))

(defn %flow-distance [a b] :returns Integer
  (%assume Integer
           (let [a (%assume String a)
                 b (%assume String b)
                 la (.Length a) lb (.Length b)]
             (nth lb
                  (reduce (fn [row i]
                            (let [row (%assume (Vector Integer) row)]
                              (reduce (fn [new j]
                                        (let [new (%assume (Seq Integer) new)]
                                          (let [cost (if (equals (.Substring a (- i 1) 1) (.Substring b (- j 1) 1)) 0 1)]
                                            (append new (list (min (+ (%assume Integer (nth (- j 1) row)) cost)
                                                                   (+ (%assume Integer (nth j row)) 1)
                                                                   (+ (%assume Integer (last new)) 1)))))))
                                      (list i) (range 1 (+ lb 1)))))
                          (range 0 (+ lb 1)) (range 1 (+ la 1)))))))

; What the checks share: the graph's names, who reads whom, and how a problem is made.
(defn %flow-context [graph name prefix]
  (let [graph (%assume %Graph graph)
        nodes (get graph :nodes)
        order (get graph :order)
        edges (%assume (or Seq nil) (apply concat
                                           (map (fn [id]
                                                  (map (fn [e] (assoc e :to id)) (get (%assume %Node (get nodes id)) :in)))
                                                (filter (fn [id] (has? nodes id)) order))))]
    (hash-map :graph graph :name name :prefix prefix :nodes nodes :order order
              :edges edges
              :readers (reduce (fn [m e]
                                 (let [m (%assume (Map Symbol (Seq Map)) m)]
                                   (assoc m (get e :from) (append (?? (get m (get e :from)) '()) (list e)))))
                               {} (%assume (Seq %Edge) edges))
              :open-in (vals (%assume Map (get graph :inputs))) :open-out (vals (%assume Map (get graph :outputs))))))

(defn %flow-shown [ctx id] (if (some? id) (symbol (str (get ctx :prefix) id)) nil))

(defn %flow-p [ctx code id detail data]
  (%flow-problem (get ctx :name) code (%flow-shown ctx id)
                 (if (some? id) (get (get (get ctx :nodes) id) :loc) nil) detail data))

(defn %flow-warn [ctx code id detail data] (assoc (%flow-p ctx code id detail data) :level :warning))

(defn %flow-known-kind? [node] :returns Boolean
  (let [kind (get node :kind)]
    (and (any? (fn [k] (equals k kind)) flow/kinds)
         (or (not (equals kind :stage))
             (equals (get (flow/stage (get node :op)) :kind) :stage)))))

(defn %flow-valid-options [node] :returns Any
  (let [entry (flow/stage (if (equals (get node :kind) :stage) (get node :op) (get node :kind)))]
    (get entry :opts)))

(defn %flow-what [node]
  (if (equals (get node :kind) :stage)
      (str (%flow-kw-name (get node :op)) " stage")
      (%flow-kind-word node)))

(defn %flow-value-problems [ctx id opts valid what] :returns (or Seq nil)
  (let [opts (%assume (or Map nil) opts)
        valid (%assume (or Seq nil) valid)]
    (%assume (or Seq nil) (apply concat
                                 (map (fn [k]
                                        (let [v (get opts k) spec (%assume (or (Seq Any) nil) (get %flow-option-specs k))]
                                          (cond (nil? v) '()
                                                (not (any? (fn [o] (equals o k)) valid))
                                                (list (%flow-p ctx :bad-option id
                                                               (str "option " k " is not valid for a " what "; the valid options are "
                                                                    (%flow-port-names valid))
                                                               (hash-map :option k)))
                                                (and (some? spec) (not (%assume Boolean ((%assume Function (first spec)) v))))
                                                (list (%flow-p ctx :bad-option id
                                                               (str "option " k " must be " (second spec) ", got " (pr-str v)) (hash-map :option k)))
                                                :else '())))
                                      (%flow-by-text (keys opts)))))))

(defn %flow-node-option-problems [ctx id node]
  (let [node (%assume %Node node)
        opts (if (some? (get node :ports)) (assoc (%assume Map (?? (get node :opts) {})) :ports (get node :ports)) (%assume Map (?? (get node :opts) {})))]
    (concat
     (%flow-value-problems ctx id opts (%flow-valid-options node) (%flow-what node))
     (if (and (equals (get node :kind) :split) (nil? (get node :ports)))
         (list (%flow-p ctx :bad-option id "option :ports is required for a split: the keywords it offers" (hash-map :option :ports)))
         '()))))

; ---- the checks of one node, each giving a list of problems, in the order of the codes

(defn %flow-check-kind [ctx id node]
  (if (%flow-known-kind? node)
      '()
      (list (%flow-p ctx :unknown-kind id
                     (str "unknown kind " (pr-str (get node :kind))
                          (if (equals (get node :kind) :stage) (str " with op " (pr-str (get node :op))) "")
                          "; the kinds are " (%flow-port-names flow/kinds)
                          "; the stage ops are "
                          (%flow-port-names (%flow-by-text (map (fn [e] (get e :op))
                                                                (filter (fn [e] (equals (get e :kind) :stage))
                                                                        (vals (flow/stages)))))))
                     (hash-map :kind (get node :kind) :op (get node :op))))))

(defn %flow-check-unbound [ctx id node] :returns (or Seq nil)
  (%assume (or Seq nil) (apply concat
                               (map (fn [e]
                                      (if (has? (get ctx :nodes) (get e :from))
                                          '()
                                          (let [near (%flow-closest (get e :from) (get ctx :order))]
                                            (list (%flow-p ctx :unbound-input id
                                                           (str "input " (pr-str (str (get e :from))) " is not a node"
                                                                (if (some? near) (str "; did you mean " (pr-str (str near)) "?") ""))
                                                           (hash-map :from (get e :from) :near near))))))
                                    (get (%assume %Node node) :in)))))

(defn %flow-port-problem [ctx id producer-id producer e] :returns (or Seq nil)
  (%assume (or Seq nil)
           (let [port (get e :port)
                 offer (%flow-offer producer)
                 shape (get offer :shape)
                 ports (%assume (or (Seq Any) nil) (get offer :ports))
                 word (%flow-kind-word producer)
                 problem (fn [detail] (list (%flow-p ctx :port-not-offered id detail (hash-map :from producer-id :port port))))]
             (cond (equals shape :none) (problem (str word " " producer-id " has no output to read"))
                   (or (equals shape :single) (equals shape :taps))
                   (if (some? port) (problem (str "port " port " of " word " " producer-id " is not offered: " word " " producer-id " offers no ports")) '())
                   (equals shape :topics)
                   (cond (nil? port) (problem (str word " " producer-id " needs a topic: read it as [" producer-id " :topic]"))
                         (and (some? ports) (not (equals port :other)) (not (any? (fn [p] (equals p port)) ports)))
                         (problem (str "port " port " of " word " " producer-id " is not offered: " word " " producer-id " offers " (%flow-port-names ports)))
                         :else '())
                   :else
                   (cond (and (nil? port) (= (%flow-count ports) 1) (equals (get producer :kind) :subflow)) '()
                         (and (some? port) (any? (fn [p] (equals p port)) ports)) '()
                         :else (problem (str (if (some? port) (str "port " port " of ") "no port of ") word " " producer-id
                                             " is read, but " word " " producer-id " offers " (%flow-port-names ports))))))))

(defn %flow-check-ports [ctx id node] :returns (or Seq nil)
  (%assume (or Seq nil) (apply concat
                               (map (fn [e]
                                      (let [producer (get (get ctx :nodes) (get e :from))]
                                        (if (and (some? producer) (%flow-known-kind? producer))
                                            (%flow-port-problem ctx id (get e :from) producer e)
                                            '())))
                                    (get (%assume %Node node) :in)))))

; how many inputs a kind takes: (min max), max nil for no limit
(defn %flow-arity [node]
  (let [kind (get node :kind)]
    (cond (equals kind :source) '(0 0)
          (equals kind :merge) '(1 nil)
          (equals kind :subflow)
          (let [n (%flow-count (keys (%assume Map (?? (get (?? (get node :graph) {}) :inputs) {}))))] (list n n))
          :else '(1 1))))

(defn %flow-plural [n word] (str n " " word (if (= n 1) "" "s")))

(defn %flow-open-inputs [ctx id] (if (any? (fn [x] (equals x id)) (get (%assume %Context ctx) :open-in)) 1 0))

(defn %flow-effective-inputs [ctx id node] (+ (%flow-count (get (%assume %Node node) :in)) (%flow-open-inputs ctx id)))

(defn %flow-check-arity [ctx id node]
  (let [arity (%flow-arity node)
        low (first arity)
        high (second arity)
        got (%flow-effective-inputs ctx id node)
        article (str "a " (%flow-kind-word node))]
    (cond (and (some? high) (= low high) (not (= got low)))
          (list (%flow-p ctx :input-arity id
                         (str article " takes " (if (= low 0) "no input" (str "exactly " (%flow-plural low "input")))
                              ", got " got)
                         (hash-map :expected arity :got got)))
          (and (nil? high) (< got low))
          (list (%flow-p ctx :input-arity id (str article " takes " low " or more inputs, got " got) (hash-map :expected arity :got got)))
          (and (equals (get node :kind) :merge) (= got 1))
          (list (%flow-warn ctx :merge-one-input id "a merge of one input is valid but pointless" {}))
          :else '())))

; The ids from the start of xs up to and including the first that is id.
(defn %flow-take-to [id xs]
  (let [xs (%assume (or Seq nil) xs)]
    (if (equals (first xs) id) (list id) (cons (first xs) (%flow-take-to id (rest xs))))))

(defn %flow-visit [id path colour succ found] :returns Any
  (let [colour (%assume Atom colour)
        found (%assume Atom found)]
    (swap! colour (fn [m] (assoc (%assume Map m) id :grey)))
    (doseq [n (%assume Seq (succ id))]
      (let [state (get (%assume Map (deref colour)) n)]
        (cond (equals state :grey)
              (swap! found (fn [xs] (append (%assume Seq xs) (list (reverse (%flow-take-to n (cons id (%assume Seq path))))))))
              (nil? state) (%flow-visit n (cons id (%assume Seq path)) colour succ found)
              :else nil)))
    (swap! colour (fn [m] (assoc (%assume Map m) id :black)))))

; The cycles of the graph, as a map from the node each starts at to its problems. A cycle is shown as the ids round it,
; starting at the earliest in the order.
(defn %flow-cycles [ctx]
  (let [ctx (%assume %Context ctx)
        order (get ctx :order)
        index (reduce (fn [m i] (assoc m (nth i order) i)) {} (range 0 (%flow-count order)))
        succ (fn [id] (map (fn [e] (get e :to)) (%assume Seq (?? (get (get ctx :readers) id) '()))))
        colour (atom {})
        found (atom '())]
    (doseq [id order]
      (when (and (has? (get ctx :nodes) id) (nil? (get (deref colour) id)))
        (%flow-visit id '() colour succ found)))
    (reduce (fn [m cycle]
              (let [m (%assume (Map Symbol Seq) m)
                    cycle (%assume (Seq Symbol) cycle)
                    start (reduce (fn [best i] (if (< (get index (nth i cycle)) (get index (nth best cycle))) i best))
                                  0 (range 0 (%flow-count cycle)))
                    rotated (append (drop start cycle) (take start cycle))
                    first-id (first rotated)]
                (assoc m first-id
                       (append (%assume Seq (?? (get m first-id) '()))
                               (list (%flow-p ctx :cycle first-id
                                              (str "cycle " (join " -> " (map str (append rotated (list first-id))))
                                                   "; feedback loops are not allowed")
                                              (hash-map :cycle rotated)))))))
            {} (%assume Seq (deref found)))))

(defn %flow-reads? [ctx id port]
  (any? (fn [e] (equals (get e :port) port)) (%assume Seq (?? (get (get (%assume %Context ctx) :readers) id) '()))))

(defn %flow-read-at-all? [ctx id] :returns Boolean
  (or (not (empty? (%assume Seq (?? (get (get (%assume %Context ctx) :readers) id) '()))))
      (any? (fn [x] (equals x id)) (get (%assume %Context ctx) :open-out))))

(def %flow-unread-hint "; connect it or end it with a sink")

(defn %flow-check-unread [ctx id node]
  (let [shape (get (%flow-offer node) :shape)
        ports (get (%flow-offer node) :ports)]
    (cond (not (%flow-known-kind? node)) '()
          (equals shape :ports)
          (map (fn [p] (%flow-p ctx :unread-output id (str "output " p " is not read" %flow-unread-hint) (hash-map :port p)))
               (filter (fn [p] (not (%assume Boolean (or (%assume Boolean (%flow-reads? ctx id p))
                                                         (and (equals (get node :kind) :subflow) (= (%flow-count ports) 1) (%flow-reads? ctx id nil))))))
                       (%assume Seq (?? ports '()))))
          (or (equals shape :single) (equals shape :topics))
          (if (%flow-read-at-all? ctx id)
              '()
              (list (%flow-p ctx :unread-output id (str "output is not read" %flow-unread-hint) {})))
          :else '())))

(defn %flow-check-topics [ctx id node]
  (if (and (equals (get node :kind) :pub) (some? (get node :ports)))
      (map (fn [p] (%flow-warn ctx :topic-not-read id (str "topic " p " is declared but never read") (hash-map :port p)))
           (filter (fn [p] (not (%flow-reads? ctx id p))) (%assume Seq (get node :ports))))
      '()))

(defn %flow-check-mult [ctx id node]
  (if (and (equals (get node :kind) :mult) (not (%flow-read-at-all? ctx id)))
      (list (%flow-p ctx :mult-no-taps id "mult has no taps; its items would be lost" {}))
      '()))

(defn %flow-check-edge-options [ctx id node]
  (let [edges (get (%assume %Node node) :in)]
    (concat
     (%assume (or Seq nil) (apply concat
                                  (map (fn [e]
                                         (concat
                                          (%flow-value-problems ctx id (hash-map :buffer (get e :buffer) :overflow (get e :overflow))
                                                                '(:buffer :overflow) "edge")
                                          (if (and (some? (get e :overflow)) (not (equals (get e :overflow) :block)) (some? (get e :buffer)) (zero? (get e :buffer)))
                                              (list (%flow-p ctx :bad-option id (str "option :overflow " (get e :overflow) " needs a buffer of at least 1") {}))
                                              '())))
                                       edges)))
     (%assume (or Seq nil) (apply concat
                                  (map (fn [i]
                                         (let [e (nth i edges)]
                                           (if (any? (fn [x] (and (equals (get x :from) (get e :from)) (equals (get x :port) (get e :port))))
                                                     (take i edges))
                                               (list (%flow-p ctx :bad-option id
                                                              (str "reads " (get e :from) (if (some? (get e :port)) (str " " (get e :port)) "")
                                                                   " more than once; use a mult for two copies of an output")
                                                              (hash-map :from (get e :from))))
                                               '())))
                                       (range 0 (%flow-count edges))))))))

(defn %flow-check-missing-fn [ctx id node]
  (let [kind (get node :kind)
        wanted (cond (equals kind :stage) (get (flow/stage (get node :op)) :fn-arg)
                     (any? (fn [k] (equals k kind)) '(:source :split :pub :sink)) true
                     :else nil)]
    (cond (not (%flow-known-kind? node)) '()
          (and (equals kind :subflow) (not (hash-map? (get node :graph))))
          (list (%flow-p ctx :missing-fn id "subflow has no graph (:graph) to embed" (hash-map :missing :graph)))
          (and (some? wanted) (nil? (get node :fn)))
          (list (%flow-p ctx :missing-fn id (str (%flow-what node) " has no function (:fn) to run") (hash-map :missing :fn)))
          :else '())))

(defn %flow-uses-dead-letter? [opts] :returns Boolean
  (or (equals (get opts :on-error) :dead-letter) (equals (get opts :then) :dead-letter)))

(defn %flow-check-dead-letter [ctx id node]
  (if (and (%flow-uses-dead-letter? (?? (get node :opts) {}))
           (nil? (get (get (get ctx :graph) :defaults) :dead-letter)))
      (list (%flow-p ctx :dead-letter-no-destination id
                     "uses :on-error :dead-letter, but the graph's :defaults have no :dead-letter; set it to a channel or the id of a sink" {}))
      '()))

; Subflow nodes: how the edges meet the inner graph's input ports, and the inner graph's own problems.
(defn %flow-check-subflow [ctx id node]
  (let [node (%assume %Node node)
        graph (get node :graph)]
    (if (not (%assume Boolean (and (equals (get node :kind) :subflow) (hash-map? graph))))
        (if (any? (fn [e] (some? (get e :into))) (get node :in))
            (list (%flow-p ctx :bad-subflow id ":into names an input port of a subflow, and this is not one" {}))
            '())
        (let [ports (%flow-by-text (keys (%assume Map (?? (get (%assume Map graph) :inputs) {}))))
              edges (get node :in)]
          (concat
           (%assume (or Seq nil) (apply concat
                                        (map (fn [i]
                                               (let [e (nth i edges) into (get e :into)]
                                                 (cond (and (nil? into) (> (%flow-count ports) 1))
                                                       (list (%flow-p ctx :bad-subflow id (str "subflow " id " has several input ports, so the edge from " (get e :from) " needs :into one of " (%flow-port-names ports)) {}))
                                                       (and (some? into) (not (any? (fn [p] (equals p into)) ports)))
                                                       (list (%flow-p ctx :bad-subflow id (str "input port " into " is not one of subflow " id "'s: " (%flow-port-names ports)) {}))
                                                       (and (some? into) (any? (fn [x] (equals (get x :into) into)) (take i edges)))
                                                       (list (%flow-p ctx :bad-subflow id (str "input port " into " of subflow " id " is fed twice") {}))
                                                       :else '())))
                                             (range 0 (%flow-count edges)))))
           (%flow-inner-problems ctx id (%assume Map graph)))))))

(defn %flow-inner-problems [ctx id graph] :returns (or Seq Vector nil)
  (%flow-validate graph (get (%assume %Context ctx) :name) (str (get (%assume %Context ctx) :prefix) id "/")))

; What the graph says about its own open ends.
(defn %flow-check-open-ends [ctx] :returns (or Seq nil)
  (let [ctx (%assume %Context ctx)
        nodes (get ctx :nodes) graph (get ctx :graph)]
    (%assume (or Seq nil) (apply concat
                                 (map (fn [side]
                                        (let [ends (%assume Map (get graph side))]
                                          (%assume (or Seq nil) (apply concat
                                                                       (map (fn [port]
                                                                              (let [target (get ends port) node (get nodes target)]
                                                                                (cond (nil? node)
                                                                                      (list (%flow-p ctx :bad-subflow nil (str (%flow-kw-name side) " port " port " names " (if (symbol? target) (pr-str (str target)) (pr-str target)) ", which is not a node") (hash-map :side side :target target)))
                                                                                      (and (equals side :inputs) (equals (get node :kind) :source))
                                                                                      (list (%flow-p ctx :bad-subflow nil (str "input port " port " names the source " target ", which has no input to open") (hash-map :port port)))
                                                                                      :else '())))
                                                                            (%flow-by-text (keys ends)))))))
                                      '(:inputs :outputs))))))

(defn %flow-check-defaults [ctx]
  (let [ctx (%assume %Context ctx)
        graph (get ctx :graph) defaults (%assume Map (get graph :defaults))]
    (concat
     (%flow-value-problems ctx nil defaults %flow-defaults-keys "graph's :defaults")
     (let [dl (get defaults :dead-letter) target (if (symbol? dl) (get (get ctx :nodes) dl) nil)]
       (cond (nil? dl) '()
             (not (symbol? dl)) '()
             (nil? target) (list (%flow-p ctx :bad-option nil (str "option :dead-letter names " (pr-str (str dl)) ", which is not a node") (hash-map :option :dead-letter)))
             (not (equals (get target :kind) :sink)) (list (%flow-p ctx :bad-option nil (str "option :dead-letter names " dl ", which is not a sink") (hash-map :option :dead-letter)))
             :else '()))
     (if (and (equals (get defaults :on-error) :dead-letter) (nil? (get defaults :dead-letter)))
         (list (%flow-p ctx :dead-letter-no-destination nil "the graph's :defaults use :on-error :dead-letter but have no :dead-letter; set it to a channel or the id of a sink" {}))
         '())
     (%assume (or Seq nil) (apply concat
                                  (map (fn [policy]
                                         (let [m (get policy :match)]
                                           (if (or (equals m :all) (keyword? m) (set? m)) '()
                                               (list (%flow-p ctx :bad-option nil (str "a policy's :match must be :all, a kind, a stage op or a set of ids, got " (pr-str m)) (hash-map :option :match))))))
                                       (%assume Seq (?? (get graph :policies) '()))))))))

; Every node's problems, code by code.
(defn %flow-node-problems [ctx cycles id node]
  (if (not (%flow-known-kind? node))
      (%flow-check-kind ctx id node)
      (concat (%flow-check-unbound ctx id node)
              (%flow-check-ports ctx id node)
              (%flow-check-arity ctx id node)
              (%assume Seq (?? (get (%assume Map cycles) id) '()))
              (%flow-check-unread ctx id node)
              (%flow-check-topics ctx id node)
              (%flow-check-mult ctx id node)
              (%flow-check-edge-options ctx id node)
              (%flow-node-option-problems ctx id node)
              (%flow-check-missing-fn ctx id node)
              (%flow-check-dead-letter ctx id node)
              (%flow-check-subflow ctx id node))))

(defn %flow-check-order [ctx]
  (let [ctx (%assume %Context ctx)
        order (get ctx :order) nodes (get ctx :nodes)]
    (concat
     (%assume (or Seq nil) (apply concat
                                  (map (fn [i]
                                         (let [id (nth i order)]
                                           (cond (any? (fn [x] (equals x id)) (take i order))
                                                 (list (%flow-p ctx :duplicate-id id (str "node id " (pr-str (str id)) " is listed twice in :order") {}))
                                                 (not (has? nodes id))
                                                 (list (%flow-p ctx :bad-order id (str "id " (pr-str (str id)) " is in :order but not in :nodes") {}))
                                                 :else '())))
                                       (range 0 (%flow-count order)))))
     (map (fn [id] (%flow-p ctx :bad-order id (str "node " (pr-str (str id)) " is in :nodes but not in :order") {}))
          (filter (fn [id] (not (any? (fn [x] (equals x id)) order))) (%flow-by-text (keys nodes)))))))

(defn %flow-validate [graph name prefix] :returns Vector
  (%assume Vector
           (let [ctx (%flow-context graph name prefix)
                 cycles (%flow-cycles ctx)]
             (apply vector
                    (concat (%flow-check-order ctx)
                            (%flow-check-defaults ctx)
                            (%flow-check-open-ends ctx)
                            (%assume (or Seq nil) (apply concat
                                                         (map (fn [id] (%flow-node-problems ctx cycles id (get (get ctx :nodes) id)))
                                                              (filter (fn [id] (has? (get ctx :nodes) id)) (get (%assume %Context ctx) :order))))))))))

(defn flow/validate
  "A vector of the problems of a graph, each (hash-map :code :node :message :loc :data :level), empty when it is valid. Warnings have :level :warning."
  [graph] :returns Vector
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (%flow-validate graph (get graph :name) ""))

(defn flow/check
  "The graph, if it has no errors; otherwise throws FlowInvalid, with a message that lists every problem on a line. Warnings do not throw."
  [graph] :returns Map
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [errors (filter (fn [p] (equals (get p :level) :error)) (flow/validate graph))]
    (if (empty? errors) graph (%flow-throw errors))))

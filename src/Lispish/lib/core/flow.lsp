(needs collections sequences strings binding errors types ordering)

; A flow is plain data: a map of nodes and the edges between them, which nothing runs. This file builds that data and
; says what is wrong with it. See the flow specification in the site for the shapes.

; ---- problems

; What FlowInvalid carries: a vector of problem maps, each {:code :node :message :loc :data :level}.
(defexception FlowInvalid (Problems))

; The words of a message: "flow g: node m: text", with the parts that are known.
(define (%flow-text name node detail)
  (str "flow" (if name (str " " name) "") ": " (if node (str "node " node ": ") "") detail))

(define (%flow-problem name code node loc detail data)
  (hash-map :code code :node node :loc loc :detail detail :data data :level :error
            :message (%flow-text name node detail)))

(define (%flow-throw problems)
  (throw (new FlowInvalid (join "\n" (map (lambda (p) (get p :message)) problems)) (apply vector problems))))

(define (%flow-fail name code node loc detail data)
  (%flow-throw (list (%flow-problem name code node loc detail data))))

; ---- small helpers

(define (%flow-fn? x) (match x function true _ false))
(define (%flow-nat? x) (and (integer? x) (not (neg? x))))
(define (%flow-pos? x) (and (integer? x) (pos? x)))
(define (%flow-bool? x) (or (equals x true) (equals x false)))
(define (%flow-vec xs) (apply vector xs))
(define (%flow-kw-name k) (.Substring (str k) 1))

; (:a 1 :b 2) -> {:a 1 :b 2}
(define (%flow-pairs xs)
  (cond (empty? xs) {}
        (empty? (rest xs)) (raise-error (str "flow: an option has no value: " (pr-str (first xs))))
        :else (assoc (%flow-pairs (rest (rest xs))) (first xs) (second xs))))

; ---- input references

(define %flow-overflows #{:block :slide :drop})

(define (%flow-edge from port into buffer overflow)
  (hash-map :from from :port port :into into :buffer buffer :overflow overflow))

(define (%flow-ref-error original detail)
  (%flow-fail nil :bad-reference nil nil (str "input reference " (pr-str original) ": " detail) {}))

; The producer and port a reference starts with: id or #(id :port).
(define (%flow-ref-head x original)
  (cond (symbol? x) (list x nil)
        (and (vector? x) (= (count x) 2) (symbol? (nth 0 x)) (keyword? (nth 1 x))) (list (nth 0 x) (nth 1 x))
        (vector? x) (%flow-ref-error original "a port reference is #(id :port), with a keyword for the port")
        :else (%flow-ref-error original "expected an id, #(id :port) or (ref options...)")))

(define (%flow-ref-options edge opts original)
  (cond (empty? opts) edge
        (equals (first opts) :buffer)
        (let (n (second opts))
          (unless (and (not (empty? (rest opts))) (%flow-nat? n))
            (%flow-ref-error original ":buffer needs a size of 0 or more"))
          (let (word (if (and (not (empty? (rest (rest opts)))) (has? %flow-overflows (nth 2 opts))) (nth 2 opts) nil))
            (when (and word (not (equals word :block)) (zero? n))
              (%flow-ref-error original (str word " needs a buffer of at least 1")))
            (%flow-ref-options (assoc (assoc edge :buffer n) :overflow word)
                               (if word (drop 3 opts) (drop 2 opts)) original)))
        (equals (first opts) :into)
        (if (and (not (empty? (rest opts))) (keyword? (second opts)))
            (%flow-ref-options (assoc edge :into (second opts)) (drop 2 opts) original)
            (%flow-ref-error original ":into needs a keyword, the input port"))
        (has? %flow-overflows (first opts))
        (%flow-ref-error original (str (first opts) " must follow :buffer and a size, as in :buffer 10 " (first opts)))
        :else (%flow-ref-error original (str "unknown option " (pr-str (first opts))))))

(define (flow/ref x)
  "Makes the canonical edge map of an input reference: an id, #(id :port), or either in a list with :buffer n and :slide, :drop or :block, and :into port. An edge map is filled in."
  (cond (hash-map? x)
        (if (symbol? (get x :from))
            (%flow-edge (get x :from) (get x :port) (get x :into) (get x :buffer) (get x :overflow))
            (%flow-ref-error x "an edge needs :from, the id of a node"))
        (list? x)
        (if (empty? x)
            (%flow-ref-error x "expected an id, #(id :port) or (ref options...)")
            (let (head (%flow-ref-head (first x) x))
              (%flow-ref-options (%flow-edge (first head) (second head) nil nil nil) (rest x) x)))
        :else (let (head (%flow-ref-head x x))
                (%flow-edge (first head) (second head) nil nil nil))))

; ---- the stage table

; op -> entry. An entry says how a node is written, what it may be given, and what it makes.
(define %flow-stages (atom {}))

(define (flow/stages)
  "The table of node operations: a map from op keyword to its entry, as defstage wrote it."
  (deref %flow-stages))

(define (flow/stage op)
  "The table entry of an op keyword, or nil."
  (get (deref %flow-stages) op))

(define (%flow-register! entry)
  (swap! %flow-stages (lambda (table) (assoc table (get entry :op) entry))))

(define (flow/stage-run! op f)
  "Gives the op the function that runs it. A later package attaches the eager and the running version here."
  (swap! %flow-stages (lambda (table) (assoc table op (assoc (get table op) :run f)))))

; A keyword from a name.
(define (%flow-kw name) (new Lispish.KeywordValue (str name)))

; The descriptor of a call: positional arguments in the entry's :args order, then option pairs. The argument the entry
; names as :fn-arg is the node's :fn (its :graph for a subflow), and the others go among its options, by name.
(define (%flow-describe entry args)
  (let (names (get entry :args)
        n (count names)
        kind (get entry :kind)
        fn-arg (get entry :fn-arg))
    (when (< (count args) n)
      (raise-error (str "flow/" (%flow-kw-name (get entry :op)) " needs " n " argument(s): " (join " " names))))
    (let (positional (reduce (lambda (m i) (assoc m (nth i names) (nth i args))) {} (range 0 n))
          opts (reduce (lambda (m name) (if (equals name fn-arg) m (assoc m (%flow-kw name) (get positional name))))
                       (%flow-pairs (drop n args)) names)
          base (if (equals kind :stage) (hash-map :kind :stage :op (get entry :op)) (hash-map :kind kind)))
      (assoc (if fn-arg
                 (assoc base (if (equals kind :subflow) :graph :fn) (get positional fn-arg))
                 base)
             :opts opts))))

; (defstage name :kind k :op op :args (arg...) :fn-arg arg :opts (option...) :output o :doc "..." :run f) records the
; entry in the table and defines flow/name, which makes a descriptor of the node from its arguments and options. The
; :args and :opts are not evaluated.
(defmacro defstage (name & plist)
  "Records a node operation in the stage table and defines flow/name, which gives the descriptor of such a node. Give :kind, :op, :args, :opts, :output and :doc, and optionally :fn-arg and :run."
  (let (entry (%flow-pairs plist)
        doc (get entry :doc)
        fn-name (symbol (str "flow/" name)))
    `(do (%flow-register!
          (hash-map :kind ,(get entry :kind) :op ,(get entry :op) :args ',(or (get entry :args) '())
                    :fn-arg ',(get entry :fn-arg) :opts ',(get entry :opts) :output ,(get entry :output)
                    :doc ,doc :run ,(get entry :run)))
       (define (,fn-name & args#)
         ,doc
         (%flow-describe (flow/stage ,(get entry :op)) args#)))))

; ---- the nodes

(defstage source
  :kind :source :op :source :args (x) :fn-arg x
  :opts (:buffer :overflow :close-source :id :label) :output :one
  :doc "A source node: x is a channel, a sequence, or an async function that gives the next item, with nil to end.")

(defstage map
  :kind :stage :op :map :args (f) :fn-arg f
  :opts (:parallel :ordered :buffer :overflow :drop-if :retry :backoff :on-error :id :label) :output :one
  :doc "A stage node with one item out, (f item), for each item in.")

(defstage filter
  :kind :stage :op :filter :args (pred) :fn-arg pred
  :opts (:parallel :ordered :buffer :overflow :drop-if :retry :backoff :on-error :id :label) :output :one
  :doc "A stage node that passes the items for which pred is true.")

(defstage mapcat
  :kind :stage :op :mapcat :args (f) :fn-arg f
  :opts (:parallel :ordered :buffer :overflow :drop-if :retry :backoff :on-error :id :label) :output :one
  :doc "A stage node that emits the items of the sequence (f item) in order, for each item in.")

(defstage batch
  :kind :stage :op :batch :args (size)
  :opts (:timeout :buffer :overflow :on-error :id :label) :output :one
  :doc "A stage node that emits vectors of up to size items, and the rest when its input ends; :timeout ms emits a partial one.")

(defstage distinct
  :kind :stage :op :distinct :args ()
  :opts (:by :buffer :overflow :on-error :id :label) :output :one
  :doc "A stage node that passes an item the first time it is seen; :by key-fn compares (key-fn item).")

(defstage each
  :kind :stage :op :each :args (f) :fn-arg f
  :opts (:parallel :buffer :drop-if :retry :backoff :on-error :id :label) :output :none
  :doc "A stage node that calls (f item) for effect and emits nothing, so it ends a branch.")

(defstage split
  :kind :split :op :split :args (classify) :fn-arg classify
  :opts (:ports :buffer :overflow :drop-if :retry :backoff :on-error :id :label) :output :ports
  :doc "A split node: each item goes to the port (classify item) gives, one of the keywords of :ports.")

(defstage merge
  :kind :merge :op :merge :args ()
  :opts (:buffer :overflow :id :label) :output :one
  :doc "A merge node: reads two or more inputs and emits items as they arrive.")

(defstage mult
  :kind :mult :op :mult :args ()
  :opts (:buffer :overflow :id :label) :output :taps
  :doc "A mult node: copies every item to each of its consumers.")

(defstage pub
  :kind :pub :op :pub :args (key-fn) :fn-arg key-fn
  :opts (:ports :buffer :overflow :id :label) :output :topics
  :doc "A pub node: sends each item to the consumers of the topic (key-fn item).")

(defstage sink
  :kind :sink :op :sink :args (x) :fn-arg x
  :opts (:close-sink :parallel :retry :backoff :on-error :id :label) :output :none
  :doc "A sink node: x is a channel to put items to, or a function called for effect on each.")

(defstage subflow
  :kind :subflow :op :subflow :args (graph) :fn-arg graph
  :opts (:id :label) :output :ports
  :doc "A subflow node: embeds a graph whose :inputs and :outputs name its open ends.")

; ---- nodes and graphs

(define (flow/node descriptor refs & more)
  "Completes a descriptor into a node: its inputs from the input references, and from an optional map of :id, :label, :loc and :form its label, location and source form."
  (let (info (or (first more) {})
        opts (or (get descriptor :opts) {})
        label (or (get opts :label) (get info :label) (if (get info :id) (str (get info :id)) nil))
        node (assoc (assoc descriptor :opts (dissoc (dissoc opts :label) :id))
                    :in (%flow-vec (map flow/ref refs))))
    (reduce (lambda (n k) (if (nth 1 k) (assoc n (nth 0 k) (nth 1 k)) n))
            node (list (list :label label) (list :loc (get info :loc)) (list :form (get info :form))))))

(define (flow/graph name & options)
  "An empty graph of the name. Options, as keyword and value pairs, are :defaults, :policies, :inputs and :outputs."
  (let (given (%flow-pairs options))
    (hash-map :name name :order #() :nodes {}
              :defaults (or (get given :defaults) {}) :policies (or (get given :policies) #())
              :inputs (or (get given :inputs) {}) :outputs (or (get given :outputs) {}))))

(define %flow-reserved-ids '(defaults on-error flow))

(define (%flow-where loc) (if loc loc "an unknown place"))

(define (flow/append-node graph id node)
  "The graph with the node added last, under the id. A duplicate or reserved id fails at once, as these make the graph ill-defined."
  (let (name (get graph :name)
        loc (get node :loc))
    (unless (symbol? id)
      (%flow-fail name :bad-id nil loc (str "a node id must be a symbol, got " (pr-str id)) {:id id}))
    (when (some (lambda (r) (equals r id)) %flow-reserved-ids)
      (%flow-fail name :reserved-id id loc (str "node id " (pr-str (str id)) " is reserved: it heads a clause of the flow form") {:id id}))
    (when (.Contains (str id) "/")
      (%flow-fail name :reserved-id id loc (str "node id " (pr-str (str id)) " is reserved: / separates the ids of a subflow's nodes") {:id id}))
    (when (has? (get graph :nodes) id)
      (%flow-fail name :duplicate-id id loc
                  (str "node id " (pr-str (str id)) " is defined twice (first at " (%flow-where (get (get (get graph :nodes) id) :loc))
                       ", again at " (%flow-where loc) ")")
                  {:id id}))
    (assoc (assoc graph :nodes (assoc (get graph :nodes) id node))
           :order (%flow-vec (append (get graph :order) (list id))))))

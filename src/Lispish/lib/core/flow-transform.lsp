(needs flow collections sequences strings binding errors types)

; Changes to a flow: each function takes a graph and gives a new one, and never touches the one it was given. A result is
; checked before it is returned, so what comes back is a graph that could be started. The rules of each are in
; site/flow-transforms.md.

; ---- small helpers

; Ids as a phrase: "a", "a and b", "a, b and c".
(define (%ft-phrase ids)
  (let (names (map str ids)
        n (%flow-count names))
    (cond (= n 1) (first names)
          :else (str (join ", " (take (- n 1) names)) " and " (last names)))))

; The node of an id, or a failure that names the nearest id, or else the ids there are.
(define (%ft-node graph id)
  (let (node (get (get graph :nodes) id))
    (if node
        node
        (let (near (%flow-closest id (get graph :order))
              order (get graph :order))
          (%flow-fail (get graph :name) :unknown-node nil nil
                      (str "there is no node " (pr-str (str id)) " in this flow"
                           (cond near (str "; did you mean " (pr-str (str near)) "?")
                                 (empty? order) "; it has no nodes yet"
                                 :else (str "; its nodes are " (%ft-phrase order))))
                      (hash-map :id id :hint (if (and near (not (symbol? id))) (str "Node ids are symbols: write '" near ".") nil)))))))

(define (%ft-put graph id node)
  (assoc graph :nodes (assoc (get graph :nodes) id node)))

(define (%ft-reads? node id)
  (some (lambda (e) (equals (get e :from) id)) (get node :in)))

; The ids, in order, of the nodes that read the id.
(define (%ft-consumers graph id)
  (filter (lambda (other) (%ft-reads? (get (get graph :nodes) other) id)) (get graph :order)))

(define (%ft-descriptor? x) (and (hash-map? x) (has? x :kind)))

; The position of the first item that the predicate accepts, or nil.
(define (%ft-index-where pred xs)
  (let (hits (filter (lambda (i) (pred (nth i xs))) (range 0 (%flow-count xs))))
    (if (empty? hits) nil (first hits))))

(define (%ft-same-ref? edge ref)
  (and (equals (get edge :from) (get ref :from))
       (equals (get edge :port) (get ref :port))
       (or (nil? (get ref :into)) (equals (get edge :into) (get ref :into)))))

(define (%ft-edge-text ref)
  (str (get ref :from) (if (get ref :port) (str " " (get ref :port)) "")))

; ---- add-node

; The input references and the :label, :loc and :form given after a node's descriptor.
(define (%ft-add-args more refs info)
  (cond (empty? more) (list refs info)
        (equals (first more) :in) (%ft-add-args (rest more) refs info)
        (keyword? (first more))
        (if (and (has? #{:label :loc :form} (first more)) (not (empty? (rest more))))
            (%ft-add-args (drop 2 more) refs (assoc info (first more) (second more)))
            (raise-error (str "flow/add-node: unknown option " (pr-str (first more)) "; the options are :in refs, :label, :loc and :form")))
        :else (%ft-add-args (rest more) (append refs (list (first more))) info)))

(define (flow/add-node graph id descriptor & more)
  "The graph with a node added last, from a descriptor such as (flow/map f), reading the references after :in. :label, :loc and :form may follow. A duplicate id, or a reference to no node, is an error."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (args (%ft-add-args more '() {}))
    (flow/check (flow/append-node graph id (flow/node descriptor (first args) (assoc (second args) :id id))))))

; ---- replace-node

(define (flow/replace-node graph id replacement)
  "The graph with the node of the id replaced in the same place, reading the same inputs and read by the same consumers. The replacement is a descriptor, or for a test double just the function (or, for a source, the channel or sequence) that the node runs on; the rest of the node is kept. A descriptor keeps the label and location, but not the source form, which it no longer matches."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (old (%ft-node graph id))
    (flow/check
     (%ft-put graph id
              (if (%ft-descriptor? replacement)
                  (flow/node replacement (get old :in) (hash-map :id id :label (get old :label) :loc (get old :loc)))
                  (assoc old :fn replacement))))))

; ---- remove-node

(define %ft-no-splice '(:source :sink :split :pub :mult :subflow))

(define (%ft-cannot-splice graph id why)
  (%flow-fail (get graph :name) :cannot-splice id (get (get (get graph :nodes) id) :loc)
              (str "cannot be spliced out: " why) (hash-map :id id)))

; Every consumer edge that read the node reads what it read.
(define (%ft-splice graph id node)
  (let (producer (first (get node :in)))
    (when (some (lambda (k) (equals k (get node :kind))) %ft-no-splice)
      (%ft-cannot-splice graph id
                         (str "a " (%flow-kind-word node) " does not have one input and one output, so there is nothing "
                              "its readers could read in its place. Point its readers at another node with flow/reconnect, "
                              "or remove them, and then remove it without :splice")))
    (unless (= (%flow-count (get node :in)) 1)
      (%ft-cannot-splice graph id
                         (str "it reads " (%flow-count (get node :in)) " inputs, and :splice needs exactly one, so its readers would "
                              "not know which to read in its place. Point its readers at the one you want with flow/reconnect, "
                              "and then remove it without :splice")))
    (reduce (lambda (g other)
              (let (n (get (get g :nodes) other))
                (%ft-put g other
                         (assoc n :in (%flow-vec (map (lambda (e)
                                                        (if (equals (get e :from) id)
                                                            (assoc (assoc e :from (get producer :from)) :port (get producer :port))
                                                            e))
                                                      (get n :in)))))))
            graph (%ft-consumers graph id))))

(define (%ft-drop graph id)
  (assoc (assoc graph :nodes (dissoc (get graph :nodes) id))
         :order (%flow-vec (filter (lambda (x) (not (equals x id))) (get graph :order)))))

(define (flow/remove-node graph id & options)
  "The graph without the node. A node that is still read is an error, unless :splice true is given: then its consumers read what it read, which is allowed for a node with one input and one unnamed output."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (node (%ft-node graph id)
        given (%flow-pairs options)
        readers (%ft-consumers graph id))
    (when (some (lambda (k) (not (equals k :splice))) (keys given))
      (raise-error (str "flow/remove-node: unknown option " (pr-str (first (filter (lambda (k) (not (equals k :splice))) (keys given))))
                        "; the only option is :splice, as in (flow/remove-node graph 'id :splice true)")))
    (cond (empty? readers) (flow/check (%ft-drop graph id))
          (get given :splice) (flow/check (%ft-drop (%ft-splice graph id node) id))
          :else (%flow-fail (get graph :name) :has-consumers id (get node :loc)
                            (let (many (> (%flow-count readers) 1)
                                  who (%ft-phrase readers))
                              (str "cannot be removed yet: " who (if many " still read" " still reads") " from it, and "
                                   (if many "they would be left" "it would be left") " without an input. "
                                   "Remove " (if many "them" who) " first, point " (if many "them" who)
                                   " at another node with flow/reconnect, or give :splice true to have "
                                   (if many "them" who) " read what " id " reads instead"))
                            (hash-map :id id :consumers (%flow-vec readers))))))

; ---- connect, disconnect, reconnect

(define (flow/connect graph from-ref to-id)
  "The graph with an edge added to the inputs of the node to-id. from-ref is an input reference: an id, #(id :port), or either in a list with edge options. The same edge twice is an error."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (to (%ft-node graph to-id)
        edge (flow/ref from-ref))
    (when (some (lambda (e) (%ft-same-ref? e edge)) (get to :in))
      (%flow-fail (get graph :name) :duplicate-edge to-id (get to :loc)
                  (str "already reads " (%ft-edge-text edge) ", and the same edge cannot be added twice. "
                       "To change how it reads it, use flow/reconnect")
                  (hash-map :from (get edge :from))))
    (flow/check (%ft-put graph to-id (assoc to :in (%flow-vec (append (get to :in) (list edge))))))))

; The place of the edge in the node's inputs, or a failure.
(define (%ft-edge-index graph to-id to ref-in what)
  (let (ref (flow/ref ref-in)
        i (%ft-index-where (lambda (e) (%ft-same-ref? e ref)) (get to :in)))
    (if i
        i
        (%flow-fail (get graph :name) :no-such-edge to-id (get to :loc)
                    (str "does not read " (%ft-edge-text ref) ", so there is no edge to " what
                         (if (empty? (get to :in))
                             ". It has no inputs"
                             (str ". It reads " (%ft-phrase (map (lambda (e) (%ft-edge-text e)) (get to :in))))))
                    (hash-map :from (get ref :from))))))

(define (flow/disconnect graph from-ref to-id)
  "The graph without the edge from from-ref into the node to-id. An edge that is not there is an error, and so is leaving the node without an input it needs."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (to (%ft-node graph to-id)
        i (%ft-edge-index graph to-id to from-ref "remove")
        edges (get to :in))
    (flow/check (%ft-put graph to-id (assoc to :in (%flow-vec (concat (take i edges) (drop (+ i 1) edges))))))))

(define (flow/reconnect graph from-ref to-id new-ref)
  "The graph with the edge from from-ref into to-id read from new-ref instead, in the same place among the inputs. One step that a disconnect and a connect would make in two, with the node unbound in between."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (to (%ft-node graph to-id)
        i (%ft-edge-index graph to-id to from-ref "move")
        edges (get to :in))
    (flow/check (%ft-put graph to-id (assoc to :in (%flow-vec (concat (take i edges) (list (flow/ref new-ref)) (drop (+ i 1) edges))))))))

; ---- diff

(define (%ft-triples graph)
  (apply concat
         (map (lambda (id)
                (map (lambda (e) (vector (get e :from) (get e :port) id)) (get (get (get graph :nodes) id) :in)))
              (get graph :order))))

(define (%ft-missing xs ys)
  (filter (lambda (x) (not (some (lambda (y) (= x y)) ys))) xs))

(define (%ft-touches? triples id) (some (lambda (t) (equals (nth 2 t) id)) triples))

(define %ft-diff-ignored '(:fn :loc :in))

; The keys of a node that differ, as {key #(old new)}. The function and the location are left out, and the inputs are
; named only when the edges' options changed, as the edges themselves are in the edge lists.
(define (%ft-node-changes a b edges-changed?)
  (let (keys-of (reduce (lambda (acc k) (if (some (lambda (x) (equals x k)) acc) acc (append acc (list k))))
                        '() (concat (keys a) (keys b)))
        changed (reduce (lambda (m k)
                          (if (or (some (lambda (x) (equals x k)) %ft-diff-ignored) (= (get a k) (get b k)))
                              m
                              (assoc m k (vector (get a k) (get b k)))))
                        {} keys-of))
    (if (and (not edges-changed?) (not (= (get a :in) (get b :in))))
        (assoc changed :in (vector (get a :in) (get b :in)))
        changed)))

(define (%ft-when-any m k xs) (if (empty? xs) m (assoc m k (%flow-vec xs))))

(define (flow/diff a b)
  "What changed from graph a to graph b, as data: {:nodes {:added [ids] :removed [ids] :changed {id {key #(old new)}}} :edges {:added [#(from port to)] :removed [...]} :defaults #(a b) :policies #(a b)}, leaving out what is empty, so (empty? (flow/diff g g)) is true. The function and the location of a node are not compared."
  (let (na (get a :nodes) nb (get b :nodes)
        ta (%ft-triples a) tb (%ft-triples b)
        added-edges (%ft-missing tb ta)
        removed-edges (%ft-missing ta tb)
        touched (concat added-edges removed-edges)
        changed (reduce (lambda (m id)
                          (let (c (%ft-node-changes (get na id) (get nb id) (%ft-touches? touched id)))
                            (if (empty? c) m (assoc m id c))))
                        {} (filter (lambda (id) (has? na id)) (get b :order)))
        nodes (%ft-when-any (%ft-when-any (if (empty? changed) {} (hash-map :changed changed))
                                          :added (filter (lambda (id) (not (has? na id))) (get b :order)))
                            :removed (filter (lambda (id) (not (has? nb id))) (get a :order)))
        edges (%ft-when-any (%ft-when-any {} :added added-edges) :removed removed-edges))
    (reduce (lambda (m k) (if (= (get a k) (get b k)) m (assoc m k (vector (get a k) (get b k)))))
            (let (m1 (if (empty? nodes) {} (hash-map :nodes nodes)))
              (if (empty? edges) m1 (assoc m1 :edges edges)))
            '(:defaults :policies))))

(define (%ft-triple-text t)
  (str (nth 0 t) (if (nth 1 t) (str " " (nth 1 t)) "") " -> " (nth 2 t)))

(define (flow/diff-summary diff)
  "A few lines of text for the result of flow/diff: what was added, removed and changed."
  (let (nodes (or (get diff :nodes) {})
        edges (or (get diff :edges) {})
        lines (concat
               (map (lambda (id) (str "added node " id)) (or (get nodes :added) '()))
               (map (lambda (id) (str "removed node " id)) (or (get nodes :removed) '()))
               (apply concat
                      (map (lambda (id)
                             (map (lambda (k) (let (pair (get (get (get nodes :changed) id) k))
                                                (str "changed node " id ": " k " " (pr-str (nth 0 pair)) " -> " (pr-str (nth 1 pair)))))
                                  (keys (get (get nodes :changed) id))))
                           (keys (or (get nodes :changed) {}))))
               (map (lambda (t) (str "added edge " (%ft-triple-text t))) (or (get edges :added) '()))
               (map (lambda (t) (str "removed edge " (%ft-triple-text t))) (or (get edges :removed) '()))
               (if (has? diff :defaults) (list "changed defaults") '())
               (if (has? diff :policies) (list "changed policies") '())))
    (if (empty? lines) "no changes" (join "\n" lines))))

; ---- outline

(define (%ft-outline-ref e)
  (if (get e :port) (vector (get e :from) (get e :port)) (get e :from)))

(define (flow/outline graph)
  "A compact summary of a graph for tests and printing: a vector, in node order, of #(id kind inputs), where kind is the stage op for a stage, and an input is the id it reads, or #(id port)."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (%flow-vec
   (map (lambda (id)
          (let (node (get (get graph :nodes) id))
            (vector id (if (equals (get node :kind) :stage) (get node :op) (get node :kind))
                    (%flow-vec (map %ft-outline-ref (get node :in))))))
        (get graph :order))))

; ---- inline

(define (%ft-prefixed id inner) (symbol (str id "/" inner)))

(define (%ft-bad-port graph id side port)
  (%flow-fail (get graph :name) :bad-subflow id nil
              (str "has no " (%flow-kw-name side) " port " (if port port "to use without a name")
                   (let (named (keys (or (get (get (get graph :nodes) id) :graph side) {})))
                     (if (empty? named) "" (str "; its " (%flow-kw-name side) " ports are " (%ft-phrase named))))) (hash-map :port port)))

; The inner node at a port of the subflow's :inputs or :outputs; no port is the one and only.
(define (%ft-inner-end graph id inner side port)
  (let (ends (or (get inner side) {}))
    (cond (and port (has? ends port)) (get ends port)
          (and (nil? port) (= (%flow-count (keys ends)) 1)) (first (vals ends))
          :else (%ft-bad-port graph id side port))))

; Defaults the inner graph set, as options of an inner node that takes them and has not got its own.
(define (%ft-bake-defaults node defaults)
  (let (valid (or (%flow-valid-options node) '())
        opts (or (get node :opts) {}))
    (assoc node :opts
           (reduce (lambda (o k)
                     (if (and (not (has? o k)) (some (lambda (v) (equals v k)) valid)) (assoc o k (get defaults k)) o))
                   opts (keys defaults)))))

(define (%ft-policy-matches? policy node id)
  (let (m (get policy :match))
    (or (equals m :all) (equals m (get node :kind)) (equals m (get node :op)) (and (set? m) (has? m id)))))

; The inner policies, aimed at the prefixed ids of the nodes they matched.
(define (%ft-inner-policies inner pre)
  (filter (lambda (p) p)
          (map (lambda (policy)
                 (let (ids (filter (lambda (id) (%ft-policy-matches? policy (get (get inner :nodes) id) id)) (get inner :order)))
                   (if (empty? ids) nil (assoc policy :match (apply set (map pre ids))))))
               (or (get inner :policies) '()))))

; An outer policy that named the subflow by id names its inner nodes now.
(define (%ft-widen-policy policy id inner pre)
  (let (m (get policy :match))
    (if (and (set? m) (has? m id))
        (assoc policy :match (apply set (concat (filter (lambda (x) (not (equals x id))) m)
                                                (map pre (get inner :order)))))
        policy)))

(define (%ft-retarget ends id target)
  (reduce (lambda (m k) (if (equals (get m k) id) (assoc m k target) m)) ends (keys ends)))

; The prefixed inner node of the one port on a side, or nil when there are several or none.
(define (%ft-sole-end inner side pre)
  (let (ends (vals (or (get inner side) {})))
    (if (= (%flow-count ends) 1) (pre (first ends)) nil)))

(define (%ft-inline-one graph id)
  (let (node (%ft-node graph id)
        inner (get node :graph))
    (unless (equals (get node :kind) :subflow)
      (%flow-fail (get graph :name) :not-subflow id (get node :loc) (str "is a " (%flow-kind-word node) ", not a subflow, so there is nothing to inline. Only a node made from a flow can be inlined") (hash-map :id id)))
    (let (pre (lambda (x) (%ft-prefixed id x))
          defaults (or (get inner :defaults) {})
          renamed (reduce (lambda (m iid)
                            (let (n (%ft-bake-defaults (get (get inner :nodes) iid) defaults))
                              (assoc m (pre iid)
                                     (assoc n :in (%flow-vec (map (lambda (e) (assoc e :from (pre (get e :from)))) (get n :in)))))))
                          {} (get inner :order))
          fed (reduce (lambda (m e)
                        (let (target (pre (%ft-inner-end graph id inner :inputs (get e :into))))
                          (assoc m target (assoc (get m target) :in
                                                 (%flow-vec (append (get (get m target) :in) (list (assoc e :into nil))))))))
                      renamed (get node :in))
          outer (reduce (lambda (m other)
                          (let (n (get (get graph :nodes) other))
                            (assoc m other
                                   (assoc n :in (%flow-vec (map (lambda (e)
                                                                  (if (equals (get e :from) id)
                                                                      (assoc (assoc e :from (pre (%ft-inner-end graph id inner :outputs (get e :port)))) :port nil)
                                                                      e))
                                                                (get n :in)))))))
                        {} (filter (lambda (x) (not (equals x id))) (get graph :order)))
          single-out (%ft-sole-end inner :outputs pre)
          single-in (%ft-sole-end inner :inputs pre))
      (let (nodes (reduce (lambda (m iid) (assoc m (pre iid) (get fed (pre iid)))) outer (get inner :order))
            order (%flow-vec (apply concat (map (lambda (x) (if (equals x id) (map pre (get inner :order)) (list x)))
                                                (get graph :order))))
            policies (%flow-vec (concat (map (lambda (p) (%ft-widen-policy p id inner pre)) (or (get graph :policies) '())) (%ft-inner-policies inner pre)))
            inputs (if single-in (%ft-retarget (or (get graph :inputs) {}) id single-in) (get graph :inputs))
            outputs (if single-out (%ft-retarget (or (get graph :outputs) {}) id single-out) (get graph :outputs)))
        (assoc (assoc (assoc (assoc (assoc graph :nodes nodes) :order order) :policies policies) :inputs inputs) :outputs outputs)))))

(define (%ft-inline-all graph)
  (let (id (first (filter (lambda (i) (equals (get (get (get graph :nodes) i) :kind) :subflow)) (get graph :order))))
    (if id (%ft-inline-all (%ft-inline-one graph id)) graph)))

(define (flow/inline graph & ids)
  "The graph with subflow nodes flattened into it: the inner nodes take the ids outer/inner, the edges that fed the subflow feed the inner node of the port, and its consumers read the inner node of the output port. With ids, those subflow nodes only; without, every subflow, at any depth."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (flow/check (if (empty? ids) (%ft-inline-all graph) (reduce %ft-inline-one graph ids))))

; ---- policies

(define %ft-policy-keys '(:retry :backoff :then))

; A selector that can match something: :all, a kind, a stage op, or a set of the graph's nodes.
(define (%ft-check-selector graph match)
  (let (known (or (equals match :all) (some (lambda (k) (equals k match)) flow/kinds) (has? (flow/stages) match)))
    (cond (and (keyword? match) (not known))
          (%flow-fail (get graph :name) :bad-option nil nil
                      (str "the policy match " match " is not :all, a kind or a stage op. Use :all, a kind such as :map, a stage op, or a set of node ids") (hash-map :option :match))
          (set? match)
          (doseq (id match)
            (unless (has? (get graph :nodes) id)
              (%flow-fail (get graph :name) :bad-option nil nil
                          (str "the policy match names " (pr-str (str id)) ", which is not a node of this flow. Its nodes are " (%ft-phrase (get graph :order))) (hash-map :option :match))))
          :else nil)))

(define (flow/add-policy graph match & options)
  "The graph with a rule for several nodes added last: match is :all, a kind, a stage op or a set of ids, and the options are :retry, :backoff and :then, as for one node."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let (given (%flow-pairs options))
    (%ft-check-selector graph match)
    (doseq (k (keys given))
      (unless (some (lambda (x) (equals x k)) %ft-policy-keys)
        (%flow-fail (get graph :name) :bad-option nil nil
                    (str "a policy has no option " k "; its options are :retry, :backoff and :then") (hash-map :option k))))
    (flow/check (assoc graph :policies
                       (%flow-vec (append (or (get graph :policies) '()) (list (assoc given :match match))))))))

; ---- fixtures

(define (flow/with-fixture graph replacements)
  "The graph with the nodes in the map from id to replacement swapped as flow/replace-node does: a source for a sequence or channel that is in a test, a sink for a function or channel that collects. The shape of the graph is unchanged."
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (reduce (lambda (g id) (flow/replace-node g id (get replacements id))) graph (keys replacements)))

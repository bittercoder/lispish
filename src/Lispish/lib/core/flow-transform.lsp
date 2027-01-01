(needs flow collections sequences strings binding errors types assume)

; Changes to a flow: each function takes a graph and gives a new one, and never touches the one it was given. A result is
; checked before it is returned, so what comes back is a graph that could be started. The rules of each are in
; site/flow-transforms.md.

; ---- small helpers

; Ids as a phrase: "a", "a and b", "a, b and c".
(defn %ft-phrase [(ids :type (or Seq nil))] :returns Any
  (let [names (map str ids)
        n (%flow-count names)]
    (cond (= n 1) (first names)
          :else (str (join ", " (take (- n 1) names)) " and " (last names)))))

; The node of an id, or a failure that names the nearest id, or else the ids there are.
(defn %ft-node [(graph :type Map) id] :returns Map
  (let [g (%assume %Graph graph)
        node (get (:nodes g) id)]
    (if (some? node)
        node
        (let [near (%flow-closest id (:order g))
              order (:order g)]
          (%flow-fail (:name g) :unknown-node nil nil
                      (str "there is no node " (pr-str (str id)) " in this flow"
                           (cond (some? near) (str "; did you mean " (pr-str (str near)) "?")
                                 (empty? order) "; it has no nodes yet"
                                 :else (str "; its nodes are " (%ft-phrase order))))
                      (hash-map :id id :hint (if (and (some? near) (not (symbol? id))) (str "Node ids are symbols: write '" near ".") nil)))))))

(defn %ft-put [(graph :type Map) id node] :returns Map
  (assoc graph :nodes (assoc (:nodes (%assume %Graph graph)) id node)))

(defn %ft-reads? [node id] :returns Boolean
  (any? (fn [(e :type Map)] (equals (get e :from) id)) (:in (%assume %Node node))))

; The ids, in order, of the nodes that read the id.
(defn %ft-consumers [(graph :type Map) id] :returns (Seq Symbol)
  (let [g (%assume %Graph graph)]
    (filter (fn [other] (%ft-reads? (get (:nodes g) other) id)) (:order g))))

(defn %ft-descriptor? [x] :returns Boolean (and (hash-map? x) (has? x :kind)))

; The position of the first item that the predicate accepts, or nil.
(defn %ft-index-where [pred xs]
  (let [hits (filter (fn [i] (pred (nth i xs))) (range 0 (%flow-count xs)))]
    (if (empty? hits) nil (first hits))))

(defn %ft-same-ref? [edge ref] :returns Boolean
  (and (equals (get edge :from) (get ref :from))
       (equals (get edge :port) (get ref :port))
       (or (nil? (get ref :into)) (equals (get edge :into) (get ref :into)))))

(defn %ft-edge-text [ref]
  (str (get ref :from) (if (some? (get ref :port)) (str " " (get ref :port)) "")))

; ---- add-node

; The input references and the :label, :loc and :form given after a node's descriptor.
(defn %ft-add-args [(more :type (or Seq nil)) (refs :type (or Seq nil)) (info :type Map)] :returns Seq
  (cond (empty? more) (list refs info)
        (equals (first more) :in) (%ft-add-args (rest more) refs info)
        (keyword? (first more))
        (if (and (has? #{:label :loc :form} (first more)) (not (empty? (rest more))))
            (%ft-add-args (drop 2 more) refs (assoc info (first more) (second more)))
            (%unknown-option "flow/add-node" (first more) (list :in :label :loc :form) nil))
        :else (%ft-add-args (rest more) (append refs (list (first more))) info)))

(defn flow/add-node
  "The graph with a node added last, from a descriptor such as (flow/map f), reading the references after :in. :label, :loc and :form may follow. A duplicate id, or a reference to no node, is an error."
  [graph id descriptor & more]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [args (%ft-add-args (%assume Seq more) '() {})]
    (flow/check (flow/append-node (%assume Map graph) (%assume Symbol id)
                                  (flow/node (%assume (or Map nil) descriptor) (%assume (or Seq nil) (first args))
                                             (assoc (%assume Map (second args)) :id id))))))

; ---- replace-node

(defn flow/replace-node
  "The graph with the node of the id replaced in the same place, reading the same inputs and read by the same consumers. The replacement is a descriptor, or for a test double just the function (or, for a source, the channel or sequence) that the node runs on; the rest of the node is kept. A descriptor keeps the label and location, but not the source form, which it no longer matches."
  [graph id replacement]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)
        old (%ft-node graph id)
        node (%assume %Node old)]
    (flow/check
     (%ft-put graph id
              (if (%ft-descriptor? replacement)
                  (flow/node (%assume Map replacement) (:in node) (hash-map :id id :label (:label node) :loc (:loc node)))
                  (assoc old :fn replacement))))))

; ---- remove-node

(def %ft-no-splice (%assume (Seq Keyword) '(:source :sink :split :pub :mult :subflow)))

(defn %ft-cannot-splice [(graph :type Map) id why] :returns Nothing
  (%flow-fail (:name (%assume %Graph graph)) :cannot-splice id (:loc (%assume %Node (get (:nodes (%assume %Graph graph)) id)))
              (str "cannot be spliced out: " why) (hash-map :id id)))

; Every consumer edge that read the node reads what it read.
(defn %ft-splice [(graph :type Map) id (node :type Map)] :returns Map
  (let [info (%assume %Node node)
        producer (%assume %Edge (first (:in info)))]
    (when (any? (fn [k] (equals k (:kind info))) %ft-no-splice)
      (%ft-cannot-splice graph id
                         (str "a " (%flow-kind-word node) " does not have one input and one output, so there is nothing "
                              "its readers could read in its place. Point its readers at another node with flow/reconnect, "
                              "or remove them, and then remove it without :splice")))
    (unless (= (%flow-count (:in info)) 1)
      (%ft-cannot-splice graph id
                         (str "it reads " (%flow-count (:in info)) " inputs, and :splice needs exactly one, so its readers would "
                              "not know which to read in its place. Point its readers at the one you want with flow/reconnect, "
                              "and then remove it without :splice")))
    (reduce (fn [(g :type Map) other]
              (let [n (%assume %Node (get (:nodes (%assume %Graph g)) other))]
                (%ft-put g other
                         (assoc n :in (%flow-vec (map (fn [(e :type Map)]
                                                        (if (equals (get e :from) id)
                                                            (assoc (assoc e :from (:from producer)) :port (:port producer))
                                                            e))
                                                      (:in n)))))))
            graph (%ft-consumers graph id))))

(defn %ft-drop [(graph :type Map) id] :returns Map
  (let [g (%assume %Graph graph)]
    (assoc (assoc graph :nodes (dissoc (:nodes g) id))
           :order (%flow-vec (filter (fn [x] (not (equals x id))) (:order g))))))

(defn flow/remove-node
  "The graph without the node. A node that is still read is an error, unless :splice is given."
  [graph id
   &key (splice nil "true has its consumers read what it read, which is allowed for a node with one input and one unnamed output")]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)
        node (%ft-node graph id)
        readers (%ft-consumers graph id)]
    (cond (empty? readers) (flow/check (%ft-drop graph id))
          (?? splice false) (flow/check (%ft-drop (%ft-splice graph id node) id))
          :else (%flow-fail (:name (%assume %Graph graph)) :has-consumers id (:loc (%assume %Node node))
                            (let [many (> (%flow-count readers) 1)
                                  who (%ft-phrase readers)]
                              (str "cannot be removed yet: " who (if many " still read" " still reads") " from it, and "
                                   (if many "they would be left" "it would be left") " without an input. "
                                   "Remove " (if many "them" who) " first, point " (if many "them" who)
                                   " at another node with flow/reconnect, or give :splice true to have "
                                   (if many "them" who) " read what " id " reads instead"))
                            (hash-map :id id :consumers (%flow-vec readers))))))

; ---- connect, disconnect, reconnect

(defn flow/connect
  "The graph with an edge added to the inputs of the node to-id. from-ref is an input reference: an id, [id :port], or either in a list with edge options. The same edge twice is an error."
  [graph from-ref to-id]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)
        to (%ft-node graph to-id)
        node (%assume %Node to)
        edge (flow/ref (%assume (or Symbol Seq) from-ref))]
    (when (any? (fn [(e :type Map)] (%ft-same-ref? e edge)) (:in node))
      (%flow-fail (:name (%assume %Graph graph)) :duplicate-edge to-id (:loc node)
                  (str "already reads " (%ft-edge-text edge) ", and the same edge cannot be added twice. "
                       "To change how it reads it, use flow/reconnect")
                  (hash-map :from (get edge :from))))
    (flow/check (%ft-put graph to-id (assoc to :in (%flow-vec (append (:in node) (list edge))))))))

; The place of the edge in the node's inputs, or a failure.
(defn %ft-edge-index [(graph :type Map) to-id (to :type Map) ref-in what] :returns Integer
  (let [ref (flow/ref (%assume (or Symbol Seq) ref-in))
        node (%assume %Node to)
        i (%ft-index-where (fn [(e :type Map)] (%ft-same-ref? e ref)) (:in node))]
    (if (some? i)
        i
        (%flow-fail (:name (%assume %Graph graph)) :no-such-edge to-id (:loc node)
                    (str "does not read " (%ft-edge-text ref) ", so there is no edge to " what
                         (if (empty? (:in node))
                             ". It has no inputs"
                             (str ". It reads " (%ft-phrase (map (fn [(e :type Map)] (%ft-edge-text e)) (:in node))))))
                    (hash-map :from (get ref :from))))))

(defn flow/disconnect
  "The graph without the edge from from-ref into the node to-id. An edge that is not there is an error, and so is leaving the node without an input it needs."
  [graph from-ref to-id]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)
        to (%ft-node graph to-id)
        i (%ft-edge-index graph to-id to from-ref "remove")
        edges (:in (%assume %Node to))]
    (flow/check (%ft-put graph to-id (assoc to :in (%flow-vec (concat (take i edges) (drop (+ i 1) edges))))))))

(defn flow/reconnect
  "The graph with the edge from from-ref into to-id read from new-ref instead, in the same place among the inputs. One step that a disconnect and a connect would make in two, with the node unbound in between."
  [graph from-ref to-id new-ref]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)
        to (%ft-node graph to-id)
        i (%ft-edge-index graph to-id to from-ref "move")
        edges (:in (%assume %Node to))]
    (flow/check (%ft-put graph to-id (assoc to :in (%flow-vec (concat (take i edges) (list (flow/ref (%assume (or Symbol Seq) new-ref))) (drop (+ i 1) edges))))))))

; ---- diff

(defn %ft-triples [(graph :type (or Map nil))] :returns Seq
  (let [g (%assume %Graph graph)]
    (apply concat
           (map (fn [id]
                  (map (fn [(e :type Map)] (vector (get e :from) (get e :port) id)) (:in (%assume %Node (get (:nodes g) id)))))
                (:order g)))))

(defn %ft-missing [(xs :type (or Seq nil)) (ys :type (or Seq nil))] :returns Seq
  (filter (fn [x] (not (any? (fn [y] (= x y)) ys))) xs))

(defn %ft-touches? [(triples :type (or Seq nil)) id] :returns Boolean
  (any? (fn [t] (equals (nth 2 (%assume (Vector Any) t)) id)) triples))

(def %ft-diff-ignored (%assume (Seq Keyword) '(:fn :loc :in)))

; The keys of a node that differ, as {key [old new]}. The function and the location are left out, and the inputs are
; named only when the edges' options changed, as the edges themselves are in the edge lists.
(defn %ft-node-changes [(a :type (or Map nil)) (b :type (or Map nil)) (edges-changed? :type Boolean)] :returns Map
  (let [keys-of (reduce (fn [(acc :type Seq) k] (if (any? (fn [x] (equals x k)) acc) acc (append acc (list k))))
                        '() (concat (keys a) (keys b)))
        changed (reduce (fn [(m :type Map) k]
                          (if (or (any? (fn [x] (equals x k)) %ft-diff-ignored) (= (get a k) (get b k)))
                              m
                              (assoc m k (vector (get a k) (get b k)))))
                        {} keys-of)]
    (if (and (not edges-changed?) (not (= (get a :in) (get b :in))))
        (assoc changed :in (vector (get a :in) (get b :in)))
        changed)))

(defn %ft-when-any [(m :type Map) k (xs :type (or Seq nil))] :returns Map (if (empty? xs) m (assoc m k (%flow-vec xs))))

(defn flow/diff
  "What changed from graph a to graph b, as data: {:nodes {:added [ids] :removed [ids] :changed {id {key [old new]}}} :edges {:added [[from port to]] :removed [...]} :defaults [a b] :policies [a b]}, leaving out what is empty, so (empty? (flow/diff g g)) is true. The function and the location of a node are not compared."
  [a b]
  (let [ga (%assume %Graph a) gb (%assume %Graph b)
        a (%assume Map a) b (%assume Map b)
        na (:nodes ga) nb (:nodes gb)
        ta (%ft-triples a) tb (%ft-triples b)
        added-edges (%ft-missing tb ta)
        removed-edges (%ft-missing ta tb)
        touched (concat added-edges removed-edges)
        changed (reduce (fn [(m :type Map) id]
                          (let [c (%ft-node-changes (get na id) (get nb id) (%ft-touches? touched id))]
                            (if (empty? c) m (assoc m id c))))
                        {} (filter (fn [id] (has? na id)) (:order gb)))
        nodes (%ft-when-any (%ft-when-any (if (empty? changed) {} (hash-map :changed changed))
                                          :added (filter (fn [id] (not (has? na id))) (:order gb)))
                            :removed (filter (fn [id] (not (has? nb id))) (:order ga)))
        edges (%ft-when-any (%ft-when-any {} :added added-edges) :removed removed-edges)]
    (reduce (fn [(m :type Map) k] (if (= (get a k) (get b k)) m (assoc m k (vector (get a k) (get b k)))))
            (let [m1 (if (empty? nodes) {} (hash-map :nodes nodes))]
              (if (empty? edges) m1 (assoc m1 :edges edges)))
            '(:defaults :policies))))

(defn %ft-triple-text [(t :type Vector)] :returns String
  (str (nth 0 t) (if (some? (nth 1 t)) (str " " (nth 1 t)) "") " -> " (nth 2 t)))

(defn flow/diff-summary
  "A few lines of text for the result of flow/diff: what was added, removed and changed."
  [diff]
  (let [diff (%assume Map diff)
        nodes (%assume Map (?? (get diff :nodes) {}))
        edges (%assume Map (?? (get diff :edges) {}))
        changed (%assume Map (?? (get nodes :changed) {}))
        lines (concat
               (map (fn [id] (str "added node " id)) (%assume (Seq Any) (?? (get nodes :added) '())))
               (map (fn [id] (str "removed node " id)) (%assume (Seq Any) (?? (get nodes :removed) '())))
               (%assume (Seq Any)
                        (apply concat
                               (map (fn [id]
                                      (let [keys-changed (%assume Map (get changed id))]
                               (map (fn [k] (let [pair (%assume (Vector Any) (get keys-changed k))]
                                              (str "changed node " id ": " k " " (pr-str (nth 0 pair)) " -> " (pr-str (nth 1 pair)))))
                                    (keys keys-changed))))
                                    (keys changed))))
               (map (fn [(t :type Vector)] (str "added edge " (%ft-triple-text t))) (%assume (Seq Any) (?? (get edges :added) '())))
               (map (fn [(t :type Vector)] (str "removed edge " (%ft-triple-text t))) (%assume (Seq Any) (?? (get edges :removed) '())))
               (%assume (Seq Any) (if (has? diff :defaults) (list "changed defaults") '()))
               (%assume (Seq Any) (if (has? diff :policies) (list "changed policies") '())))]
    (if (empty? lines) "no changes" (join "\n" lines))))

; ---- outline

(defn %ft-outline-ref [(e :type Map)] :returns Any
  (if (some? (get e :port)) (vector (get e :from) (get e :port)) (get e :from)))

(defn flow/outline
  "A compact summary of a graph for tests and printing: a vector, in node order, of [id kind inputs], where kind is the stage op for a stage, and an input is the id it reads, or [id port]."
  [graph]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [g (%assume %Graph graph)]
    (%flow-vec
     (map (fn [id]
            (let [node (%assume %Node (get (:nodes g) id))]
              (vector id (if (equals (:kind node) :stage) (:op node) (:kind node))
                      (%flow-vec (map %ft-outline-ref (:in node))))))
          (:order g)))))

; ---- inline

(defn %ft-prefixed [id inner] (symbol (str id "/" inner)))

(defn %ft-bad-port [(graph :type Map) id (side :type Keyword) port] :returns Nothing
  (%flow-fail (:name (%assume %Graph graph)) :bad-subflow id nil
              (str "has no " (%flow-kw-name side) " port " (if (some? port) port "to use without a name")
                   (let [named (keys (%assume Map (?? (get (get (get (%assume Map graph) :nodes) id) :graph side) {})))]
                     (if (empty? named) "" (str "; its " (%flow-kw-name side) " ports are " (%ft-phrase named))))) (hash-map :port port)))

; The inner node at a port of the subflow's :inputs or :outputs; no port is the one and only.
(defn %ft-inner-end [(graph :type Map) id (inner :type Map) (side :type Keyword) port] :returns Any
  (let [ends (%assume Map (?? (get inner side) {}))]
    (cond (and (some? port) (has? ends port)) (get ends port)
          (and (nil? port) (= (%flow-count (keys ends)) 1)) (first (vals ends))
          :else (%ft-bad-port graph id side port))))

; Defaults the inner graph set, as options of an inner node that takes them and has not got its own.
(defn %ft-bake-defaults [(node :type Map) (defaults :type Map)] :returns Map
  (let [valid (%assume (Seq Any) (?? (%flow-valid-options node) '()))
        opts (%assume Map (?? (get node :opts) {}))]
    (assoc node :opts
           (reduce (fn [(o :type Map) k]
                     (if (and (not (has? o k)) (any? (fn [v] (equals v k)) valid)) (assoc o k (get defaults k)) o))
                   opts (keys defaults)))))

(defn %ft-policy-matches? [(policy :type Map) (node :type Map) id] :returns Boolean
  (let [m (get policy :match)]
    (or (equals m :all) (equals m (get node :kind)) (equals m (get node :op)) (and (set? m) (has? m id)))))

; The inner policies, aimed at the prefixed ids of the nodes they matched.
(defn %ft-inner-policies [(inner :type Map) (pre :type Function)] :returns Seq
  (let [g (%assume %Graph inner)]
    (filter some?
            (map (fn [(policy :type Map)]
                   (let [ids (filter (fn [id] (%ft-policy-matches? policy (%assume Map (get (:nodes g) id)) id)) (:order g))]
                     (if (empty? ids) nil (assoc policy :match (apply set (map pre ids))))))
                 (%assume (Seq Any) (?? (:policies g) '()))))))

; An outer policy that named the subflow by id names its inner nodes now.
(defn %ft-widen-policy [(policy :type Map) id (inner :type Map) (pre :type Function)] :returns Map
  (let [m (get policy :match)]
    (if (and (set? m) (has? m id))
        (assoc policy :match (apply set (concat (filter (fn [x] (not (equals x id))) (%assume (Seq Any) m))
                                                (map pre (:order (%assume %Graph inner))))))
        policy)))

(defn %ft-retarget [(ends :type Map) id target] :returns Map
  (reduce (fn [(m :type Map) k] (if (equals (get m k) id) (assoc m k target) m)) ends (keys ends)))

; The prefixed inner node of the one port on a side, or nil when there are several or none.
(defn %ft-sole-end [(inner :type Map) (side :type Keyword) (pre :type Function)] :returns Any
  (let [ends (vals (%assume Map (?? (get inner side) {})))]
    (if (= (%flow-count ends) 1) (pre (first ends)) nil)))

(defn %ft-inline-one [(graph :type Map) id] :returns Map
  (let [outer-graph (%assume %Graph graph)
        node (%ft-node graph id)
        info (%assume %Node node)
        inner (%assume Map (:graph info))
        g (%assume %Graph inner)]
    (unless (equals (:kind info) :subflow)
      (%flow-fail (:name outer-graph) :not-subflow id (:loc info) (str "is a " (%flow-kind-word node) ", not a subflow, so there is nothing to inline. Only a node made from a flow can be inlined") (hash-map :id id)))
    (let [pre (fn [x] (%ft-prefixed id x))
          defaults (%assume Map (?? (:defaults g) {}))
          renamed (reduce (fn [(m :type Map) iid]
                            (let [n (%ft-bake-defaults (%assume Map (get (:nodes g) iid)) defaults)]
                              (assoc m (pre iid)
                                     (assoc n :in (%flow-vec (map (fn [(e :type Map)] (assoc e :from (pre (get e :from))))
                                                                  (:in (%assume %Node n))))))))
                          {} (:order g))
          fed (reduce (fn [(m :type Map) e]
                        (let [edge (%assume %Edge e)
                              target (pre (%ft-inner-end graph id inner :inputs (:into edge)))
                              fed-node (%assume Map (get m target))]
                          (assoc m target (assoc fed-node :in
                                                 (%flow-vec (append (:in (%assume %Node fed-node)) (list (assoc edge :into nil))))))))
                      renamed (:in info))
          outer (reduce (fn [(m :type Map) other]
                          (let [n (%assume %Node (get (:nodes outer-graph) other))]
                            (assoc m other
                                   (assoc n :in (%flow-vec (map (fn [(e :type Map)]
                                                                  (if (equals (get e :from) id)
                                                                      (assoc (assoc e :from (pre (%ft-inner-end graph id inner :outputs (get e :port)))) :port nil)
                                                                      e))
                                                                (:in n)))))))
                        {} (filter (fn [x] (not (equals x id))) (:order outer-graph)))
          single-out (%ft-sole-end inner :outputs pre)
          single-in (%ft-sole-end inner :inputs pre)]
      (let [nodes (reduce (fn [(m :type Map) iid] (assoc m (pre iid) (get fed (pre iid)))) outer (:order g))
            order (%flow-vec (apply concat (map (fn [x] (if (equals x id) (%assume (Seq Any) (map pre (:order g))) (list x)))
                                                (:order outer-graph))))
            policies (%flow-vec (concat (map (fn [(p :type Map)] (%ft-widen-policy p id inner pre))
                                             (%assume (Seq Any) (?? (:policies outer-graph) '())))
                                        (%ft-inner-policies inner pre)))
            inputs (if (some? single-in) (%ft-retarget (%assume Map (?? (:inputs outer-graph) {})) id single-in) (:inputs outer-graph))
            outputs (if (some? single-out) (%ft-retarget (%assume Map (?? (:outputs outer-graph) {})) id single-out) (:outputs outer-graph))]
        (assoc (assoc (assoc (assoc (assoc graph :nodes nodes) :order order) :policies policies) :inputs inputs) :outputs outputs)))))

(defn %ft-inline-all [(graph :type Map)] :returns Map
  (let [g (%assume %Graph graph)
        id (first (filter (fn [i] (equals (:kind (%assume %Node (get (:nodes g) i))) :subflow)) (:order g)))]
    (if (some? id) (%ft-inline-all (%ft-inline-one graph id)) graph)))

(defn flow/inline
  "The graph with subflow nodes flattened into it: the inner nodes take the ids outer/inner, the edges that fed the subflow feed the inner node of the port, and its consumers read the inner node of the output port. With ids, those subflow nodes only; without, every subflow, at any depth."
  [graph & ids]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)]
    (flow/check (if (empty? ids)
                    (%ft-inline-all graph)
                    (%assume Map (reduce %ft-inline-one graph (%assume (Seq Any) ids)))))))

; ---- policies

; A selector that can match something: :all, a kind, a stage op, or a set of the graph's nodes.
(defn %ft-check-selector [(graph :type Map) match] :returns Any
  (let [known (or (equals match :all) (any? (fn [k] (equals k match)) flow/kinds) (has? (flow/stages) match))]
    (cond (and (keyword? match) (not (%assume Boolean known)))
          (%flow-fail (:name (%assume %Graph graph)) :bad-option nil nil
                      (str "the policy match " match " is not :all, a kind or a stage op. Use :all, a kind such as :map, a stage op, or a set of node ids") (hash-map :option :match))
          (set? match)
          (doseq [id match]
            (unless (has? (:nodes (%assume %Graph graph)) id)
              (%flow-fail (:name (%assume %Graph graph)) :bad-option nil nil
                          (str "the policy match names " (pr-str (str id)) ", which is not a node of this flow. Its nodes are " (%ft-phrase (:order (%assume %Graph graph)))) (hash-map :option :match))))
          :else nil)))

(defn flow/add-policy
  "The graph with a rule for several nodes added last: match is :all, a kind, a stage op or a set of ids, and the options are as for one node."
  [graph match
   &key (retry nil "how many times to try an item again")
   (backoff nil "the milliseconds to wait before a retry, or a map for a wait that grows")
   (then nil "what to do with an item once the retries have failed")]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [graph (%assume Map graph)
        given (reduce (fn [(m :type Map) option] (if (nil? (second option)) m (assoc m (first option) (second option))))
                      {} (list (list :retry retry) (list :backoff backoff) (list :then then)))]
    (%ft-check-selector graph match)
    (flow/check (assoc graph :policies
                       (%flow-vec (append (%assume (Seq Any) (?? (:policies (%assume %Graph graph)) '()))
                                          (list (assoc given :match match))))))))

; ---- fixtures

(defn flow/with-fixture
  "The graph with the nodes in the map from id to replacement swapped as flow/replace-node does: a source for a sequence or channel that is in a test, a sink for a function or channel that collects. The shape of the graph is unchanged."
  [graph replacements]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [replacements (%assume Map replacements)]
    (reduce (fn [g id] (flow/replace-node g id (get replacements id))) graph (keys replacements))))

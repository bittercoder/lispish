(needs flow display strings collections sequences assume)

; Drawing a flow: text for ASCII, Mermaid and DOT, from a graph or from a snapshot of one. Each is a pure function of the
; data. See the flow drawing formats page (site/flow-formats.md) for what is written.

; ---- what is read

(deftype %Entry {:id String :own String :node %Node :label String})
(deftype %DrawnEdge {:from String :to String :port (or Keyword nil) :buffer (or Integer nil) :overflow (or Keyword nil)})
(deftype %View {:graph %Graph :items (Seq Any) :nodes (Seq %Entry) :edges (Seq %DrawnEdge) :snapshot? Boolean
                :states Map :occupancies Map})

(defn %fr-graph? [x] :returns Boolean
  (and (hash-map? x) (has? x :order) (has? x :nodes) (has? x :defaults) (vector? (get x :order))))

(defn %fr-snapshot? [x] :returns Boolean
  (and (hash-map? x) (has? x :status) (%fr-graph? (get x :graph))))

(defn %fr-input [x] :returns Map
  (cond (%fr-snapshot? x) x
        (%fr-graph? x) {:graph x}
        :else (raise-error (str "expected a flow graph or a snapshot of one, got " (pr-str x)))))

; A subflow with nodes is drawn as a cluster around them, and one without is drawn as the node it is.
(defn %fr-subflow? [node] :returns Boolean
  (let [node (%assume %Node node)]
    (and (equals (get node :kind) :subflow) (hash-map? (get node :graph)) (not (empty? (get (%assume %Graph (get node :graph)) :order))))))

; The items of a graph, in order: (:node entry) or (:cluster entry items), where an entry is a map of :id (the full id
; as text, with the ids of the subflows around it), :own (its own id as text), :node and :label.
(defn %fr-entry [node id prefix] :returns Map
  (hash-map :id (str prefix id) :own (str id) :node node :label (str (?? (get node :label) id))))

(defn %fr-items [graph prefix] :returns Seq
  (let [graph (%assume %Graph graph)]
    (map (fn [id]
           (let [node (get (get graph :nodes) id)
                 entry (%fr-entry node id prefix)]
             (if (%fr-subflow? node)
                 (list :cluster entry (%fr-items (get node :graph) (str (get entry :id) "/")))
                 (list :node entry))))
         (get graph :order))))

; The drawn nodes, in order, without the clusters.
(defn %fr-flat [items] :returns (or Seq nil)
  (%assume (or Seq nil)
           (apply concat (map (fn [item]
                                (let [item (%assume (Seq Any) item)]
                                  (if (equals (first item) :node) (list (second item)) (%fr-flat (nth 2 item)))))
                              (%assume (Seq Any) items)))))

; Where an edge that reads or feeds a subflow node lands: on the inner node that the port names (the only port when none
; is given), or when the graph says nothing of it on the first inner node for an input and the last for an output.
(defn %fr-sole-port [ports] :returns Any
  (let [ports (%assume Map ports)]
    (if (= (%flow-count ports) 1) (first (keys ports)) nil)))

(defn %fr-land [graph prefix id port which] :returns String
  (let [graph (%assume %Graph graph)]
    (let [node (get (get graph :nodes) id)
          here (str prefix id)]
      (if (%fr-subflow? node)
          (let [ports (?? (get (get node :graph) which) {})
                order (get (get node :graph) :order)
                inner (?? (get ports (?? port (%fr-sole-port ports)))
                          (if (equals which :inputs) (first order) (last order)))]
            (%fr-land (get node :graph) (str here "/") inner nil which))
          here))))

(defn %fr-edges [graph prefix] :returns (or Seq nil)
  (%assume (or Seq nil)
           (let [graph (%assume %Graph graph)]
             (apply concat
                    (map (fn [id]
                           (let [node (get (get graph :nodes) id)
                                 own (map (fn [e]
                                            (hash-map :from (%fr-land graph prefix (get e :from) (get e :port) :outputs)
                                                      :to (%fr-land graph prefix id (get e :into) :inputs)
                                                      :port (get e :port) :buffer (get e :buffer) :overflow (get e :overflow)))
                                          (%assume Seq (get node :in)))]
                             (if (%fr-subflow? node)
                                 (concat own (%fr-edges (get node :graph) (str prefix id "/")))
                                 own)))
                         (get graph :order))))))

; ---- states and occupancy

(defn %fr-edge-key [from port to] :returns String (str from "|" (if (some? port) (str port) "") "|" to))

(defn %fr-states [snapshot] :returns Map
  (let [nodes (%assume Map (?? (get snapshot :nodes) {}))]
    (reduce (fn [m k] (assoc m (str k) (get nodes k))) {} (keys nodes))))

(defn %fr-occupancies [snapshot] :returns Map
  (reduce (fn [m e] (assoc m (%fr-edge-key (get e :from) (get e :port) (get e :to)) e))
          {} (%assume Seq (?? (get snapshot :edges) []))))

; Everything a renderer reads: the items, the drawn nodes, the edges, and for a snapshot the state of each node.
(defn %fr-view [x] :returns Map
  (let [snapshot (%fr-input x)
        graph (get snapshot :graph)
        items (%fr-items graph "")
        nodes (%fr-flat items)
        ids (set (map (fn [entry] (get (%assume %Entry entry) :id)) nodes))
        ; Only flow/start refuses an edge whose end is not a node, so a picture leaves it out.
        edges (filter (fn [e] (let [e (%assume %DrawnEdge e)] (and (has? ids (get e :from)) (has? ids (get e :to)))))
                      (%fr-edges graph ""))]
    (hash-map :graph graph :items items :nodes nodes :edges edges
              :snapshot? (has? snapshot :status)
              :states (%fr-states snapshot) :occupancies (%fr-occupancies snapshot))))

(defn %fr-state [view entry] :returns (or Map nil)
  (%assume (or Map nil)
           (let [view (%assume %View view)
                 entry (%assume %Entry entry)]
             (get (get view :states) (get entry :id)))))

(defn %fr-occupancy [view e] :returns (or String nil)
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)]
    (let [found (get (get view :occupancies) (%fr-edge-key (get e :from) (get e :port) (get e :to)))]
      (if (and (some? found) (some? (get found :depth)))
          (str (get found :depth) "/" (?? (get found :cap) "*"))
          nil))))

; ---- the words of a node and an edge

(defn %fr-detail [node] :returns String
  (%assume String
           (let [node (%assume %Node node)]
             (let [kind (get node :kind)
                   opts (?? (get node :opts) {})
                   parallel (get opts :parallel)]
               (cond (equals kind :stage)
                     (str (%flow-kw-name (get node :op))
                          (if (and (some? parallel) (> parallel 1)) (str " x" parallel) "")
                          (if (and (equals (get node :op) :batch) (some? (get opts :size))) (str " " (get opts :size)) ""))
                     (and (equals kind :split) (some? (get node :ports)))
                     (str "split" (join "" (map (fn [p] (str " " p)) (%assume Seq (get node :ports)))))
                     :else (%flow-kw-name kind))))))

; ---- the docstring of a node, as lines under its words

(def %fr-doc-width 20)
(def %fr-doc-lines-most 3)

; The first sentence of a docstring on one line, as a diagram has room for no more.
(defn %fr-doc-sentence [doc] :returns String
  (let [flat (.Trim (%fr-replace-all doc (list (list "\r" " ") (list "\n" " ") (list "\t" " "))))
        end (.IndexOf flat ". ")]
    (if (>= end 0) (.Substring flat 0 (+ end 1)) flat)))

(defn %fr-wrap-words [words]
  (reduce (fn [lines word]
            (let [current (last lines)]
              (if (> (+ (.Length current) 1 (.Length word)) %fr-doc-width)
                  (append lines (list word))
                  (append (take (- (%assume Integer (%flow-count lines)) 1) lines) (list (str current " " word))))))
          (list (first (%assume (Seq String) words))) (rest (%assume (Seq String) words))))

; The lines of the docstring of the node, as many as there are room for, and none if it has no docstring.
(defn %fr-doc-lines [node] :returns (or Seq nil)
  (let [node (%assume Map node)]
    (let [doc (get node :doc)]
      (if (and (some? doc) (string? doc))
          (let [words (filter (fn [w] (not (= w ""))) (.Split (%fr-doc-sentence doc) " "))]
            (if (empty? words)
                '()
                (let [lines (%fr-wrap-words words)]
                  (if (> (%flow-count lines) %fr-doc-lines-most)
                      (append (take (- %fr-doc-lines-most 1) lines) (list (str (nth (- %fr-doc-lines-most 1) lines) "…")))
                      lines))))
          '()))))

; The name of a node in ASCII: its own label if it was given a different one, otherwise its full id.
(defn %fr-name [entry] :returns String
  (let [entry (%assume %Entry entry)]
    (if (= (get entry :label) (get entry :own)) (get entry :id) (get entry :label))))

(defn %fr-buffer-text [e] :returns (or String nil)
  (let [e (%assume %DrawnEdge e)]
    (cond (equals (get e :buffer) nil) nil
          (some? (get e :overflow)) (str (%flow-kw-name (get e :overflow)) " " (get e :buffer))
          :else (str "buf " (get e :buffer)))))

; The words of an edge that its ends and buffer give: the port, then the buffer.
(defn %fr-edge-base [e] :returns (or String nil)
  (let [e (%assume %DrawnEdge e)]
    (let [parts (filter some? (list (if (some? (get e :port)) (%flow-kw-name (get e :port)) nil) (%fr-buffer-text e)))]
      (if (empty? parts) nil (join ", " parts)))))

; The label of an edge: those words, then the occupancy after a semicolon.
(defn %fr-edge-label [view e] :returns (or String nil)
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)]
    (let [base (%fr-edge-base e)
          occupancy (%fr-occupancy view e)]
      (cond (and (some? base) (some? occupancy)) (str base "; " occupancy)
            (some? base) base
            :else occupancy))))

(defn %fr-class [state] :returns String
  (let [s (if (some? state) (get state :state) nil)]
    (cond (equals s :running) "running"
          (or (equals s :blocked-on-put) (equals s :blocked-on-take)) "blocked"
          (equals s :failed) "failed"
          (equals s :done) "done"
          :else "idle")))

(defn %fr-replace-all [text pairs] :returns String
  (%assume String (reduce (fn [s p]
                            (let [p (%assume (Seq Any) p)]
                              (.Replace (%assume String s) (first p) (second p))))
                          text (%assume Seq pairs))))

(defn %fr-indent [depth] :returns String (apply str (map (fn [i] "  ") (range 0 (%assume Integer depth)))))

; ---- Mermaid

(defn %fr-id-char [c] :returns String
  (cond (System.Char:IsAsciiLetterOrDigit c) (str c)
        (= c \?) "_q"
        (= c \!) "_x"
        (= c \*) "_s"
        (= c \>) "_to"
        (= c \<) "_from"
        (= c \/) "__"
        :else "_"))

(defn %fr-sanitise [id] :returns String (str "n_" (apply str (map %fr-id-char (.ToCharArray (str id))))))

; The ids as text, in order, each with its mermaid id: a later one that comes out the same gets _2, _3 and so on.
(defn %fr-unique [text used n] :returns String
  (%assume String
           (let [candidate (if (= n 1) text (str text "_" n))]
             (if (has? used candidate) (%fr-unique text used (+ (%assume Integer n) 1)) candidate))))

(defn %fr-assign [ids] :returns Map
  (%assume Map
           (get (%assume Map (reduce (fn [acc id]
                                       (let [acc (%assume Map acc)
                                             text (%fr-unique (%fr-sanitise id) (get acc :used) 1)]
                                         (hash-map :map (assoc (%assume Map (get acc :map)) id text)
                                                   :used (assoc (%assume Map (get acc :used)) text true))))
                                     (hash-map :map {} :used {}) (%assume Seq ids)))
                :map)))

(defn %fr-item-ids [items] :returns (or Seq nil)
  (%assume (or Seq nil)
           (apply concat (map (fn [item]
                                (let [item (%assume (Seq Any) item)
                                      entry (%assume %Entry (second item))]
                                  (if (equals (first item) :node)
                                      (list (get entry :id))
                                      (cons (get entry :id) (%fr-item-ids (nth 2 item))))))
                              (%assume (Seq Any) items)))))

(defn %fr-mermaid-ids [view] :returns Map (%fr-assign (%fr-item-ids (get view :items))))

(defn flow/mermaid-id
  "The Mermaid id of a node id: n_ and the id with each character that is not an ASCII letter or digit replaced, as in the reference page on flow drawing formats. Use mermaid-ids of the graph where two ids may come out the same."
  [id] :returns String
  (%fr-sanitise id))

(defn flow/mermaid-ids
  "A map from each node id of a graph (or snapshot), and of the nodes in its subflows as outer/inner, to its Mermaid id. The ids that would be the same text are told apart with _2, _3 and so on, in node order."
  [x] :returns Map
  (let [ids (%fr-mermaid-ids (%fr-view x))]
    (reduce (fn [m k] (assoc (%assume Map m) (symbol (%assume String k)) (get ids k))) {} (keys ids))))

(def %fr-mermaid-escapes
  (list (list "#" "#35;") (list "\"" "#quot;") (list "<" "#lt;") (list ">" "#gt;") (list "&" "#amp;")
        (list "`" "#96;") (list "|" "#124;") (list "\r" "") (list "\n" "<br/>")))

(defn %fr-mm-text [s] :returns String (%fr-replace-all s %fr-mermaid-escapes))

(defn %fr-mm-shape [kind text] :returns String
  (cond (equals kind :source) (str "([\"" text "\"])")
        (or (equals kind :split) (equals kind :pub)) (str "{\"" text "\"}")
        (equals kind :merge) (str "((\"" text "\"))")
        (equals kind :mult) (str "{{\"" text "\"}}")
        (equals kind :sink) (str "[[\"" text "\"]]")
        :else (str "[\"" text "\"]")))

(defn %fr-mm-node [view ids entry] :returns String
  (let [view (%assume %View view)
        entry (%assume %Entry entry)]
    (str (get ids (get entry :id))
         (%fr-mm-shape (get (get entry :node) :kind)
                       (str "<b>" (%fr-mm-text (get entry :label)) "</b><br/><i>" (%fr-mm-text (%fr-detail (get entry :node))) "</i>"
                            (join "" (map (fn [line] (str "<br/>" (%fr-mm-text line))) (%fr-doc-lines (get entry :node))))))
         (if (get view :snapshot?) (str ":::" (%fr-class (%fr-state view entry))) ""))))

(defn %fr-mm-items [view ids items depth] :returns (or Seq nil)
  (let [view (%assume %View view)]
    (%assume (or Seq nil) (apply concat
                                 (map (fn [item]
                                        (let [item (%assume (Seq Any) item)
                                              entry (%assume %Entry (second item))]
                                          (if (equals (first item) :node)
                                              (list (str (%fr-indent depth) (%fr-mm-node view ids entry)))
                                              (concat (list (str (%fr-indent depth) "subgraph " (get ids (get entry :id))
                                                                 "[\"" (%fr-mm-text (get entry :label)) "\"]"))
                                                      (%fr-mm-items view ids (nth 2 item) (+ (%assume Integer depth) 1))
                                                      (list (str (%fr-indent depth) "end"))))))
                                      (%assume (Seq Any) items))))))

; A label of plain words is written as it is, and any other in quotes, as Mermaid reads ; and brackets in one otherwise.
(defn %fr-mm-label [text] :returns String
  (%assume String
           (if (System.Text.RegularExpressions.Regex:IsMatch text "^[A-Za-z0-9 ,/*_.-]+$")
               text
               (str "\"" (%fr-mm-text text) "\""))))

(defn %fr-mm-edge [view ids e] :returns String
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)]
    (let [label (%fr-edge-label view e)
          from (get ids (get e :from))
          to (get ids (get e :to))]
      (if (some? label)
          (str "  " from " -->|" (%fr-mm-label label) "| " to)
          (str "  " from " --> " to)))))

(def %fr-mermaid-classes
  (list "  classDef idle fill:#eee,stroke:#999,color:#333"
        "  classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123"
        "  classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432"
        "  classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400"
        "  classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042"))

; ---- the key to the colours of a snapshot

; The states a node is drawn in, with what each says, in the order of the key.
(def %fr-states-key
  (list (list "idle" "not started")
        (list "running" "working")
        (list "blocked" "waiting to put or take")
        (list "failed" "ended with an error")
        (list "done" "finished")))

; The key is on unless :key is false, so nil leaves it on.
(defn %fr-key? [key] :returns Boolean
  (not (equals key false)))

; The key is a column of its own at the left, before the flow, which is a block of its own beside it. Mermaid lays out what is
; not linked as blocks under one another, so the nodes of the key are chained with links that are not drawn (~~~), which also
; keeps them in a column, and the key is joined in the same way to the flow, which then follows it.
(defn %fr-mm-key [] :returns Seq
  (concat (list "  subgraph zkey[\"Key\"]" "    direction TB")
          (map (fn [s] (str "    zkey_" (first s) "[\"<b>" (first s) "</b><br/><i>" (second s) "</i>\"]:::" (first s))) %fr-states-key)
          (list (str "    " (join " ~~~ " (map (fn [s] (str "zkey_" (first s))) %fr-states-key))) "  end")))

(defn flow/->mermaid
  "The Mermaid flowchart (left to right) of a flow graph, or of a snapshot of one, as text, each node with its name in bold and what it is in italics. A snapshot adds a class to each node (idle, running, blocked, failed or done) and the occupancy of each edge, and a key that says what the colours are, in a column before the flow, which is then a block of its own. A docstring of a node is shown under its words."
  [x
   &key (key true "false leaves out the key to the colours of a snapshot")] :returns String
  (let [view (%fr-view x)
        ids (%fr-mermaid-ids view)
        key? (and (get view :snapshot?) (%fr-key? key) (not (empty? (%assume Seq (get view :nodes)))))
        depth (if key? 2 1)
        body (concat (%fr-mm-items view ids (get view :items) depth)
                     (map (fn [e] (str (if key? "  " "") (%fr-mm-edge view ids e))) (%assume Seq (get view :edges))))]
    (join "\n" (concat (list "flowchart LR")
                       (if key? (%fr-mm-key) '())
                       (if key? (concat (list "  subgraph zflow[\"Flow\"]" "    direction LR") body (list "  end" "  zkey ~~~ zflow")) body)
                       %fr-mermaid-classes))))

; ---- DOT

(defn %fr-dot-text [s] :returns String
  (%fr-replace-all s (list (list "\\" "\\\\") (list "\"" "\\\"") (list "\r" "") (list "\n" "\\n"))))

(defn %fr-dot-quote [s] :returns String (str "\"" (%fr-dot-text s) "\""))

(defn %fr-dot-shape [kind] :returns String
  (cond (equals kind :source) "ellipse"
        (or (equals kind :split) (equals kind :pub)) "diamond"
        (equals kind :merge) "circle"
        (equals kind :mult) "hexagon"
        (equals kind :sink) "box3d"
        :else "box"))

(def %fr-dot-fills
  {"idle" "#eee" "running" "#cfe8ff" "blocked" "#ffe9b3" "failed" "#ffc9c9" "done" "#d4f2d4"})

(defn %fr-dot-node [view entry depth] :returns String
  (let [view (%assume %View view)
        entry (%assume %Entry entry)]
    (str (%fr-indent depth) (%fr-dot-quote (get entry :id))
         " [label=\"" (%fr-dot-text (get entry :label)) "\\n" (%fr-dot-text (%fr-detail (get entry :node)))
         (join "" (map (fn [line] (str "\\n" (%fr-dot-text line))) (%fr-doc-lines (get entry :node))))
         "\" shape=" (%fr-dot-shape (get (get entry :node) :kind))
         (if (string? (get (get entry :node) :doc)) (str " tooltip=" (%fr-dot-quote (get (get entry :node) :doc))) "")
         (if (get view :snapshot?)
             (str " style=filled fillcolor=\"" (get %fr-dot-fills (%fr-class (%fr-state view entry))) "\"")
             "")
         "];")))

(defn %fr-dot-items [view items depth] :returns (or Seq nil)
  (let [view (%assume %View view)]
    (%assume (or Seq nil) (apply concat
                                 (map (fn [item]
                                        (let [item (%assume (Seq Any) item)
                                              entry (%assume %Entry (second item))]
                                          (if (equals (first item) :node)
                                              (list (%fr-dot-node view entry depth))
                                              (concat (list (str (%fr-indent depth) "subgraph " (%fr-dot-quote (str "cluster_" (get entry :id))) " {")
                                                            (str (%fr-indent (+ (%assume Integer depth) 1)) "label=" (%fr-dot-quote (get entry :label)) ";"))
                                                      (%fr-dot-items view (nth 2 item) (+ (%assume Integer depth) 1))
                                                      (list (str (%fr-indent depth) "}"))))))
                                      (%assume (Seq Any) items))))))

(defn %fr-dot-edge [view e] :returns String
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)]
    (let [label (%fr-edge-label view e)]
      (str "  " (%fr-dot-quote (get e :from)) " -> " (%fr-dot-quote (get e :to))
           (if (some? label) (str " [label=" (%fr-dot-quote label) "]") "") ";"))))

(defn %fr-dot-key [] :returns Seq
  (concat (list "  subgraph \"cluster_key\" {" "    label=\"State\";")
          (map (fn [s]
                 (str "    \"key: " (first s) "\" [label=\"" (first s) "\\n" (second s) "\" shape=box style=filled fillcolor=\""
                      (get %fr-dot-fills (first s)) "\"];"))
               %fr-states-key)
          (list "  }")))

(defn flow/->dot
  "The Graphviz DOT digraph (left to right) of a flow graph, or of a snapshot of one, as text. A snapshot fills each node with the colour of its state and labels each edge with its occupancy, and has a key that says what the colours are."
  [x
   &key (key true "false leaves out the key to the colours of a snapshot")] :returns String
  (let [view (%fr-view x)]
    (join "\n" (concat (list (str "digraph " (%fr-dot-quote (str (get (get view :graph) :name))) " {")
                             "  rankdir=LR;"
                             "  node [shape=box];")
                       (%fr-dot-items view (get view :items) 1)
                       (map (fn [e] (%fr-dot-edge view e)) (%assume Seq (get view :edges)))
                       (if (and (get view :snapshot?) (%fr-key? key)) (%fr-dot-key) '())
                       (list "}")))))

; ---- ASCII

(defn %fr-state-text [view entry] :returns String
  (let [view (%assume %View view)
        entry (%assume %Entry entry)]
    (let [state (%fr-state view entry)]
      (if (some? state)
          (str " [" (%flow-kw-name (?? (get state :state) :idle))
               (if (some? (get state :workers)) (str " " (nth 0 (get state :workers)) "/" (nth 1 (get state :workers))) "")
               " in=" (?? (get state :in) 0) " out=" (?? (get state :out) 0) "]")
          ""))))

(defn %fr-node-text [view entry] :returns String
  (let [view (%assume %View view)
        entry (%assume %Entry entry)]
    (str (%fr-name entry) " (" (%fr-detail (get entry :node)) ")" (%fr-state-text view entry))))

(defn %fr-count-by [key edges] :returns Map
  (reduce (fn [m e]
            (let [m (%assume (Map Any Integer) m)
                  k (get (%assume Map e) key)]
              (assoc m k (+ 1 (?? (get m k) 0)))))
          {} (%assume Seq edges)))

; One line when the nodes make a single chain from one node that nothing feeds.
(defn %fr-chain [view] :returns Any
  (let [view (%assume %View view)]
    (let [nodes (get view :nodes)
          edges (get view :edges)
          ins (%fr-count-by :to edges)
          outs (%fr-count-by :from edges)
          starts (filter (fn [n] (not (has? ins (get n :id)))) nodes)]
      (if (and (every? (fn [c] (<= c 1)) (vals ins))
               (every? (fn [c] (<= c 1)) (vals outs))
               (= (%flow-count starts) 1))
          (let [by-id (reduce (fn [m n] (assoc m (get n :id) n)) {} nodes)
                next (reduce (fn [m e] (assoc m (get e :from) e)) {} edges)
                walk (fn [self entry] (let [e (get next (get entry :id))]
                                        (cons (list entry e) (%assume (or Seq nil) (if (some? e) (self self (get by-id (get e :to))) '())))))
                chain (walk walk (first starts))]
            (if (= (%flow-count chain) (%flow-count nodes)) chain nil))
          nil))))

(defn %fr-chain-link [view e] :returns String
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)]
    (let [base (%fr-edge-base e)
          occupancy (%fr-occupancy view e)]
      (if (some? (?? base occupancy))
          (str " --" (if (some? base) (str "[" base "]") "") (if (some? occupancy) (str "(" occupancy ")") "") "--> ")
          " --> "))))

(defn %fr-ascii-chain [view chain] :returns String
  (apply str (map (fn [pair]
                    (let [pair (%assume (Seq Any) pair)]
                      (str (%fr-node-text view (first pair)) (if (some? (second pair)) (%fr-chain-link view (second pair)) ""))))
                  (%assume Seq chain))))

; The nodes with everything before them already placed, ties by node order, then what is left over if there is a cycle.
(defn %fr-topological [nodes edges] :returns (or Seq nil)
  (%assume (or Seq nil)
           (let [sources (reduce (fn [m e]
                                   (let [m (%assume Map m)
                                         e (%assume %DrawnEdge e)]
                                     (assoc m (get e :to) (cons (get e :from) (%assume Seq (?? (get m (get e :to)) '()))))))
                                 {} (%assume Seq edges))
                 step (fn [self placed todo]
                        (let [placed (%assume Map placed)
                              todo (%assume (or Seq nil) todo)]
                          (if (empty? todo)
                              '()
                              (let [ready (filter (fn [n] (every? (fn [s] (has? placed s)) (%assume Seq (?? (get sources (get n :id)) '())))) todo)
                                    pick (if (empty? ready) (first todo) (first ready))]
                                (cons pick (%assume (or Seq nil) (self self (assoc placed (get pick :id) true)
                                                                       (filter (fn [n] (not (= (get n :id) (get pick :id)))) todo))))))))]
             (step step {} nodes))))

(defn %fr-edge-line [view by-id e] :returns String
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)]
    (str "  " (if (some? (get e :port)) (str "[" (get e :port) "] ") "") "--> " (%fr-name (get by-id (get e :to)))
         (let [buffer (%fr-buffer-text e)] (if (some? buffer) (str " [" buffer "]") ""))
         (let [occupancy (%fr-occupancy view e)] (if (some? occupancy) (str " (" occupancy ")") "")))))

(defn %fr-ascii-blocks [view] :returns String
  (let [view (%assume %View view)]
    (let [nodes (get view :nodes)
          edges (get view :edges)
          by-id (reduce (fn [m n] (assoc m (get n :id) n)) {} nodes)]
      (join "\n"
            (apply concat
                   (map (fn [entry]
                          (cons (%fr-node-text view entry)
                                (map (fn [e] (%fr-edge-line view by-id e))
                                     (filter (fn [e] (= (get e :from) (get entry :id))) edges))))
                        (%fr-topological nodes edges)))))))

(defn flow/->ascii
  "A flow graph, or a snapshot of one, as plain text: one line for a chain of nodes, otherwise a block for each node in order with a line for each edge out of it. A snapshot adds the state and counts of each node and the occupancy of each edge."
  [x] :returns String
  (let [view (%fr-view x)
        chain (%fr-chain view)]
    (cond (empty? (%assume Seq (get view :nodes))) ""
          (some? chain) (%fr-ascii-chain view chain)
          :else (%fr-ascii-blocks view))))

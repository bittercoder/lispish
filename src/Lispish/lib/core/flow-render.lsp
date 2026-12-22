(needs flow display strings collections sequences)

; Drawing a flow: text for ASCII, Mermaid and DOT, from a graph or from a snapshot of one. Each is a pure function of the
; data. See the flow specification in the site for the shapes of what is read and of what is written.

; ---- what is read

(define (%fr-graph? x)
  (and (hash-map? x) (has? x :order) (has? x :nodes) (has? x :defaults) (vector? (get x :order))))

(define (%fr-snapshot? x)
  (and (hash-map? x) (has? x :status) (%fr-graph? (get x :graph))))

(define (%fr-input x)
  (cond (%fr-snapshot? x) x
        (%fr-graph? x) {:graph x}
        :else (raise-error (str "expected a flow graph or a snapshot of one, got " (pr-str x)))))

; A subflow with nodes is drawn as a cluster around them, and one without is drawn as the node it is.
(define (%fr-subflow? node)
  (and (equals (get node :kind) :subflow) (hash-map? (get node :graph)) (not (empty? (get (get node :graph) :order)))))

; The items of a graph, in order: (:node entry) or (:cluster entry items), where an entry is a map of :id (the full id
; as text, with the ids of the subflows around it), :own (its own id as text), :node and :label.
(define (%fr-entry node id prefix)
  (hash-map :id (str prefix id) :own (str id) :node node :label (or (get node :label) (str id))))

(define (%fr-items graph prefix)
  (map (lambda (id)
         (let (node (get (get graph :nodes) id)
               entry (%fr-entry node id prefix))
           (if (%fr-subflow? node)
               (list :cluster entry (%fr-items (get node :graph) (str (get entry :id) "/")))
               (list :node entry))))
       (get graph :order)))

; The drawn nodes, in order, without the clusters.
(define (%fr-flat items)
  (apply concat (map (lambda (item) (if (equals (first item) :node) (list (second item)) (%fr-flat (nth 2 item)))) items)))

; Where an edge that reads or feeds a subflow node lands: on the inner node that the port names (the only port when none
; is given), or when the graph says nothing of it on the first inner node for an input and the last for an output.
(define (%fr-sole-port ports) (if (= (%flow-count ports) 1) (first (keys ports)) nil))

(define (%fr-land graph prefix id port which)
  (let (node (get (get graph :nodes) id)
        here (str prefix id))
    (if (%fr-subflow? node)
        (let (ports (or (get (get node :graph) which) {})
              order (get (get node :graph) :order)
              inner (or (get ports (or port (%fr-sole-port ports)))
                        (if (equals which :inputs) (first order) (last order))))
          (%fr-land (get node :graph) (str here "/") inner nil which))
        here)))

(define (%fr-edges graph prefix)
  (apply concat
         (map (lambda (id)
                (let (node (get (get graph :nodes) id)
                      own (map (lambda (e)
                                 (hash-map :from (%fr-land graph prefix (get e :from) (get e :port) :outputs)
                                           :to (%fr-land graph prefix id (get e :into) :inputs)
                                           :port (get e :port) :buffer (get e :buffer) :overflow (get e :overflow)))
                               (get node :in)))
                  (if (%fr-subflow? node)
                      (concat own (%fr-edges (get node :graph) (str prefix id "/")))
                      own)))
              (get graph :order))))

; ---- states and occupancy

(define (%fr-edge-key from port to) (str from "|" (if port (str port) "") "|" to))

(define (%fr-states snapshot)
  (let (nodes (or (get snapshot :nodes) {}))
    (reduce (lambda (m k) (assoc m (str k) (get nodes k))) {} (keys nodes))))

(define (%fr-occupancies snapshot)
  (reduce (lambda (m e) (assoc m (%fr-edge-key (get e :from) (get e :port) (get e :to)) e))
          {} (or (get snapshot :edges) #())))

; Everything a renderer reads: the items, the drawn nodes, the edges, and for a snapshot the state of each node.
(define (%fr-view x)
  (let (snapshot (%fr-input x)
        graph (get snapshot :graph)
        items (%fr-items graph ""))
    (hash-map :graph graph :items items :nodes (%fr-flat items) :edges (%fr-edges graph "")
              :snapshot? (has? snapshot :status)
              :states (%fr-states snapshot) :occupancies (%fr-occupancies snapshot))))

(define (%fr-state view entry) (get (get view :states) (get entry :id)))

(define (%fr-occupancy view e)
  (let (found (get (get view :occupancies) (%fr-edge-key (get e :from) (get e :port) (get e :to))))
    (if (and found (get found :depth))
        (str (get found :depth) "/" (or (get found :cap) "*"))
        nil)))

; ---- the words of a node and an edge

(define (%fr-detail node)
  (let (kind (get node :kind)
        opts (or (get node :opts) {})
        parallel (get opts :parallel))
    (cond (equals kind :stage)
          (str (%flow-kw-name (get node :op))
               (if (and parallel (> parallel 1)) (str " x" parallel) "")
               (if (and (equals (get node :op) :batch) (get opts :size)) (str " " (get opts :size)) ""))
          (and (equals kind :split) (get node :ports))
          (str "split" (join "" (map (lambda (p) (str " " p)) (get node :ports))))
          :else (%flow-kw-name kind))))

; ---- the docstring of a node, as lines under its words

(define %fr-doc-width 20)
(define %fr-doc-lines-most 3)

; The first sentence of a docstring on one line, as a diagram has room for no more.
(define (%fr-doc-sentence doc)
  (let (flat (.Trim (%fr-replace-all doc (list (list "\r" " ") (list "\n" " ") (list "\t" " "))))
        end (.IndexOf flat ". "))
    (if (>= end 0) (.Substring flat 0 (+ end 1)) flat)))

(define (%fr-wrap-words words)
  (reduce (lambda (lines word)
            (let (current (last lines))
              (if (> (+ (.Length current) 1 (.Length word)) %fr-doc-width)
                  (append lines (list word))
                  (append (take (- (%flow-count lines) 1) lines) (list (str current " " word))))))
          (list (first words)) (rest words)))

; The lines of the docstring of the node, as many as there are room for, and none if it has no docstring.
(define (%fr-doc-lines node)
  (let (doc (get node :doc))
    (if (and doc (string? doc))
        (let (words (filter (lambda (w) (not (= w ""))) (.Split (%fr-doc-sentence doc) " ")))
          (if (empty? words)
              '()
              (let (lines (%fr-wrap-words words))
                (if (> (%flow-count lines) %fr-doc-lines-most)
                    (append (take (- %fr-doc-lines-most 1) lines) (list (str (nth (- %fr-doc-lines-most 1) lines) "…")))
                    lines))))
        '())))

; The name of a node in ASCII: its own label if it was given a different one, otherwise its full id.
(define (%fr-name entry)
  (if (= (get entry :label) (get entry :own)) (get entry :id) (get entry :label)))

(define (%fr-buffer-text e)
  (cond (equals (get e :buffer) nil) nil
        (get e :overflow) (str (%flow-kw-name (get e :overflow)) " " (get e :buffer))
        :else (str "buf " (get e :buffer))))

; The words of an edge that its ends and buffer give: the port, then the buffer.
(define (%fr-edge-base e)
  (let (parts (filter (lambda (s) s) (list (if (get e :port) (%flow-kw-name (get e :port)) nil) (%fr-buffer-text e))))
    (if (empty? parts) nil (join ", " parts))))

; The label of an edge: those words, then the occupancy after a semicolon.
(define (%fr-edge-label view e)
  (let (base (%fr-edge-base e)
        occupancy (%fr-occupancy view e))
    (cond (and base occupancy) (str base "; " occupancy)
          base base
          :else occupancy)))

(define (%fr-class state)
  (let (s (if state (get state :state) nil))
    (cond (equals s :running) "running"
          (or (equals s :blocked-on-put) (equals s :blocked-on-take)) "blocked"
          (equals s :failed) "failed"
          (equals s :done) "done"
          :else "idle")))

(define (%fr-replace-all text pairs)
  (reduce (lambda (s p) (.Replace s (first p) (second p))) text pairs))

(define (%fr-indent depth) (apply str (map (lambda (i) "  ") (range 0 depth))))

; ---- Mermaid

(define (%fr-id-char c)
  (cond (System.Char:IsAsciiLetterOrDigit c) (str c)
        (= c #\?) "_q"
        (= c #\!) "_x"
        (= c #\*) "_s"
        (= c #\>) "_to"
        (= c #\<) "_from"
        (= c #\/) "__"
        :else "_"))

(define (%fr-sanitise id) (str "n_" (apply str (map %fr-id-char (.ToCharArray (str id))))))

; The ids as text, in order, each with its mermaid id: a later one that comes out the same gets _2, _3 and so on.
(define (%fr-unique text used n)
  (let (candidate (if (= n 1) text (str text "_" n)))
    (if (has? used candidate) (%fr-unique text used (+ n 1)) candidate)))

(define (%fr-assign ids)
  (get (reduce (lambda (acc id)
                 (let (text (%fr-unique (%fr-sanitise id) (get acc :used) 1))
                   (hash-map :map (assoc (get acc :map) id text) :used (assoc (get acc :used) text true))))
               (hash-map :map {} :used {}) ids)
       :map))

(define (%fr-item-ids items)
  (apply concat (map (lambda (item)
                       (if (equals (first item) :node)
                           (list (get (second item) :id))
                           (cons (get (second item) :id) (%fr-item-ids (nth 2 item)))))
                     items)))

(define (%fr-mermaid-ids view) (%fr-assign (%fr-item-ids (get view :items))))

(define (flow/mermaid-id id)
  "The Mermaid id of a node id: n_ and the id with each character that is not an ASCII letter or digit replaced, as in the flow specification. Use mermaid-ids of the graph where two ids may come out the same."
  (%fr-sanitise id))

(define (flow/mermaid-ids x)
  "A map from each node id of a graph (or snapshot), and of the nodes in its subflows as outer/inner, to its Mermaid id. The ids that would be the same text are told apart with _2, _3 and so on, in node order."
  (let (ids (%fr-mermaid-ids (%fr-view x)))
    (reduce (lambda (m k) (assoc m (symbol k) (get ids k))) {} (keys ids))))

(define %fr-mermaid-escapes
  (list (list "#" "#35;") (list "\"" "#quot;") (list "<" "#lt;") (list ">" "#gt;") (list "&" "#amp;")
        (list "`" "#96;") (list "|" "#124;") (list "\r" "") (list "\n" "<br/>")))

(define (%fr-mm-text s) (%fr-replace-all s %fr-mermaid-escapes))

(define (%fr-mm-shape kind text)
  (cond (equals kind :source) (str "([\"" text "\"])")
        (or (equals kind :split) (equals kind :pub)) (str "{\"" text "\"}")
        (equals kind :merge) (str "((\"" text "\"))")
        (equals kind :mult) (str "{{\"" text "\"}}")
        (equals kind :sink) (str "[[\"" text "\"]]")
        :else (str "[\"" text "\"]")))

(define (%fr-mm-node view ids entry)
  (str (get ids (get entry :id))
       (%fr-mm-shape (get (get entry :node) :kind)
                     (str (%fr-mm-text (get entry :label)) "<br/>" (%fr-mm-text (%fr-detail (get entry :node)))
                          (join "" (map (lambda (line) (str "<br/>" (%fr-mm-text line))) (%fr-doc-lines (get entry :node))))))
       (if (get view :snapshot?) (str ":::" (%fr-class (%fr-state view entry))) "")))

(define (%fr-mm-items view ids items depth)
  (apply concat
         (map (lambda (item)
                (let (entry (second item))
                  (if (equals (first item) :node)
                      (list (str (%fr-indent depth) (%fr-mm-node view ids entry)))
                      (concat (list (str (%fr-indent depth) "subgraph " (get ids (get entry :id))
                                         "[\"" (%fr-mm-text (get entry :label)) "\"]"))
                              (%fr-mm-items view ids (nth 2 item) (+ depth 1))
                              (list (str (%fr-indent depth) "end"))))))
              items)))

; A label of plain words is written as it is, and any other in quotes, as Mermaid reads ; and brackets in one otherwise.
(define (%fr-mm-label text)
  (if (System.Text.RegularExpressions.Regex:IsMatch text "^[A-Za-z0-9 ,/*_.-]+$")
      text
      (str "\"" (%fr-mm-text text) "\"")))

(define (%fr-mm-edge view ids e)
  (let (label (%fr-edge-label view e)
        from (get ids (get e :from))
        to (get ids (get e :to)))
    (if label
        (str "  " from " -->|" (%fr-mm-label label) "| " to)
        (str "  " from " --> " to))))

(define %fr-mermaid-classes
  (list "  classDef idle fill:#eee,stroke:#999,color:#333"
        "  classDef running fill:#cfe8ff,stroke:#2b7bd6,color:#123"
        "  classDef blocked fill:#ffe9b3,stroke:#d69a00,color:#432"
        "  classDef failed fill:#ffc9c9,stroke:#d62b2b,color:#400"
        "  classDef done fill:#d4f2d4,stroke:#2b9a2b,color:#042"))

; ---- the key to the colours of a snapshot

; The states a node is drawn in, with what each says, in the order of the key.
(define %fr-states-key
  (list (list "idle" "not started")
        (list "running" "working")
        (list "blocked" "waiting to put or take")
        (list "failed" "ended with an error")
        (list "done" "finished")))

; Whether the options leave the key on, which they do unless they say {:key false}.
(define (%fr-key? opts)
  (let (given (if (empty? opts) {} (apply hash-map opts)))
    (not (equals (get given :key) false))))

; The key is a column of its own at the left, before the flow. Mermaid lays out what is not linked as blocks under one another,
; so the nodes of the key are chained with links that are not drawn (~~~), which also keeps them in a column, and the key is
; joined in the same way to the nodes that nothing feeds, so that the flow follows it.
(define (%fr-mm-key)
  (concat (list "  subgraph zkey[\"State\"]" "    direction TB")
          (map (lambda (s) (str "    zkey_" (first s) "[\"" (first s) "<br/>" (second s) "\"]:::" (first s))) %fr-states-key)
          (list (str "    " (join " ~~~ " (map (lambda (s) (str "zkey_" (first s))) %fr-states-key))) "  end")))

; The mermaid ids of the nodes that no edge ends at, or of the first node if there are none, as in a cycle.
(define (%fr-mm-roots view ids)
  (let (fed (map (lambda (e) (get e :to)) (get view :edges))
        roots (filter (lambda (entry) (not (some (lambda (to) (equals to (get entry :id))) fed))) (get view :nodes)))
    (map (lambda (entry) (get ids (get entry :id))) (if (empty? roots) (take 1 (get view :nodes)) roots))))

(define (flow/->mermaid x & opts)
  "The Mermaid flowchart (left to right) of a flow graph, or of a snapshot of one, as text. A snapshot adds a class to each node (idle, running, blocked, failed or done) and the occupancy of each edge, and a key that says what the colours are, in a column before the flow, unless the option :key false is given, as in (flow/->mermaid snapshot :key false). A docstring of a node is shown under its words."
  (let (view (%fr-view x)
        ids (%fr-mermaid-ids view)
        key? (and (get view :snapshot?) (%fr-key? opts) (not (empty? (get view :nodes)))))
    (join "\n" (concat (list "flowchart LR")
                       (if key? (%fr-mm-key) '())
                       (%fr-mm-items view ids (get view :items) 1)
                       (map (lambda (e) (%fr-mm-edge view ids e)) (get view :edges))
                       (if key? (map (lambda (id) (str "  zkey ~~~ " id)) (%fr-mm-roots view ids)) '())
                       %fr-mermaid-classes))))

; ---- DOT

(define (%fr-dot-text s)
  (%fr-replace-all s (list (list "\\" "\\\\") (list "\"" "\\\"") (list "\r" "") (list "\n" "\\n"))))

(define (%fr-dot-quote s) (str "\"" (%fr-dot-text s) "\""))

(define (%fr-dot-shape kind)
  (cond (equals kind :source) "ellipse"
        (or (equals kind :split) (equals kind :pub)) "diamond"
        (equals kind :merge) "circle"
        (equals kind :mult) "hexagon"
        (equals kind :sink) "box3d"
        :else "box"))

(define %fr-dot-fills
  { "idle" "#eee" "running" "#cfe8ff" "blocked" "#ffe9b3" "failed" "#ffc9c9" "done" "#d4f2d4" })

(define (%fr-dot-node view entry depth)
  (str (%fr-indent depth) (%fr-dot-quote (get entry :id))
       " [label=\"" (%fr-dot-text (get entry :label)) "\\n" (%fr-dot-text (%fr-detail (get entry :node)))
       (join "" (map (lambda (line) (str "\\n" (%fr-dot-text line))) (%fr-doc-lines (get entry :node))))
       "\" shape=" (%fr-dot-shape (get (get entry :node) :kind))
       (if (string? (get (get entry :node) :doc)) (str " tooltip=" (%fr-dot-quote (get (get entry :node) :doc))) "")
       (if (get view :snapshot?)
           (str " style=filled fillcolor=\"" (get %fr-dot-fills (%fr-class (%fr-state view entry))) "\"")
           "")
       "];"))

(define (%fr-dot-items view items depth)
  (apply concat
         (map (lambda (item)
                (let (entry (second item))
                  (if (equals (first item) :node)
                      (list (%fr-dot-node view entry depth))
                      (concat (list (str (%fr-indent depth) "subgraph " (%fr-dot-quote (str "cluster_" (get entry :id))) " {")
                                    (str (%fr-indent (+ depth 1)) "label=" (%fr-dot-quote (get entry :label)) ";"))
                              (%fr-dot-items view (nth 2 item) (+ depth 1))
                              (list (str (%fr-indent depth) "}"))))))
              items)))

(define (%fr-dot-edge view e)
  (let (label (%fr-edge-label view e))
    (str "  " (%fr-dot-quote (get e :from)) " -> " (%fr-dot-quote (get e :to))
         (if label (str " [label=" (%fr-dot-quote label) "]") "") ";")))

(define (%fr-dot-key)
  (concat (list "  subgraph \"cluster_key\" {" "    label=\"State\";")
          (map (lambda (s)
                 (str "    \"key: " (first s) "\" [label=\"" (first s) "\\n" (second s) "\" shape=box style=filled fillcolor=\""
                      (get %fr-dot-fills (first s)) "\"];"))
               %fr-states-key)
          (list "  }")))

(define (flow/->dot x & opts)
  "The Graphviz DOT digraph (left to right) of a flow graph, or of a snapshot of one, as text. A snapshot fills each node with the colour of its state and labels each edge with its occupancy, and has a key that says what the colours are, unless the option :key false is given."
  (let (view (%fr-view x))
    (join "\n" (concat (list (str "digraph " (%fr-dot-quote (str (get (get view :graph) :name))) " {")
                             "  rankdir=LR;"
                             "  node [shape=box];")
                       (%fr-dot-items view (get view :items) 1)
                       (map (lambda (e) (%fr-dot-edge view e)) (get view :edges))
                       (if (and (get view :snapshot?) (%fr-key? opts)) (%fr-dot-key) '())
                       (list "}")))))

; ---- ASCII

(define (%fr-state-text view entry)
  (let (state (%fr-state view entry))
    (if state
        (str " [" (%flow-kw-name (or (get state :state) :idle))
             (if (get state :workers) (str " " (nth 0 (get state :workers)) "/" (nth 1 (get state :workers))) "")
             " in=" (or (get state :in) 0) " out=" (or (get state :out) 0) "]")
        "")))

(define (%fr-node-text view entry)
  (str (%fr-name entry) " (" (%fr-detail (get entry :node)) ")" (%fr-state-text view entry)))

(define (%fr-count-by key edges)
  (reduce (lambda (m e) (assoc m (get e key) (+ 1 (or (get m (get e key)) 0)))) {} edges))

; One line when the nodes make a single chain from one node that nothing feeds.
(define (%fr-chain view)
  (let (nodes (get view :nodes)
        edges (get view :edges)
        ins (%fr-count-by :to edges)
        outs (%fr-count-by :from edges)
        starts (filter (lambda (n) (not (has? ins (get n :id)))) nodes))
    (if (and (every? (lambda (c) (<= c 1)) (vals ins))
             (every? (lambda (c) (<= c 1)) (vals outs))
             (= (%flow-count starts) 1))
        (let (by-id (reduce (lambda (m n) (assoc m (get n :id) n)) {} nodes)
              next (reduce (lambda (m e) (assoc m (get e :from) e)) {} edges)
              walk (lambda (self entry) (let (e (get next (get entry :id)))
                                          (cons (list entry e) (if e (self self (get by-id (get e :to))) '()))))
              chain (walk walk (first starts)))
          (if (= (%flow-count chain) (%flow-count nodes)) chain nil))
        nil)))

(define (%fr-chain-link view e)
  (let (base (%fr-edge-base e)
        occupancy (%fr-occupancy view e))
    (if (or base occupancy)
        (str " --" (if base (str "[" base "]") "") (if occupancy (str "(" occupancy ")") "") "--> ")
        " --> ")))

(define (%fr-ascii-chain view chain)
  (apply str (map (lambda (pair)
                    (str (%fr-node-text view (first pair)) (if (second pair) (%fr-chain-link view (second pair)) "")))
                  chain)))

; The nodes with everything before them already placed, ties by node order, then what is left over if there is a cycle.
(define (%fr-topological nodes edges)
  (let (sources (reduce (lambda (m e) (assoc m (get e :to) (cons (get e :from) (or (get m (get e :to)) '())))) {} edges)
        step (lambda (self placed todo)
               (if (empty? todo)
                   '()
                   (let (ready (filter (lambda (n) (every? (lambda (s) (has? placed s)) (or (get sources (get n :id)) '()))) todo)
                         pick (if (empty? ready) (first todo) (first ready)))
                     (cons pick (self self (assoc placed (get pick :id) true)
                                      (filter (lambda (n) (not (= (get n :id) (get pick :id)))) todo)))))))
    (step step {} nodes)))

(define (%fr-edge-line view by-id e)
  (str "  " (if (get e :port) (str "[" (get e :port) "] ") "") "--> " (%fr-name (get by-id (get e :to)))
       (let (buffer (%fr-buffer-text e)) (if buffer (str " [" buffer "]") ""))
       (let (occupancy (%fr-occupancy view e)) (if occupancy (str " (" occupancy ")") ""))))

(define (%fr-ascii-blocks view)
  (let (nodes (get view :nodes)
        edges (get view :edges)
        by-id (reduce (lambda (m n) (assoc m (get n :id) n)) {} nodes))
    (join "\n"
          (apply concat
                 (map (lambda (entry)
                        (cons (%fr-node-text view entry)
                              (map (lambda (e) (%fr-edge-line view by-id e))
                                   (filter (lambda (e) (= (get e :from) (get entry :id))) edges))))
                      (%fr-topological nodes edges))))))

(define (flow/->ascii x)
  "A flow graph, or a snapshot of one, as plain text: one line for a chain of nodes, otherwise a block for each node in order with a line for each edge out of it. A snapshot adds the state and counts of each node and the occupancy of each edge."
  (let (view (%fr-view x)
        chain (%fr-chain view))
    (cond (empty? (get view :nodes)) ""
          chain (%fr-ascii-chain view chain)
          :else (%fr-ascii-blocks view))))

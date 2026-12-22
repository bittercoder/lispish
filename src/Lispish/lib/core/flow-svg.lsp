(needs flow flow-render display collections sequences strings)

; Drawing a flow as SVG: a layered graph, left to right. Nodes go in layers by the longest path to them, are ordered in a
; layer by sweeps that bring each near the nodes it is joined to, and are drawn in the shape of their kind. The picture is
; a pure function of the data, standalone, with literal colours (the theme option picks them) and no script or style
; sheet, so that any viewer, and the terminal's own rasteriser, draw the same.

; ---- the colours

(define %sv-light
  { :bg "#ffffff" :text "#1f2328" :muted "#57606a" :node "#f6f8fa" :stroke "#57606a" :edge "#57606a"
  :cluster "#f3f5f7" :cluster-stroke "#afb8c1"
  "idle" #("#eeeeee" "#999999") "running" #("#cfe8ff" "#2b7bd6") "blocked" #("#ffe9b3" "#d69a00")
  "failed" #("#ffc9c9" "#d62b2b") "done" #("#d4f2d4" "#2b9a2b") })

(define %sv-dark
  { :bg "#0d1117" :text "#e6edf3" :muted "#8b949e" :node "#161b22" :stroke "#8b949e" :edge "#8b949e"
  :cluster "#10151c" :cluster-stroke "#3d444d"
  "idle" #("#30363d" "#8b949e") "running" #("#12304f" "#58a6ff") "blocked" #("#4d3a0a" "#d29922")
  "failed" #("#4c1a1a" "#f85149") "done" #("#123d1f" "#3fb950") })

(define (%sv-palette theme)
  (cond (or (nil? theme) (equals theme :light)) %sv-light
        (equals theme :dark) %sv-dark
        :else (raise-error (str "the theme of a flow picture is :light or :dark, not " (pr-str theme)))))

; ---- text

(define %sv-escapes (list (list "&" "&amp;") (list "<" "&lt;") (list ">" "&gt;") (list "\"" "&quot;") (list "\r" "") (list "\n" " ")))

(define (%sv-text s) (%fr-replace-all (str s) %sv-escapes))

; The room for text at a size: 6 tenths of the size a character, rounded up, about what a sans-serif font takes on average.
(define (%sv-width s size) (quot (+ (* 6 size (.Length (str s))) 9) 10))

(define (%sv-a k v) (str " " k "=\"" v "\""))

(define (%sv-label x y anchor size fill s)
  (str "<text" (%sv-a "x" x) (%sv-a "y" y) (%sv-a "text-anchor" anchor) (%sv-a "font-family" "sans-serif")
       (%sv-a "font-size" size) (%sv-a "fill" fill) ">" (%sv-text s) "</text>"))

; ---- the words and the size of a node

(define (%sv-parallel node)
  (let (p (get (or (get node :opts) {}) :parallel))
    (if (and p (> p 1)) p nil)))

(define (%sv-detail node)
  (let (text (%fr-detail node)
        p (%sv-parallel node))
    (if p (.Replace text (str " x" p) "") text)))

(define (%sv-kind node)
  (let (kind (get node :kind))
    (cond (or (equals kind :split) (equals kind :pub)) :diamond
          (equals kind :merge) :circle
          (equals kind :mult) :hexagon
          (equals kind :source) :stadium
          (equals kind :sink) :double
          :else :box)))

(define (%sv-size entry)
  (let (node (get entry :node)
        shape (%sv-kind node)
        text (max (%sv-width (get entry :label) 12) (%sv-width (%sv-detail node) 10))
        base (max 84 (+ text 28)))
    (cond (equals shape :diamond) (list (max 100 (+ (quot (* 3 text) 2) 24)) 68)
          (or (equals shape :circle) (equals shape :hexagon)) (let (d (max 60 (+ text 24))) (list d d))
          (equals shape :stadium) (list (+ base 12) 48)
          :else (list base 48))))

; ---- layers

; The layer of each node: one after the latest of those that feed it. Rounds as many as there are nodes settle it, and a
; cycle stops at the last layer, so that every edge of a cycle still goes somewhere.
(define (%sv-layers ids edges)
  (let (cap (- (%flow-count ids) 1)
        start (reduce (lambda (m id) (assoc m id 0)) {} ids)
        relax (lambda (m e)
                (let (a (get e :from) b (get e :to))
                  (if (= a b) m (assoc m b (min cap (max (get m b) (+ 1 (get m a))))))))
        round (lambda (m r) (reduce relax m edges)))
    (reduce round start (range 0 (%flow-count ids)))))

(define (%sv-index-by-layer ids layers)
  (reduce (lambda (m id) (assoc m (get layers id) (append (or (get m (get layers id)) '()) (list id)))) {} ids))

(define (%sv-positions orders)
  (reduce (lambda (m l)
            (reduce (lambda (m2 i) (assoc m2 (nth i (get orders l)) i)) m (range 0 (%flow-count (get orders l)))))
          {} (keys orders)))

(define (%sv-neighbours edges key other)
  (reduce (lambda (m e) (assoc m (get e key) (append (or (get m (get e key)) '()) (list (get e other))))) {} edges))

; One layer ordered by the average position of the nodes it is joined to in the other layers, those that are not joined
; to any staying where they are.
(define (%sv-reorder orders layers nbrs l)
  (let (pos (%sv-positions orders)
        current (get orders l)
        key (lambda (id)
              (let (ns (filter (lambda (m) (not (= (get layers m) l))) (or (get nbrs id) '())))
                (if (empty? ns)
                    (get pos id)
                    (/ (apply + (map (lambda (m) (get pos m)) ns)) (%flow-count ns)))))
        keyed (map (lambda (id) (list (key id) id)) current))
    (assoc orders l (map second (sort (lambda (a b) (< (first a) (first b))) keyed)))))

(define (%sv-merge-lists a b)
  (reduce (lambda (m k) (assoc m k (concat (or (get m k) '()) (get b k)))) a (keys b)))

(define (%sv-sweeps orders layers edges top)
  (let (all (%sv-merge-lists (%sv-neighbours edges :to :from) (%sv-neighbours edges :from :to))
        forward (range 1 (+ top 1))
        backward (reverse (range 0 top))
        sweep (lambda (ords ls) (reduce (lambda (o l) (%sv-reorder o layers all l)) ords ls)))
    (reduce (lambda (ords round) (sweep (sweep ords forward) backward)) orders (range 0 4))))

; ---- clusters stay together

; For each node, the ids of the clusters around it, outermost first.
(define (%sv-path-pairs items path)
  (apply concat
         (map (lambda (item)
                (let (entry (second item))
                  (if (equals (first item) :node)
                      (list (list (get entry :id) path))
                      (%sv-path-pairs (nth 2 item) (append path (list (get entry :id)))))))
              items)))

(define (%sv-paths items)
  (reduce (lambda (m p) (assoc m (first p) (second p))) {} (%sv-path-pairs items '())))

; The nodes of a layer in order, but with those of one cluster side by side, at the place of the first of them.
(define (%sv-group ids paths depth)
  (let (key (lambda (id) (let (p (get paths id)) (if (> (%flow-count p) depth) (nth depth p) id)))
        firsts (reduce (lambda (acc id) (if (empty? (filter (lambda (k) (= k (key id))) acc)) (append acc (list (key id))) acc))
                       '() ids))
    (apply concat
           (map (lambda (k)
                  (let (members (filter (lambda (id) (= (key id) k)) ids))
                    (if (and (= (%flow-count members) 1) (= (first members) k))
                        members
                        (%sv-group members paths (+ depth 1)))))
                firsts))))

; ---- where everything goes

(define %sv-margin 28)

; The edges whose label sits between the layers they join need room: the gap before a layer is the wider of 72 and its
; longest label.
(define (%sv-label-width view e)
  (let (label (%fr-edge-label view e))
    (if label (+ 20 (max (%sv-width label 10) (if (get (get (get view :occupancies) (%fr-edge-key (get e :from) (get e :port) (get e :to))) :cap) 44 0))) 0)))

(define (%sv-layout view)
  (let (nodes (get view :nodes)
        edges (get view :edges)
        ids (map (lambda (n) (get n :id)) nodes)
        by-id (reduce (lambda (m n) (assoc m (get n :id) n)) {} nodes)
        layers (%sv-layers ids edges)
        top (apply max 0 (vals layers))
        paths (%sv-paths (get view :items))
        depth (apply max 0 (map %flow-count (vals paths)))
        swept (%sv-sweeps (%sv-index-by-layer ids layers) layers edges top)
        orders (reduce (lambda (m l) (assoc m l (%sv-group (get swept l) paths 0))) {} (keys swept))
        sizes (reduce (lambda (m n) (assoc m (get n :id) (%sv-size n))) {} nodes)
        column (lambda (l) (get orders l))
        widest (lambda (l) (apply max 0 (map (lambda (id) (first (get sizes id))) (column l))))
        gap (lambda (l) (if (= l 0) 0
                            (max 72 (apply max 0 (map (lambda (e) (%sv-label-width view e))
                                                      (filter (lambda (e) (= (get layers (get e :to)) l)) edges))))))
        lefts (get (reduce (lambda (acc l)
                             (let (x (+ (get acc :x) (gap l)))
                               (hash-map :x (+ x (widest l)) :lefts (assoc (get acc :lefts) l x))))
                           (hash-map :x (+ %sv-margin (* 14 depth)) :lefts {}) (range 0 (+ top 1)))
                   :lefts)
        ygap (+ 34 (* 22 depth))
        heights (lambda (l) (+ (apply + (map (lambda (id) (second (get sizes id))) (column l))) (* ygap (max 0 (- (%flow-count (column l)) 1)))))
        tallest (apply max 0 (map heights (range 0 (+ top 1))))
        ytop (+ %sv-margin 20 (* 30 depth))
        place (lambda (m l)
                (let (x0 (get lefts l)
                      w (widest l))
                  (get (reduce (lambda (acc id)
                                 (let (size (get sizes id))
                                   (hash-map :y (+ (get acc :y) (second size) ygap)
                                             :placed (assoc (get acc :placed) id
                                                            (hash-map :entry (get by-id id) :w (first size) :h (second size)
                                                                      :x (+ x0 (quot (- w (first size)) 2)) :y (get acc :y))))))
                               (hash-map :y (+ ytop (quot (- tallest (heights l)) 2)) :placed m) (column l))
                       :placed)))
        placed (reduce place {} (range 0 (+ top 1))))
    (hash-map :placed placed :layers layers :tallest tallest :ytop ytop :depth depth
              :right (+ (get lefts top) (widest top)))))

(define (%sv-box p) (list (get p :x) (get p :y) (+ (get p :x) (get p :w)) (+ (get p :y) (get p :h))))

(define (%sv-union boxes)
  (list (apply min (map first boxes)) (apply min (map second boxes))
        (apply max (map (lambda (b) (nth 2 b)) boxes)) (apply max (map (lambda (b) (nth 3 b)) boxes))))

; The box of an item: of a node, and of a cluster around its items, with room for its title above.
(define (%sv-item-box item placed)
  (if (equals (first item) :node)
      (%sv-box (get placed (get (second item) :id)))
      (let (b (%sv-union (map (lambda (i) (%sv-item-box i placed)) (nth 2 item))))
        (list (- (first b) 14) (- (second b) 28) (+ (nth 2 b) 14) (+ (nth 3 b) 14)))))

; The clusters, each before those inside it, as (entry box).
(define (%sv-clusters items placed)
  (apply concat
         (map (lambda (item)
                (if (equals (first item) :node)
                    '()
                    (cons (list (second item) (%sv-item-box item placed)) (%sv-clusters (nth 2 item) placed))))
              items)))

; ---- drawing

(define (%sv-node-colours pal view entry)
  (if (get view :snapshot?)
      (get pal (%fr-class (%fr-state view entry)))
      (list (get pal :node) (get pal :stroke))))

(define (%sv-shape pal shape x y w h fill stroke)
  (let (cx (+ x (quot w 2))
        cy (+ y (quot h 2))
        paint (str (%sv-a "fill" fill) (%sv-a "stroke" stroke) (%sv-a "stroke-width" 1.5))
        points (lambda (ps) (join " " (map (lambda (p) (str (first p) "," (second p))) ps))))
    (cond (equals shape :diamond) (str "<polygon" (%sv-a "points" (points (list (list cx y) (list (+ x w) cy) (list cx (+ y h)) (list x cy)))) paint "/>")
          (equals shape :circle) (str "<circle" (%sv-a "cx" cx) (%sv-a "cy" cy) (%sv-a "r" (quot w 2)) paint "/>")
          (equals shape :hexagon) (let (i (quot w 5))
                                    (str "<polygon" (%sv-a "points" (points (list (list (+ x i) y) (list (- (+ x w) i) y) (list (+ x w) cy)
                                                                                  (list (- (+ x w) i) (+ y h)) (list (+ x i) (+ y h)) (list x cy))))
                                         paint "/>"))
          :else (let (rx (if (equals shape :stadium) (quot h 2) 8))
                  (str "<rect" (%sv-a "x" x) (%sv-a "y" y) (%sv-a "width" w) (%sv-a "height" h) (%sv-a "rx" rx) paint "/>"
                       (if (equals shape :double)
                           (str "<rect" (%sv-a "x" (+ x 4)) (%sv-a "y" (+ y 4)) (%sv-a "width" (- w 8)) (%sv-a "height" (- h 8))
                                (%sv-a "rx" 4) (%sv-a "fill" "none") (%sv-a "stroke" stroke) (%sv-a "stroke-width" 1) "/>")
                           ""))))))

(define (%sv-node pal view ids p)
  (let (entry (get p :entry)
        node (get entry :node)
        shape (%sv-kind node)
        colours (%sv-node-colours pal view entry)
        x (get p :x) y (get p :y) w (get p :w) h (get p :h)
        cx (+ x (quot w 2))
        cy (+ y (quot h 2))
        parallel (%sv-parallel node)
        badge (if parallel (str "x" parallel) nil)
        bw (if badge (+ 10 (%sv-width badge 10)) 0))
    (join ""
          (list "<g" (%sv-a "id" (get ids (get entry :id)))
                (%sv-a "class" (str "node " (%flow-kw-name (or (get node :kind) :stage))
                                    (if (get view :snapshot?) (str " " (%fr-class (%fr-state view entry))) "")))
                ">"
                "<title>" (%sv-text (if (string? (get node :doc)) (str (get entry :id) ": " (get node :doc)) (get entry :id))) "</title>"
                (%sv-shape pal shape x y w h (first colours) (second colours))
                (%sv-label cx (- cy 1) "middle" 12 (get pal :text) (get entry :label))
                (%sv-label cx (+ cy 13) "middle" 10 (get pal :muted) (%sv-detail node))
                (if badge
                    (str "<rect" (%sv-a "x" (- (+ x w) bw -4)) (%sv-a "y" (- y 8)) (%sv-a "width" bw) (%sv-a "height" 15)
                         (%sv-a "rx" 7) (%sv-a "fill" (second colours)) "/>"
                         (%sv-label (+ (- (+ x w) bw -4) (quot bw 2)) (+ y 3) "middle" 10 (get pal :bg) badge))
                    "")
                "</g>"))))

(define (%sv-cluster pal ids c)
  (let (entry (first c)
        b (second c))
    (str "<g" (%sv-a "id" (get ids (get entry :id))) (%sv-a "class" "cluster") ">"
         "<rect" (%sv-a "x" (first b)) (%sv-a "y" (second b)) (%sv-a "width" (- (nth 2 b) (first b))) (%sv-a "height" (- (nth 3 b) (second b)))
         (%sv-a "rx" 10) (%sv-a "fill" (get pal :cluster)) (%sv-a "stroke" (get pal :cluster-stroke)) (%sv-a "stroke-width" 1) "/>"
         (%sv-label (+ (first b) 10) (+ (second b) 15) "start" 11 (get pal :muted) (get entry :label))
         "</g>")))

(define (%sv-edge-bar pal view e mx my)
  (let (found (get (get view :occupancies) (%fr-edge-key (get e :from) (get e :port) (get e :to))))
    (if (and found (get found :depth) (get found :cap) (> (get found :cap) 0))
        (let (full (>= (get found :depth) (get found :cap))
              filled (quot (* 40 (min (get found :depth) (get found :cap))) (get found :cap)))
          (str "<rect" (%sv-a "x" (- mx 20)) (%sv-a "y" (+ my 4)) (%sv-a "width" 40) (%sv-a "height" 5) (%sv-a "rx" 2)
               (%sv-a "fill" (get pal :bg)) (%sv-a "stroke" (get pal :muted)) (%sv-a "stroke-width" 0.75) "/>"
               (if (> filled 0)
                   (str "<rect" (%sv-a "x" (- mx 20)) (%sv-a "y" (+ my 4)) (%sv-a "width" filled) (%sv-a "height" 5) (%sv-a "rx" 2)
                        (%sv-a "fill" (second (get pal (if full "blocked" "running")))) "/>")
                   "")))
        "")))

(define (%sv-edge pal view layout dip n e)
  (let (placed (get layout :placed)
        a (get placed (get e :from))
        b (get placed (get e :to))
        x1 (+ (get a :x) (get a :w))
        y1 (+ (get a :y) (quot (get a :h) 2))
        x2 (get b :x)
        y2 (+ (get b :y) (quot (get b :h) 2))
        back (<= x2 (+ x1 8))
        dx (max 24 (quot (- x2 x1) 2))
        label (%fr-edge-label view e)
        long? (> (- (get (get layout :layers) (get e :to)) (get (get layout :layers) (get e :from))) 1)
        mx (cond back (quot (+ x1 x2) 2)
                 long? (- x2 20 (quot (max 40 (+ 8 (%sv-width (or label "") 10))) 2))
                 :else (quot (+ x1 x2) 2))
        my (cond back dip long? y2 :else (quot (+ y1 y2) 2))
        d (if back
              (str "M " x1 " " y1 " C " (+ x1 50) " " y1 " " (+ mx 50) " " my " " mx " " my
                   " C " (- mx 50) " " my " " (- x2 50) " " y2 " " (- x2 9) " " y2)
              (str "M " x1 " " y1 " C " (+ x1 dx) " " y1 " " (- x2 dx) " " y2 " " (- x2 9) " " y2)))
    (hash-map
     :line (str "<path" (%sv-a "id" (str "e" n)) (%sv-a "class" "edge") (%sv-a "d" d) (%sv-a "fill" "none")
                (%sv-a "stroke" (get pal :edge)) (%sv-a "stroke-width" 1.5) "/>")
     :tip (str "<polygon" (%sv-a "points" (str x2 "," y2 " " (- x2 10) "," (- y2 4) " " (- x2 10) "," (+ y2 4)))
               (%sv-a "fill" (get pal :edge)) "/>")
     :label (if label
                (let (w (+ 8 (%sv-width label 10)))
                  (str "<rect" (%sv-a "x" (- mx (quot w 2))) (%sv-a "y" (- my 17)) (%sv-a "width" w) (%sv-a "height" 14)
                       (%sv-a "rx" 3) (%sv-a "fill" (get pal :bg)) "/>"
                       (%sv-label mx (- my 6) "middle" 10 (get pal :muted) label)))
                "")
     :bar (%sv-edge-bar pal view e mx my))))

(define (%sv-options opts)
  (if (empty? opts) {} (apply hash-map opts)))

; ---- the key to the colours of a snapshot, in a row under the picture

(define %sv-key-height 30)

; The width of the swatch and words of a state.
(define (%sv-key-width state) (+ 16 6 (%sv-width (first state) 11) 22))

(define (%sv-key-total) (apply + (map %sv-key-width %fr-states-key)))

; The swatches and words of the key, from x, with the row's top at y.
(define (%sv-key pal x y)
  (first
   (reduce (lambda (acc state)
             (let (at (second acc)
                   colours (get pal (first state)))
               (list (append (first acc)
                             (list (str "<g" (%sv-a "class" "key") ">"
                                        "<title>" (%sv-text (str (first state) ": " (second state))) "</title>"
                                        "<rect" (%sv-a "x" at) (%sv-a "y" y) (%sv-a "width" 16) (%sv-a "height" 16) (%sv-a "rx" 3)
                                        (%sv-a "fill" (first colours)) (%sv-a "stroke" (second colours)) (%sv-a "stroke-width" 1.5) "/>"
                                        (%sv-label (+ at 22) (+ y 8) "start" 11 (get pal :text) (first state))
                                        "</g>")))
                     (+ at (%sv-key-width state)))))
           (list '() x) %fr-states-key)))

(define (flow/->svg x & opts)
  "The SVG picture of a flow graph, or of a snapshot of one, as text: a standalone document with a viewBox, laid out left to right in layers, a node in the shape of its kind, an edge as a curve with an arrowhead and its port and buffer, and for a snapshot each node in the colours of its state and each bounded edge with a bar of how full it is. The same data gives the same text. A snapshot has a key under it that says what the colours are. Options: :theme, :light (the default) or :dark, and :key false to leave the key out."
  (let (view (%fr-view x)
        pal (%sv-palette (get (%sv-options opts) :theme))
        ids (%fr-mermaid-ids view)
        layout (%sv-layout view)
        placed (get layout :placed)
        clusters (%sv-clusters (get view :items) placed)
        nodes (get view :nodes)
        bottom (+ (get layout :ytop) (get layout :tallest))
        back? (%sv-back? view layout)
        dip (+ bottom 36)
        edges (map (lambda (i) (%sv-edge pal view layout dip i (nth i (get view :edges)))) (range 0 (%flow-count (get view :edges))))
        cluster-bottom (apply max bottom (map (lambda (c) (nth 3 (second c))) clusters))
        cluster-right (apply max (get layout :right) (map (lambda (c) (nth 2 (second c))) clusters))
        key? (and (get view :snapshot?) (%fr-key? opts))
        drawn (max cluster-bottom (if back? (+ dip 14) 0))
        width (max (+ cluster-right %sv-margin) (if key? (+ (%sv-key-total) (* 2 %sv-margin)) 0))
        height (+ drawn (if key? (+ 14 %sv-key-height) 0) %sv-margin))
    (if (empty? nodes)
        (str "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\" width=\"8\" height=\"8\"/>")
        (join "\n"
              (concat (list (str "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " width " " height "\" width=\"" width
                                 "\" height=\"" height "\" role=\"img\">")
                            (str "<title>" (%sv-text (get (get view :graph) :name)) "</title>")
                            (str "<rect" (%sv-a "width" width) (%sv-a "height" height) (%sv-a "fill" (get pal :bg)) "/>"))
                      (map (lambda (c) (%sv-cluster pal ids c)) clusters)
                      (map (lambda (e) (get e :line)) edges)
                      (map (lambda (n) (%sv-node pal view ids (get placed (get n :id)))) nodes)
                      (map (lambda (e) (get e :tip)) edges)
                      (map (lambda (e) (get e :bar)) edges)
                      (map (lambda (e) (get e :label)) edges)
                      (if key? (%sv-key pal %sv-margin (+ drawn 14)) '())
                      (list "</svg>"))))))

(define (%sv-back? view layout)
  (let (placed (get layout :placed))
    (not (empty? (filter (lambda (e) (<= (get (get placed (get e :to)) :x) (+ (get (get placed (get e :from)) :x) (get (get placed (get e :from)) :w) 8)))
                         (get view :edges))))))

; ---- showing a flow

(define (%sv-bundle x)
  { "text/plain" (flow/->ascii x) "text/vnd.mermaid" (flow/->mermaid x) "image/svg+xml" (flow/->svg x) })

(register-display! (lambda (x) (or (%fr-graph? x) (%fr-snapshot? x))) %sv-bundle)

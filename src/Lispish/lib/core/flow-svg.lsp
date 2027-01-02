(needs flow flow-render display collections sequences strings assume)

; Drawing a flow as SVG: a layered graph, left to right. Nodes go in layers by the longest path to them, are ordered in a
; layer by sweeps that bring each near the nodes it is joined to, and are drawn in the shape of their kind. The picture is
; a pure function of the data, standalone, with literal colours (the theme option picks them) and no script or style
; sheet, so that any viewer, and the terminal's own rasteriser, draw the same.

(deftype %Placed {:entry %Entry :w Integer :h Integer :x Integer :y Integer})
(deftype %Layout {:placed (Map String %Placed) :layers (Map String Integer) :tallest Integer :ytop Integer :depth Integer
                  :right Integer})

; ---- the colours

(def %sv-light
  {:bg "#ffffff" :text "#1f2328" :muted "#57606a" :node "#f6f8fa" :stroke "#57606a" :edge "#57606a"
   :cluster "#f3f5f7" :cluster-stroke "#afb8c1"
   "idle" ["#eeeeee" "#999999"] "running" ["#cfe8ff" "#2b7bd6"] "blocked" ["#ffe9b3" "#d69a00"]
   "failed" ["#ffc9c9" "#d62b2b"] "done" ["#d4f2d4" "#2b9a2b"]})

(def %sv-dark
  {:bg "#0d1117" :text "#e6edf3" :muted "#8b949e" :node "#161b22" :stroke "#8b949e" :edge "#8b949e"
   :cluster "#10151c" :cluster-stroke "#3d444d"
   "idle" ["#30363d" "#8b949e"] "running" ["#12304f" "#58a6ff"] "blocked" ["#4d3a0a" "#d29922"]
   "failed" ["#4c1a1a" "#f85149"] "done" ["#123d1f" "#3fb950"]})

(defn %sv-palette [theme] :returns Map (if (equals theme :dark) %sv-dark %sv-light))

; ---- text

(def %sv-escapes (list (list "&" "&amp;") (list "<" "&lt;") (list ">" "&gt;") (list "\"" "&quot;") (list "\r" "") (list "\n" " ")))

(defn %sv-text [s] :returns String (%fr-replace-all (str s) %sv-escapes))

; The room for text at a size: 6 tenths of the size a character, rounded up, about what a sans-serif font takes on average.
(defn %sv-width [s size] :returns Integer
  (let [size (%assume Integer size)]
    (quot (+ (* 6 size (.Length (str s))) 9) 10)))

(defn %sv-a [k v] :returns String (str " " k "=\"" v "\""))

(defn %sv-label [x y anchor size fill s] :returns String
  (str "<text" (%sv-a "x" x) (%sv-a "y" y) (%sv-a "text-anchor" anchor) (%sv-a "font-family" "sans-serif")
       (%sv-a "font-size" size) (%sv-a "fill" fill) ">" (%sv-text s) "</text>"))

; ---- the words and the size of a node

(defn %sv-parallel [node] :returns Any
  (let [p (get (?? (get node :opts) {}) :parallel)]
    (if (and (some? p) (> p 1)) p nil)))

(defn %sv-detail [node] :returns String
  (let [text (%fr-detail node)
        p (%sv-parallel node)]
    (if (some? p) (.Replace text (str " x" p) "") text)))

(defn %sv-kind [node] :returns Keyword
  (let [kind (get node :kind)]
    (cond (or (equals kind :split) (equals kind :pub)) :diamond
          (equals kind :merge) :circle
          (equals kind :mult) :hexagon
          (equals kind :source) :stadium
          (equals kind :sink) :double
          :else :box)))

(defn %sv-size [entry] :returns (Seq Integer)
  (let [node (get entry :node)
        shape (%sv-kind node)
        text (max (%sv-width (get entry :label) 12) (%sv-width (%sv-detail node) 10))
        base (max 84 (+ text 28))]
    (cond (equals shape :diamond) (list (max 100 (+ (quot (* 3 text) 2) 24)) 68)
          (or (equals shape :circle) (equals shape :hexagon)) (let [d (max 60 (+ text 24))] (list d d))
          (equals shape :stadium) (list (+ base 12) 48)
          :else (list base 48))))

; ---- layers

; The layer of each node: one after the latest of those that feed it. Rounds as many as there are nodes settle it, and a
; cycle stops at the last layer, so that every edge of a cycle still goes somewhere.
(defn %sv-layers [ids edges] :returns Map
  (%assume Map
           (let [ids (%assume (Seq String) ids)
                 edges (%assume (Seq %DrawnEdge) edges)]
             (let [cap (- (%assume Integer (%flow-count ids)) 1)
                   start (reduce (fn [m id] (assoc m id 0)) {} ids)
                   relax (fn [m e]
                           (let [e (%assume %DrawnEdge e)
                                 a (get e :from) b (get e :to)]
                             (let [m (%assume (Map String Integer) m)]
                               (if (= a b) m (assoc m b (min cap (max (?? (get m b) 0) (+ 1 (?? (get m a) 0)))))))))
                   round (fn [m r] (reduce relax m edges))]
               (reduce round start (range 0 (%assume Integer (%flow-count ids))))))))

(defn %sv-index-by-layer [ids layers] :returns Map
  (let [ids (%assume (Seq String) ids)
        layers (%assume Map layers)]
    (reduce (fn [m id] (let [m (%assume Map m)] (assoc m (get layers id) (append (%assume Seq (?? (get m (get layers id)) '())) (list id))))) {} ids)))

(defn %sv-positions [orders] :returns Map
  (let [orders (%assume Map orders)]
    (reduce (fn [m l]
              (let [ids (%assume (Seq String) (get orders l))]
                (reduce (fn [m2 i] (assoc (%assume Map m2) (nth i ids) i)) m (range 0 (%assume Integer (%flow-count ids))))))
            {} (keys orders))))

(defn %sv-neighbours [edges key other] :returns Map
  (let [edges (%assume (Seq %DrawnEdge) edges)]
    (reduce (fn [m e] (let [m (%assume Map m)
                            k (get (%assume Map e) key)]
                        (assoc m k (append (%assume Seq (?? (get m k) '())) (list (get (%assume Map e) other)))))) {} edges)))

; One layer ordered by the average position of the nodes it is joined to in the other layers, those that are not joined
; to any staying where they are.
(defn %sv-reorder [orders layers nbrs l] :returns Map
  (let [pos (%sv-positions orders)
        current (%assume (Seq String) (get (%assume Map orders) l))
        key (fn [id]
              (let [ns (filter (fn [m] (not (= (get layers m) l))) (%assume Seq (?? (get (%assume Map nbrs) id) '())))]
                (if (empty? ns)
                    (get pos id)
                    (/ (%assume Integer (apply + (map (fn [m] (get pos m)) ns))) (%assume Integer (%flow-count ns))))))
        keyed (map (fn [id] (list (key id) id)) current)]
    (assoc (%assume Map orders) l (map second (sort (fn [a b] (< (%assume Number (first (%assume (Seq Any) a))) (%assume Number (first (%assume (Seq Any) b))))) keyed)))))

(defn %sv-merge-lists [a b] :returns Map
  (reduce (fn [m k] (let [m (%assume Map m)]
                      (assoc m k (concat (%assume Seq (?? (get m k) '())) (%assume Seq (get (%assume Map b) k)))))) a (keys (%assume Map b))))

(defn %sv-sweeps [orders layers edges top] :returns Map
  (%assume Map
           (let [top (%assume Integer top)]
             (let [all (%sv-merge-lists (%sv-neighbours edges :to :from) (%sv-neighbours edges :from :to))
                   forward (range 1 (+ top 1))
                   backward (reverse (range 0 top))
                   sweep (fn [ords ls] (reduce (fn [o l] (%sv-reorder o layers all l)) ords (%assume Seq ls)))]
               (reduce (fn [ords round] (sweep (sweep ords forward) backward)) orders (range 0 4))))))

; ---- clusters stay together

; For each node, the ids of the clusters around it, outermost first.
(defn %sv-path-pairs [items path] :returns (or Seq nil)
  (%assume (or Seq nil) (apply concat
                               (map (fn [item]
                                      (let [item (%assume (Seq Any) item)
                                            entry (%assume %Entry (second item))]
                                        (if (equals (first item) :node)
                                            (list (list (get entry :id) path))
                                            (%sv-path-pairs (nth 2 item) (append (%assume Seq path) (list (get entry :id)))))))
                                    (%assume Seq items)))))

(defn %sv-paths [items] :returns Map
  (reduce (fn [m p] (let [p (%assume (Seq Any) p)]
                      (assoc (%assume Map m) (first p) (second p)))) {} (%sv-path-pairs items '())))

; The nodes of a layer in order, but with those of one cluster side by side, at the place of the first of them.
(defn %sv-group [ids paths depth] :returns (or Seq nil)
  (%assume (or Seq nil)
           (let [ids (%assume (Seq String) ids)
                 paths (%assume Map paths)
                 depth (%assume Integer depth)]
             (let [key (fn [id] (let [p (get paths id)] (if (> (%assume Integer (%flow-count p)) depth) (nth depth (%assume (Seq Any) p)) id)))
                   firsts (reduce (fn [acc id] (if (empty? (filter (fn [k] (= k (key id))) acc)) (append (%assume Seq acc) (list (key id))) acc))
                                  '() ids)]
               (apply concat
                      (map (fn [k]
                             (let [members (filter (fn [id] (= (key id) k)) ids)]
                               (if (and (= (%assume Integer (%flow-count members)) 1) (= (first members) k))
                                   members
                                   (%sv-group members paths (+ depth 1)))))
                           firsts))))))

; ---- where everything goes

(def %sv-margin 28)

; The edges whose label sits between the layers they join need room: the gap before a layer is the wider of 72 and its
; longest label.
(defn %sv-label-width [view e] :returns Integer
  (let [label (%fr-edge-label view e)]
    (if (some? label) (+ 20 (max (%sv-width label 10) (if (some? (get (get (get view :occupancies) (%fr-edge-key (get e :from) (get e :port) (get e :to))) :cap)) 44 0))) 0)))

(defn %sv-layout [view] :returns Map
  (let [view (%assume %View view)
        nodes (get view :nodes)
        edges (get view :edges)
        ids (map (fn [n] (get n :id)) nodes)
        by-id (reduce (fn [m n] (assoc m (get n :id) n)) {} nodes)
        layers (%sv-layers ids edges)
        top (%assume Integer (apply max 0 (vals layers)))
        paths (%sv-paths (get view :items))
        depth (%assume Integer (apply max 0 (map %flow-count (vals paths))))
        swept (%sv-sweeps (%sv-index-by-layer ids layers) layers edges top)
        orders (reduce (fn [m l] (assoc m l (%sv-group (get swept l) paths 0))) {} (keys swept))
        sizes (reduce (fn [m n] (assoc m (get n :id) (%sv-size n))) {} nodes)
        column (fn [l] (%assume (Seq String) (get orders l)))
        widest (fn [l] (%assume Integer (apply max 0 (map (fn [id] (first (%assume (Seq Integer) (get sizes id)))) (column l)))))
        gap (fn [l] (if (= l 0) 0
                        (%assume Integer
                                 (max 72 (apply max 0 (map (fn [e] (%sv-label-width view e))
                                                           (filter (fn [e] (= (get layers (get (%assume %DrawnEdge e) :to)) l)) edges)))))))
        lefts (get (reduce (fn [acc l]
                             (let [acc (%assume {:x Integer :lefts Map} acc)
                                   x (+ (get acc :x) (%assume Integer (gap l)))]
                               (hash-map :x (+ x (%assume Integer (widest l))) :lefts (assoc (get acc :lefts) l x))))
                           (hash-map :x (+ %sv-margin (* 14 depth)) :lefts {}) (range 0 (+ top 1)))
                   :lefts)
        ygap (+ 34 (* 22 depth))
        heights (fn [l] (%assume Integer (+ (%assume Integer (apply + (map (fn [id] (second (%assume (Seq Integer) (get sizes id)))) (column l))))
                                            (* ygap (%assume Integer (max 0 (- (%assume Integer (%flow-count (column l))) 1)))))))
        tallest (%assume Integer (apply max 0 (map heights (range 0 (+ top 1)))))
        ytop (+ %sv-margin 20 (* 30 depth))
        place (fn [m l]
                (let [x0 (%assume Integer (get (%assume Map lefts) l))
                      w (%assume Integer (widest l))]
                  (get (reduce (fn [acc id]
                                 (let [size (%assume (Seq Integer) (get sizes id))
                                       acc (%assume {:y Integer :placed Map} acc)]
                                   (hash-map :y (+ (get acc :y) (%assume Integer (second size)) ygap)
                                             :placed (assoc (get acc :placed) id
                                                            (hash-map :entry (get by-id id) :w (first size) :h (second size)
                                                                      :x (+ x0 (quot (- w (%assume Integer (first size))) 2)) :y (get acc :y))))))
                               (hash-map :y (+ ytop (quot (- tallest (%assume Integer (heights l))) 2)) :placed m) (%assume Seq (column l)))
                       :placed)))
        placed (reduce place {} (range 0 (+ top 1)))]
    (hash-map :placed placed :layers layers :tallest tallest :ytop ytop :depth depth
              :right (+ (%assume Integer (get (%assume Map lefts) top)) (%assume Integer (widest top))))))

(defn %sv-box [p] :returns (Seq Integer)
  (let [p (%assume %Placed p)]
    (list (get p :x) (get p :y) (+ (get p :x) (get p :w)) (+ (get p :y) (get p :h)))))

(defn %sv-union [boxes] :returns (Seq Integer)
  (let [boxes (%assume (Seq (Seq Integer)) boxes)]
    (list (apply min (map first boxes)) (apply min (map second boxes))
          (apply max (map (fn [b] (nth 2 b)) boxes)) (apply max (map (fn [b] (nth 3 b)) boxes)))))

; The box of an item: of a node, and of a cluster around its items, with room for its title above.
(defn %sv-item-box [item placed] :returns (Seq Integer)
  (let [item (%assume (Seq Any) item)
        placed (%assume Map placed)]
    (if (equals (first item) :node)
        (%sv-box (get placed (get (%assume %Entry (second item)) :id)))
        (let [b (%sv-union (map (fn [i] (%sv-item-box i placed)) (%assume Seq (nth 2 item))))]
          (list (- (%assume Integer (first b)) 14) (- (%assume Integer (second b)) 28)
                (+ (%assume Integer (nth 2 b)) 14) (+ (%assume Integer (nth 3 b)) 14))))))

; The clusters, each before those inside it, as (entry box).
(defn %sv-clusters [items placed] :returns (or Seq nil)
  (%assume (or Seq nil) (apply concat
                               (map (fn [item]
                                      (if (equals (first (%assume (Seq Any) item)) :node)
                                          '()
                                          (cons (list (second (%assume (Seq Any) item)) (%sv-item-box item placed)) (%sv-clusters (nth 2 (%assume (Seq Any) item)) placed))))
                                    (%assume Seq items)))))

; ---- drawing

(defn %sv-node-colours [pal view entry] :returns Seq
  (let [view (%assume %View view)
        pal (%assume Map pal)]
    (if (get view :snapshot?)
        (%assume Seq (get pal (%fr-class (%fr-state view entry))))
        (list (get pal :node) (get pal :stroke)))))

(defn %sv-shape [pal shape x y w h fill stroke] :returns String
  (let [x (%assume Integer x)
        y (%assume Integer y)
        w (%assume Integer w)
        h (%assume Integer h)]
    (let [cx (+ x (quot w 2))
          cy (+ y (quot h 2))
          paint (str (%sv-a "fill" fill) (%sv-a "stroke" stroke) (%sv-a "stroke-width" 1.5))
          points (fn [ps] (join " " (map (fn [p] (let [p (%assume Seq p)] (str (first p) "," (second p)))) (%assume Seq ps))))]
      (cond (equals shape :diamond) (str "<polygon" (%sv-a "points" (points (list (list cx y) (list (+ x w) cy) (list cx (+ y h)) (list x cy)))) paint "/>")
            (equals shape :circle) (str "<circle" (%sv-a "cx" cx) (%sv-a "cy" cy) (%sv-a "r" (quot w 2)) paint "/>")
            (equals shape :hexagon) (let [i (quot w 5)]
                                      (str "<polygon" (%sv-a "points" (points (list (list (+ x i) y) (list (- (+ x w) i) y) (list (+ x w) cy)
                                                                                    (list (- (+ x w) i) (+ y h)) (list (+ x i) (+ y h)) (list x cy))))
                                           paint "/>"))
            :else (let [rx (if (equals shape :stadium) (quot h 2) 8)]
                    (str "<rect" (%sv-a "x" x) (%sv-a "y" y) (%sv-a "width" w) (%sv-a "height" h) (%sv-a "rx" rx) paint "/>"
                         (if (equals shape :double)
                             (str "<rect" (%sv-a "x" (+ x 4)) (%sv-a "y" (+ y 4)) (%sv-a "width" (- w 8)) (%sv-a "height" (- h 8))
                                  (%sv-a "rx" 4) (%sv-a "fill" "none") (%sv-a "stroke" stroke) (%sv-a "stroke-width" 1) "/>")
                             "")))))))

(defn %sv-node [pal view ids p] :returns String
  (let [view (%assume %View view)
        p (%assume %Placed p)]
    (let [entry (get p :entry)
          node (get entry :node)
          shape (%sv-kind node)
          colours (%sv-node-colours pal view entry)
          x (get p :x) y (get p :y) w (get p :w) h (get p :h)
          cx (+ x (quot w 2))
          cy (+ y (quot h 2))
          parallel (%sv-parallel node)
          badge (if (some? parallel) (str "x" parallel) nil)
          bw (if (some? badge) (+ 10 (%sv-width badge 10)) 0)]
      (join ""
            (list "<g" (%sv-a "id" (get ids (get entry :id)))
                  (%sv-a "class" (str "node " (%flow-kw-name (?? (get node :kind) :stage))
                                      (if (get view :snapshot?) (str " " (%fr-class (%fr-state view entry))) "")))
                  ">"
                  "<title>" (%sv-text (if (string? (get node :doc)) (str (get entry :id) ": " (get node :doc)) (get entry :id))) "</title>"
                  (%sv-shape pal shape x y w h (first colours) (second colours))
                  (%sv-label cx (- cy 1) "middle" 12 (get pal :text) (get entry :label))
                  (%sv-label cx (+ cy 13) "middle" 10 (get pal :muted) (%sv-detail node))
                  (if (some? badge)
                      (str "<rect" (%sv-a "x" (- (+ x w) bw -4)) (%sv-a "y" (- y 8)) (%sv-a "width" bw) (%sv-a "height" 15)
                           (%sv-a "rx" 7) (%sv-a "fill" (second colours)) "/>"
                           (%sv-label (+ (- (+ x w) bw -4) (quot bw 2)) (+ y 3) "middle" 10 (get pal :bg) badge))
                      "")
                  "</g>")))))

(defn %sv-cluster [pal ids c] :returns String
  (let [c (%assume (Seq Any) c)]
    (let [entry (%assume %Entry (first c))
          b (%assume (Seq Integer) (second c))
          bx (%assume Integer (first b))
          by (%assume Integer (second b))
          br (%assume Integer (nth 2 b))
          bb (%assume Integer (nth 3 b))]
      (str "<g" (%sv-a "id" (get ids (get entry :id))) (%sv-a "class" "cluster") ">"
           "<rect" (%sv-a "x" bx) (%sv-a "y" by) (%sv-a "width" (- br bx)) (%sv-a "height" (- bb by))
           (%sv-a "rx" 10) (%sv-a "fill" (get pal :cluster)) (%sv-a "stroke" (get pal :cluster-stroke)) (%sv-a "stroke-width" 1) "/>"
           (%sv-label (+ bx 10) (+ by 15) "start" 11 (get pal :muted) (get entry :label))
           "</g>"))))

(defn %sv-edge-bar [pal view e mx my] :returns String
  (let [view (%assume %View view)
        e (%assume %DrawnEdge e)
        mx (%assume Integer mx)
        my (%assume Integer my)
        pal (%assume Map pal)]
    (let [found (get (get view :occupancies) (%fr-edge-key (get e :from) (get e :port) (get e :to)))]
      (if (and (some? found) (some? (get found :depth)) (some? (get found :cap)) (> (%assume Integer (get found :cap)) 0))
          (let [depth (%assume Integer (get (%assume Map found) :depth))
                cap (%assume Integer (get (%assume Map found) :cap))
                full (>= depth cap)
                filled (%assume Integer (quot (* 40 (%assume Integer (min depth cap))) cap))]
            (str "<rect" (%sv-a "x" (- mx 20)) (%sv-a "y" (+ my 4)) (%sv-a "width" 40) (%sv-a "height" 5) (%sv-a "rx" 2)
                 (%sv-a "fill" (get pal :bg)) (%sv-a "stroke" (get pal :muted)) (%sv-a "stroke-width" 0.75) "/>"
                 (if (> filled 0)
                     (str "<rect" (%sv-a "x" (- mx 20)) (%sv-a "y" (+ my 4)) (%sv-a "width" filled) (%sv-a "height" 5) (%sv-a "rx" 2)
                          (%sv-a "fill" (second (%assume Seq (get pal (if full "blocked" "running"))))) "/>")
                     "")))
          ""))))

(defn %sv-edge [pal view layout dip n e] :returns Map
  (let [view (%assume %View view)
        layout (%assume %Layout layout)
        e (%assume %DrawnEdge e)
        dip (%assume Integer dip)
        pal (%assume Map pal)]
    (let [placed (get layout :placed)
          a (%assume %Placed (get placed (get e :from)))
          b (%assume %Placed (get placed (get e :to)))
          x1 (+ (get a :x) (get a :w))
          y1 (+ (get a :y) (quot (get a :h) 2))
          x2 (get b :x)
          y2 (+ (get b :y) (quot (get b :h) 2))
          back (<= x2 (+ x1 8))
          dx (%assume Integer (max 24 (quot (- x2 x1) 2)))
          label (%fr-edge-label view e)
          long? (> (- (%assume Integer (get (get layout :layers) (get e :to))) (%assume Integer (get (get layout :layers) (get e :from)))) 1)
          mx (cond back (quot (+ x1 x2) 2)
                   long? (- x2 20 (quot (%assume Integer (max 40 (+ 8 (%sv-width (?? label "") 10)))) 2))
                   :else (quot (+ x1 x2) 2))
          my (cond back dip long? y2 :else (quot (+ y1 y2) 2))
          d (if back
                (str "M " x1 " " y1 " C " (+ x1 50) " " y1 " " (+ mx 50) " " my " " mx " " my
                     " C " (- mx 50) " " my " " (- x2 50) " " y2 " " (- x2 9) " " y2)
                (str "M " x1 " " y1 " C " (+ x1 dx) " " y1 " " (- x2 dx) " " y2 " " (- x2 9) " " y2))]
      (hash-map
       :line (str "<path" (%sv-a "id" (str "e" n)) (%sv-a "class" "edge") (%sv-a "d" d) (%sv-a "fill" "none")
                  (%sv-a "stroke" (get pal :edge)) (%sv-a "stroke-width" 1.5) "/>")
       :tip (str "<polygon" (%sv-a "points" (str x2 "," y2 " " (- x2 10) "," (- y2 4) " " (- x2 10) "," (+ y2 4)))
                 (%sv-a "fill" (get pal :edge)) "/>")
       :label (if (some? label)
                  (let [w (+ 8 (%sv-width label 10))]
                    (str "<rect" (%sv-a "x" (- mx (quot w 2))) (%sv-a "y" (- my 17)) (%sv-a "width" w) (%sv-a "height" 14)
                         (%sv-a "rx" 3) (%sv-a "fill" (get pal :bg)) "/>"
                         (%sv-label mx (- my 6) "middle" 10 (get pal :muted) label)))
                  "")
       :bar (%sv-edge-bar pal view e mx my)))))

; ---- the key to the colours of a snapshot, in a row under the picture

(def %sv-key-height 30)

; The width of the swatch and words of a state.
(defn %sv-key-width [state] :returns Integer
  (let [state (%assume (Seq String) state)]
    (+ 16 6 (%sv-width (first state) 11) 22)))

(defn %sv-key-total [] :returns Integer (apply + (map %sv-key-width %fr-states-key)))

; The swatches and words of the key, from x, with the row's top at y.
(defn %sv-key [pal x y] :returns (or Seq nil)
  (let [x (%assume Integer x)
        y (%assume Integer y)
        pal (%assume Map pal)]
    (first
     (reduce (fn [acc state]
               (let [acc (%assume (Seq Any) acc)
                     state (%assume (Seq String) state)
                     at (%assume Integer (second acc))
                     colours (%assume Seq (get pal (first state)))]
                 (list (append (%assume Seq (first acc))
                               (list (str "<g" (%sv-a "class" "key") ">"
                                          "<title>" (%sv-text (str (first state) ": " (second state))) "</title>"
                                          "<rect" (%sv-a "x" at) (%sv-a "y" y) (%sv-a "width" 16) (%sv-a "height" 16) (%sv-a "rx" 3)
                                          (%sv-a "fill" (first colours)) (%sv-a "stroke" (second colours)) (%sv-a "stroke-width" 1.5) "/>"
                                          (%sv-label (+ at 22) (+ y 8) "start" 11 (get pal :text) (first state))
                                          "</g>")))
                       (+ at (%sv-key-width state)))))
             (list '() x) %fr-states-key))))

(defn flow/->svg
  "The SVG picture of a flow graph, or of a snapshot of one, as text: a standalone document with a viewBox, laid out left to right in layers, a node in the shape of its kind, an edge as a curve with an arrowhead and its port and buffer, and for a snapshot each node in the colours of its state and each bounded edge with a bar of how full it is. The same data gives the same text. A snapshot has a key under it that says what the colours are."
  [x
   &key (theme :light "the colours" :type (one-of :light :dark nil))
   (key true "false leaves out the key to the colours of a snapshot")] :returns String
  (let [view (%assume %View (%fr-view x))
        pal (%sv-palette theme)
        ids (%fr-mermaid-ids view)
        layout (%assume %Layout (%sv-layout view))
        placed (get layout :placed)
        clusters (%sv-clusters (get view :items) placed)
        nodes (get view :nodes)
        bottom (+ (get layout :ytop) (get layout :tallest))
        back? (%sv-back? view layout)
        dip (+ bottom 36)
        edges (map (fn [i] (%sv-edge pal view layout dip i (nth i (get view :edges)))) (range 0 (%assume Integer (%flow-count (get view :edges)))))
        cluster-bottom (%assume Integer (apply max bottom (map (fn [c] (nth 3 (%assume (Seq Any) (second (%assume (Seq Any) c))))) clusters)))
        cluster-right (%assume Integer (apply max (get layout :right) (map (fn [c] (nth 2 (%assume (Seq Any) (second (%assume (Seq Any) c))))) clusters)))
        key? (and (get view :snapshot?) (%fr-key? key))
        drawn (max cluster-bottom (if back? (+ dip 14) 0))
        width (max (+ cluster-right %sv-margin) (if key? (+ (%sv-key-total) (* 2 %sv-margin)) 0))
        height (+ drawn (if key? (+ 14 %sv-key-height) 0) %sv-margin)]
    (if (empty? nodes)
        (str "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\" width=\"8\" height=\"8\"/>")
        (join "\n"
              (concat (list (str "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " width " " height "\" width=\"" width
                                 "\" height=\"" height "\" role=\"img\">")
                            (str "<title>" (%sv-text (get (get view :graph) :name)) "</title>")
                            (str "<rect" (%sv-a "width" width) (%sv-a "height" height) (%sv-a "fill" (get pal :bg)) "/>"))
                      (map (fn [c] (%sv-cluster pal ids c)) clusters)
                      (map (fn [e] (get (%assume Map e) :line)) edges)
                      (map (fn [n] (%sv-node pal view ids (get placed (get (%assume %Entry n) :id)))) nodes)
                      (map (fn [e] (get (%assume Map e) :tip)) edges)
                      (map (fn [e] (get (%assume Map e) :bar)) edges)
                      (map (fn [e] (get (%assume Map e) :label)) edges)
                      (if key? (%sv-key pal %sv-margin (+ drawn 14)) '())
                      (list "</svg>"))))))

(defn %sv-back? [view layout] :returns Boolean
  (let [view (%assume %View view)
        layout (%assume %Layout layout)]
    (let [placed (get layout :placed)]
      (not (empty? (filter (fn [e] (let [a (%assume %Placed (get placed (get (%assume %DrawnEdge e) :from)))
                                         b (%assume %Placed (get placed (get (%assume %DrawnEdge e) :to)))]
                                     (<= (get b :x) (+ (get a :x) (get a :w) 8))))
                           (get view :edges)))))))

; ---- showing a flow

(defn %sv-bundle [x] :returns Map
  (let [x (%assume (or {:graph Map} {:status Any}) x)]
    {"text/plain" (flow/->ascii x) "text/vnd.mermaid" (flow/->mermaid x) "image/svg+xml" (flow/->svg x)}))

(register-display! (fn [x] (or (%fr-graph? x) (%fr-snapshot? x))) %sv-bundle)

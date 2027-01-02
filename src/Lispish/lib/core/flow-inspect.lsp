(needs flow flow-run flow-render flow-svg display collections sequences strings async channels ordering)

; The live state of a running flow: a snapshot of it (flow/inspect), why it is stuck (flow/why-stuck), a stream of snapshots
; (flow/subscribe) and a display that is kept up to date (watch). A snapshot is plain, immutable data that the renderers draw.
; See the page on flow snapshots (site/flow-snapshots.md) for its shape.

; ---- the clock and the timer, which tests replace

; Gives the time now, in milliseconds since the Unix epoch. A test sets it to make rates exact.
(def flow/%clock (atom (fn [] (.ToUnixTimeMilliseconds System.DateTimeOffset:UtcNow))))

; Gives a channel that closes after the given milliseconds, which is what a subscription waits for between snapshots. A
; test sets it to a channel it puts to.
(def flow/%timer (atom (fn [(ms :type Number)] (timeout ms))))

(def %fi-window 5000)
(def %fi-max-samples 64)
(def (%fi-terminal :type (Seq Keyword)) '(:completed :stopped :failed))

(defn %fi-in? [x (xs :type (or Seq nil))] :returns Boolean (any? (fn [y] (equals x y)) xs))

; ---- rates: the running flow keeps a short list of timestamped totals, one entry added by each inspect

(defn %fi-sample [at (nodes :type Map)] :returns Map
  (hash-map :at at
            :totals (reduce (fn [(m :type Map) id]
                              (let [node (expect Map (get nodes id))]
                                (assoc m id (vector (get node :in) (get node :out)))))
                            {} (keys nodes))))

; The samples with this one added: those not older than the window, the latest sample at or before its start (the base
; that a rate is measured from), and no more than a fixed number.
(defn %fi-push [(samples :type (Seq Map)) (s :type Map)] :returns (Seq Map)
  (if (and (not (empty? samples)) (< (%fi-at s) (%fi-at (last samples))))
      samples
      (%fi-add samples s)))

(defn %fi-at [(sample :type (or Map nil))] :returns Number (%assume Number (get sample :at)))

(defn %fi-add [(samples :type (Seq Map)) (s :type Map)] :returns (Seq Map)
  (let [at (%fi-at s)
        all (append (filter (fn [(x :type Map)] (< (%fi-at x) at)) samples) (list s))
        cutoff (- at %fi-window)
        base (last (filter (fn [(x :type Map)] (<= (%fi-at x) cutoff)) all))
        base-at (if (some? base) (%fi-at base))
        kept (if (some? base) (filter (fn [(x :type Map)] (>= (%fi-at x) base-at)) all) all)
        n (count kept)]
    (if (> n %fi-max-samples) (drop (- n %fi-max-samples) kept) kept)))

(defn %fi-per-second [(now :type Number) (before :type Number) (dt :type Number)] :returns Number (if (pos? dt) (/ (* 1000.0 (- now before)) dt) 0.0))

(defn %fi-rate [(samples :type (Seq Map)) id] :returns Map
  (let [base (expect Map (first samples)) now (expect Map (last samples))
        dt (- (%fi-at now) (%fi-at base))
        b (expect (Seq Number) (?? (get (expect Map (get base :totals)) id) [0 0]))
        n (expect (Seq Number) (get (expect Map (get now :totals)) id))]
    (hash-map :in (%fi-per-second (expect Number (nth 0 n)) (expect Number (nth 0 b)) dt) :out (%fi-per-second (expect Number (nth 1 n)) (expect Number (nth 1 b)) dt))))

; ---- the snapshot

(defn %fi-running? [x] :returns Boolean (and (hash-map? x) (equals (get x :kind) :running-flow)))

(defn %fi-inspect [(fl :type Map)] :returns Map
  (let [at ((deref flow/%clock))
        status (flow/status fl)
        raw (expect Map (flow/%node-stats fl))
        edges (flow/%edge-stats fl)
        samples (expect (Seq Map) (swap! (expect Atom (get fl :samples))
                                         (fn [(s :type (Seq Map))] (%fi-push s (%fi-sample at raw)))))
        nodes (reduce (fn [(m :type Map) id] (assoc m id (assoc (expect Map (get raw id)) :rate (%fi-rate samples id)))) {} (keys raw))
        snapshot (hash-map :name (get fl :name) :id (get fl :id) :status status :at at
                           :graph (get fl :graph) :order (get (expect Map (get fl :flat)) :order) :nodes nodes :edges edges)]
    (assoc snapshot :diagnosis (%fi-diagnosis snapshot))))

(defn %fi-idle-node [(node :type Map)] :returns Map
  (hash-map :kind (get node :kind) :op (get node :op) :state :idle :workers [0 0] :in 0 :out 0 :dropped 0 :errors 0 :last-error nil
            :rate {:in 0.0 :out 0.0}))

(defn %fi-created [(graph :type Map)] :returns Map
  (let [flat (expect Map (flow/inline graph)) ids (expect Seq (get flat :order))]
    (hash-map :name (get graph :name) :id nil :status :created :at ((deref flow/%clock)) :graph graph :order ids
              :nodes (reduce (fn [(m :type Map) id] (assoc m id (%fi-idle-node (expect Map (get (expect Map (get flat :nodes)) id))))) {} ids)
              :edges [] :diagnosis nil)))

(defn flow/inspect
  "(flow/inspect running) gives a snapshot of a running flow: a map with :name, :id, :status, :at (milliseconds since the Unix epoch), :graph, :order (the ids of the nodes that run), :nodes (a map from id to the counters of the node, with :rate {:in :out} in items per second over the last 5 seconds), :edges (a vector, with the depth, capacity and pending operations of each) and :diagnosis ({:bottleneck :reason} or nil). A graph that is not running gives the same shape with status :created. The renderers draw a snapshot."
  [x] :returns Map
  (cond (%fi-running? x) (%fi-inspect (expect Map x))
        (%fr-graph? x) (%fi-created (expect Map x))
        :else (raise-error (str "flow/inspect: expected a running flow or a flow graph, got " (pr-str x)))))

; ---- why a flow is stuck

(defn %fi-nodes [(snapshot :type Map)] :returns Map (%assume Map (get snapshot :nodes)))
(defn %fi-edges [(snapshot :type Map)] :returns (Seq Map) (%assume (Seq Map) (?? (get snapshot :edges) [])))
(defn %fi-node [(snapshot :type Map) id] :returns (or Map nil) (%assume (or Map nil) (get (%fi-nodes snapshot) id)))
(defn %fi-state [(snapshot :type Map) id] :returns Any (get (%fi-node snapshot id) :state))

(defn %fi-order [(snapshot :type Map)] :returns Seq
  (%assume Seq (?? (get snapshot :order) (sort (fn [a b] (< (str a) (str b))) (keys (%fi-nodes snapshot))))))

(defn %fi-verdict [reason bottleneck (chain :type (or Seq nil)) explanation] :returns Map
  (hash-map :stuck? true :bottleneck bottleneck :reason reason :chain (if (some? chain) (apply vector chain) nil) :explanation explanation))

(def %fi-fine (hash-map :stuck? false :bottleneck nil :reason nil :chain nil :explanation nil))

(defn %fi-error [(snapshot :type Map) id] :returns (or Map nil) (%assume (or Map nil) (get (%fi-node snapshot id) :last-error)))

(defn %fi-failed [(snapshot :type Map) (order :type Seq)] :returns (or Map nil)
  (let [failed (filter (fn [id] (equals (%fi-state snapshot id) :failed)) order)
        at (fn [id] (expect Number (?? (get (%fi-error snapshot id) :at) 0)))
        first-failed (if (empty? failed) nil (reduce (fn [a b] (if (< (at b) (at a)) b a)) (first failed) (rest failed)))
        message (if (some? first-failed) (get (%fi-error snapshot first-failed) :message) nil)]
    (when (some? first-failed)
      (%fi-verdict :failed first-failed (list first-failed) (str first-failed " failed" (if (some? message) (str ": " message) ""))))))

(defn %fi-consumers [(snapshot :type Map) id] :returns Seq
  (reduce (fn [(cs :type Seq) (e :type Map)]
            (if (and (equals (get e :from) id) (%fi-putting? e) (not (%fi-in? (get e :to) cs)))
                (append cs (list (get e :to)))
                cs))
          '() (%fi-edges snapshot)))

; The longest chain of blocked-on-put nodes that starts at id, ending at the first node that is not blocked putting.
(defn %fi-chain [(snapshot :type Map) id (seen :type Seq)] :returns Seq
  (let [seen2 (cons id seen)
        cs (filter (fn [c] (not (%fi-in? c seen2))) (%fi-consumers snapshot id))]
    (if (empty? cs)
        (list id)
        (let [tails (map (fn [c] (if (equals (%fi-state snapshot c) :blocked-on-put) (%fi-chain snapshot c seen2) (list c))) cs)]
          (cons id (%fi-longest tails))))))

(defn %fi-putting? [(edge :type Map)] :returns Boolean (> (expect Number (get edge :pending-puts)) 0))

(defn %fi-longest [(chains :type (Seq Seq))] :returns Seq
  (reduce (fn [(best :type Seq) (c :type Seq)] (if (> (count c) (count best)) c best)) '() chains))

(defn %fi-edge-text [(snapshot :type Map) from to] :returns String
  (let [e (first (filter (fn [(e :type Map)] (and (equals (get e :from) from) (equals (get e :to) to) (%fi-putting? e))) (%fi-edges snapshot)))]
    (if (some? e) (str " (" (get e :depth) "/" (?? (get e :cap) "unbounded") ")") "")))

(defn %fi-workers-text [(node :type (or Map nil))] :returns String
  (let [w (expect (or Seq nil) (get node :workers))]
    (if (some? w) (str (nth 0 w) " of " (nth 1 w) " workers busy") "no workers")))

; an each stage has the kind :stage, so it is told by its op
(defn %fi-sink? [(node :type (or Map nil))] :returns Boolean (or (equals (get node :kind) :sink) (equals (get node :op) :each)))

(defn %fi-reason [(node :type (or Map nil))] :returns Keyword
  (cond (and (%fi-sink? node) (equals (get node :state) :running)) :blocked-sink
        (equals (get node :state) :running) :slow-consumer
        (and (equals (get node :kind) :merge) (equals (get node :state) :blocked-on-take)) :unbalanced-input
        :else :slow-consumer))

(defn %fi-blocked [(snapshot :type Map) (order :type Seq)] :returns (or Map nil)
  (let [blocked (filter (fn [id] (equals (%fi-state snapshot id) :blocked-on-put)) order)
        chains (map (fn [id] (%fi-chain snapshot id '())) blocked)]
    (when (not (empty? chains))
      (let [chain (%fi-longest chains)
            end (last chain)
            node (%fi-node snapshot end)
            reason (%fi-reason node)
            hops (map (fn [i] (str (nth i chain) " is blocked putting to " (nth (inc i) chain)
                                   (%fi-edge-text snapshot (nth i chain) (nth (inc i) chain))))
                      (range 0 (dec (count chain))))
            tail (cond (equals reason :blocked-sink) (str end " is " (if (equals (get node :kind) :sink) "a :sink" "an :each stage") " that is still working on an item: " (%fi-workers-text node))
                       (equals reason :unbalanced-input) (str end " is a merge that is waiting for items on another input")
                       :else (str end " is the slowest: " (%fi-workers-text node)))]
        (%fi-verdict reason end chain (join ", " (append hops (list tail))))))))

(defn %fi-starved [(snapshot :type Map) (order :type Seq)] :returns (or Map nil)
  (let [starved (filter (fn [id] (and (equals (get (%fi-node snapshot id) :kind) :source) (equals (%fi-state snapshot id) :blocked-on-take))) order)
        states (map (fn [id] (%fi-state snapshot id)) order)]
    (when (and (not (empty? starved)) (not (%fi-in? :running states)) (not (%fi-in? :blocked-on-put states)))
      (%fi-verdict :starved (first starved) (list (first starved))
                   (str (first starved) " is waiting for items and none are arriving, so the flow downstream is idle")))))

(defn %fi-why [(snapshot :type Map)] :returns Map
  (let [order (%fi-order snapshot) status (get snapshot :status) failed (if (%fi-in? status '(:completed :stopped :created)) nil (%fi-failed snapshot order))]
    (cond (some? failed) failed
          (equals status :failed) (%fi-verdict :failed nil nil "the flow failed")
          (equals status :paused) (%fi-verdict :paused nil nil "the flow is paused: no worker starts a new item until it is resumed")
          (not (%fi-in? status '(:running :draining))) %fi-fine
          :else (?? (%fi-blocked snapshot order) (%fi-starved snapshot order) %fi-fine))))

(defn %fi-diagnosis [(snapshot :type Map)] :returns (or Map nil)
  (let [w (%fi-why snapshot)]
    (when (get w :stuck?) (hash-map :bottleneck (get w :bottleneck) :reason (get w :reason)))))

(defn flow/why-stuck
  "(flow/why-stuck running) takes a running flow or a snapshot of one and says whether it is stuck, in a map with :stuck?, :bottleneck (the id of the node that holds the flow up, or nil), :reason (:failed, :paused, :blocked-sink, :slow-consumer, :unbalanced-input or :starved), :chain (a vector of the ids from the first node that is blocked putting to the bottleneck) and :explanation, a sentence. It judges one snapshot, not the time it has been like that."
  [x] :returns Map
  (cond (%fi-running? x) (%fi-why (%fi-inspect (expect Map x)))
        (and (hash-map? x) (has? x :status) (has? x :nodes)) (%fi-why (expect Map x))
        :else (raise-error (str "flow/why-stuck: expected a running flow or a snapshot, got " (pr-str x)))))

; ---- subscribing

(defn flow/subscribe
  "(flow/subscribe running f [:every ms]) calls f with a snapshot of the running flow now and then again and again, and once more with the last when the flow has ended, which is the end of the calls. It gives a function of no arguments that unsubscribes. It may be called from any thread, and f is called from a process of its own, one call at a time. Nothing is kept for a flow that has no subscriber."
  [fl f
   &key (every 500 "the milliseconds between snapshots")] :returns Function
  (unless (%fi-running? fl) (raise-error (str "flow/subscribe: expected a running flow, got " (pr-str fl))))
  (check-arg every (or (nil? every) (and (integer? every) (pos? every))) "a number of milliseconds above zero"
             :hint "Give the time between snapshots, such as :every 500.")
  (let [ms (?? every 500)
        running (expect Map fl)
        stopped (atom false)
        stop (promise-chan)
        ended (promise-chan)]
    (go (await (flow/wait running)) (close! ended))
    (go (let [live (atom true)]
          (while (deref live)
                 (let [snapshot (flow/inspect running)]
                   (unless (deref stopped) (f snapshot))
                   (if (or (deref stopped) (%fi-in? (get snapshot :status) %fi-terminal))
                       (reset! live false)
                       (await (alts (list ((deref flow/%timer) ms) stop ended))))))))
    (fn [] (reset! stopped true) (close! stop) nil)))

; ---- watching

(defn watch
  "(watch running [:every ms]) shows a running flow and keeps its display up to date, and once more when it ends: each is shown with display! under the same id, so that a host replaces the one before. It gives a handle, a map with :kind :flow-watch, :id and :stop, for stop-watch. It does not keep the flow alive."
  [fl
   &key (every 500 "the milliseconds between snapshots")] :returns Map
  (check-arg every (or (nil? every) (and (integer? every) (pos? every))) "a number of milliseconds above zero"
             :hint "Give the time between snapshots, such as :every 500.")
  (let [ms (?? every 500)
        id (str "flow-" (get (expect Map (%frun-flow "watch" fl)) :id))]
    (hash-map :kind :flow-watch :id id
              :stop (flow/subscribe fl (fn [snapshot] (display! (update-display id snapshot))) :every ms))))

(defn stop-watch
  "Stops the watch that gave the handle, so that it shows no more."
  [handle] :returns Any
  (unless (and (hash-map? handle) (equals (get handle :kind) :flow-watch)) (raise-error (str "stop-watch: expected the handle that watch gave, got " (pr-str handle))))
  ((expect Function (get (expect Map handle) :stop))))

; A running flow shows as its snapshot at the time it is shown.
(defn %fi-bundle [(fl :type Map)] :returns Any (%sv-bundle (%fi-inspect fl)))

(register-display! %fi-running? %fi-bundle)

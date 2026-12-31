(needs flow flow-run flow-render flow-svg display collections sequences strings async channels ordering)

; The live state of a running flow: a snapshot of it (flow/inspect), why it is stuck (flow/why-stuck), a stream of snapshots
; (flow/subscribe) and a display that is kept up to date (watch). A snapshot is plain, immutable data that the renderers draw.
; See the page on flow snapshots (site/flow-snapshots.md) for its shape.

; ---- the clock and the timer, which tests replace

; Gives the time now, in milliseconds since the Unix epoch. A test sets it to make rates exact.
(def flow/%clock (atom (fn [] (.ToUnixTimeMilliseconds System.DateTimeOffset:UtcNow))))

; Gives a channel that closes after the given milliseconds, which is what a subscription waits for between snapshots. A
; test sets it to a channel it puts to.
(def flow/%timer (atom (fn [ms] (timeout ms))))

(def %fi-window 5000)
(def %fi-max-samples 64)
(def %fi-terminal '(:completed :stopped :failed))

(defn %fi-in? [x xs] (any? (fn [y] (equals x y)) xs))

; ---- rates: the running flow keeps a short list of timestamped totals, one entry added by each inspect

(defn %fi-sample [at nodes]
  (hash-map :at at
            :totals (reduce (fn [m id] (assoc m id (vector (get (get nodes id) :in) (get (get nodes id) :out)))) {} (keys nodes))))

; The samples with this one added: those not older than the window, the latest sample at or before its start (the base
; that a rate is measured from), and no more than a fixed number.
(defn %fi-push [samples s]
  (if (and (not (empty? samples)) (< (get s :at) (get (last samples) :at)))
      samples
      (%fi-add samples s)))

(defn %fi-add [samples s]
  (let [at (get s :at)
        all (append (filter (fn [x] (< (get x :at) at)) samples) (list s))
        cutoff (- at %fi-window)
        base (last (filter (fn [x] (<= (get x :at) cutoff)) all))
        kept (if (some? base) (filter (fn [x] (>= (get x :at) (get base :at))) all) all)
        n (count kept)]
    (if (> n %fi-max-samples) (drop (- n %fi-max-samples) kept) kept)))

(defn %fi-per-second [now before dt] (if (pos? dt) (/ (* 1000.0 (- now before)) dt) 0.0))

(defn %fi-rate [samples id]
  (let [base (first samples) now (last samples)
        dt (- (get now :at) (get base :at))
        b (?? (get (get base :totals) id) [0 0])
        n (get (get now :totals) id)]
    (hash-map :in (%fi-per-second (nth 0 n) (nth 0 b) dt) :out (%fi-per-second (nth 1 n) (nth 1 b) dt))))

; ---- the snapshot

(defn %fi-running? [x] (and (hash-map? x) (equals (get x :kind) :running-flow)))

(defn %fi-inspect [fl]
  (let [at ((deref flow/%clock))
        status (flow/status fl)
        raw (flow/%node-stats fl)
        edges (flow/%edge-stats fl)
        samples (swap! (get fl :samples) (fn [s] (%fi-push s (%fi-sample at raw))))
        nodes (reduce (fn [m id] (assoc m id (assoc (get raw id) :rate (%fi-rate samples id)))) {} (keys raw))
        snapshot (hash-map :name (get fl :name) :id (get fl :id) :status status :at at
                           :graph (get fl :graph) :order (get (get fl :flat) :order) :nodes nodes :edges edges)]
    (assoc snapshot :diagnosis (%fi-diagnosis snapshot))))

(defn %fi-idle-node [node]
  (hash-map :kind (get node :kind) :op (get node :op) :state :idle :workers [0 0] :in 0 :out 0 :dropped 0 :errors 0 :last-error nil
            :rate {:in 0.0 :out 0.0}))

(defn %fi-created [graph]
  (let [flat (flow/inline graph) ids (get flat :order)]
    (hash-map :name (get graph :name) :id nil :status :created :at ((deref flow/%clock)) :graph graph :order ids
              :nodes (reduce (fn [m id] (assoc m id (%fi-idle-node (get (get flat :nodes) id)))) {} ids)
              :edges [] :diagnosis nil)))

(defn flow/inspect
  "(flow/inspect running) gives a snapshot of a running flow: a map with :name, :id, :status, :at (milliseconds since the Unix epoch), :graph, :order (the ids of the nodes that run), :nodes (a map from id to the counters of the node, with :rate {:in :out} in items per second over the last 5 seconds), :edges (a vector, with the depth, capacity and pending operations of each) and :diagnosis ({:bottleneck :reason} or nil). A graph that is not running gives the same shape with status :created. The renderers draw a snapshot."
  [x]
  (cond (%fi-running? x) (%fi-inspect x)
        (%fr-graph? x) (%fi-created x)
        :else (raise-error (str "flow/inspect: expected a running flow or a flow graph, got " (pr-str x)))))

; ---- why a flow is stuck

(defn %fi-node [snapshot id] (get (get snapshot :nodes) id))
(defn %fi-state [snapshot id] (get (%fi-node snapshot id) :state))

(defn %fi-order [snapshot]
  (?? (get snapshot :order) (sort (fn [a b] (< (str a) (str b))) (keys (get snapshot :nodes)))))

(defn %fi-verdict [reason bottleneck chain explanation]
  (hash-map :stuck? true :bottleneck bottleneck :reason reason :chain (if (some? chain) (apply vector chain) nil) :explanation explanation))

(def %fi-fine (hash-map :stuck? false :bottleneck nil :reason nil :chain nil :explanation nil))

(defn %fi-failed [snapshot order]
  (let [failed (filter (fn [id] (equals (%fi-state snapshot id) :failed)) order)
        at (fn [id] (?? (get (get (%fi-node snapshot id) :last-error) :at) 0))
        first-failed (if (empty? failed) nil (reduce (fn [a b] (if (< (at b) (at a)) b a)) (first failed) (rest failed)))
        message (if (some? first-failed) (get (get (%fi-node snapshot first-failed) :last-error) :message) nil)]
    (when (some? first-failed)
      (%fi-verdict :failed first-failed (list first-failed) (str first-failed " failed" (if (some? message) (str ": " message) ""))))))

(defn %fi-consumers [snapshot id]
  (reduce (fn [cs e]
            (if (and (equals (get e :from) id) (> (get e :pending-puts) 0) (not (%fi-in? (get e :to) cs)))
                (append cs (list (get e :to)))
                cs))
          '() (get snapshot :edges)))

; The longest chain of blocked-on-put nodes that starts at id, ending at the first node that is not blocked putting.
(defn %fi-chain [snapshot id seen]
  (let [seen2 (cons id seen)
        cs (filter (fn [c] (not (%fi-in? c seen2))) (%fi-consumers snapshot id))]
    (if (empty? cs)
        (list id)
        (let [tails (map (fn [c] (if (equals (%fi-state snapshot c) :blocked-on-put) (%fi-chain snapshot c seen2) (list c))) cs)]
          (cons id (reduce (fn [best t] (if (> (count t) (count best)) t best)) (first tails) (rest tails)))))))

(defn %fi-edge-text [snapshot from to]
  (let [e (first (filter (fn [e] (and (equals (get e :from) from) (equals (get e :to) to) (> (get e :pending-puts) 0))) (get snapshot :edges)))]
    (if (some? e) (str " (" (get e :depth) "/" (?? (get e :cap) "unbounded") ")") "")))

(defn %fi-workers-text [node]
  (let [w (get node :workers)]
    (if (some? w) (str (nth 0 w) " of " (nth 1 w) " workers busy") "no workers")))

; an each stage has the kind :stage, so it is told by its op
(defn %fi-sink? [node] (or (equals (get node :kind) :sink) (equals (get node :op) :each)))

(defn %fi-reason [node]
  (cond (and (%fi-sink? node) (equals (get node :state) :running)) :blocked-sink
        (equals (get node :state) :running) :slow-consumer
        (and (equals (get node :kind) :merge) (equals (get node :state) :blocked-on-take)) :unbalanced-input
        :else :slow-consumer))

(defn %fi-blocked [snapshot order]
  (let [blocked (filter (fn [id] (equals (%fi-state snapshot id) :blocked-on-put)) order)
        chains (map (fn [id] (%fi-chain snapshot id '())) blocked)]
    (when (not (empty? chains))
      (let [chain (reduce (fn [best c] (if (> (count c) (count best)) c best)) (first chains) (rest chains))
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

(defn %fi-starved [snapshot order]
  (let [starved (filter (fn [id] (and (equals (get (%fi-node snapshot id) :kind) :source) (equals (%fi-state snapshot id) :blocked-on-take))) order)
        states (map (fn [id] (%fi-state snapshot id)) order)]
    (when (and (not (empty? starved)) (not (%fi-in? :running states)) (not (%fi-in? :blocked-on-put states)))
      (%fi-verdict :starved (first starved) (list (first starved))
                   (str (first starved) " is waiting for items and none are arriving, so the flow downstream is idle")))))

(defn %fi-why [snapshot]
  (let [order (%fi-order snapshot) status (get snapshot :status) failed (if (%fi-in? status '(:completed :stopped :created)) nil (%fi-failed snapshot order))]
    (cond (some? failed) failed
          (equals status :failed) (%fi-verdict :failed nil nil "the flow failed")
          (equals status :paused) (%fi-verdict :paused nil nil "the flow is paused: no worker starts a new item until it is resumed")
          (not (%fi-in? status '(:running :draining))) %fi-fine
          :else (?? (%fi-blocked snapshot order) (%fi-starved snapshot order) %fi-fine))))

(defn %fi-diagnosis [snapshot]
  (let [w (%fi-why snapshot)]
    (when (get w :stuck?) (hash-map :bottleneck (get w :bottleneck) :reason (get w :reason)))))

(defn flow/why-stuck
  "(flow/why-stuck running) takes a running flow or a snapshot of one and says whether it is stuck, in a map with :stuck?, :bottleneck (the id of the node that holds the flow up, or nil), :reason (:failed, :paused, :blocked-sink, :slow-consumer, :unbalanced-input or :starved), :chain (a vector of the ids from the first node that is blocked putting to the bottleneck) and :explanation, a sentence. It judges one snapshot, not the time it has been like that."
  [x]
  (cond (%fi-running? x) (%fi-why (%fi-inspect x))
        (and (hash-map? x) (has? x :status) (has? x :nodes)) (%fi-why x)
        :else (raise-error (str "flow/why-stuck: expected a running flow or a snapshot, got " (pr-str x)))))

; ---- subscribing

(defn flow/subscribe
  "(flow/subscribe running f [:every ms]) calls f with a snapshot of the running flow now and then again and again, and once more with the last when the flow has ended, which is the end of the calls. It gives a function of no arguments that unsubscribes. It may be called from any thread, and f is called from a process of its own, one call at a time. Nothing is kept for a flow that has no subscriber."
  [fl f
   &key (every 500 "the milliseconds between snapshots")]
  (unless (%fi-running? fl) (raise-error (str "flow/subscribe: expected a running flow, got " (pr-str fl))))
  (check-arg every (or (nil? every) (and (integer? every) (pos? every))) "a number of milliseconds above zero"
             :hint "Give the time between snapshots, such as :every 500.")
  (let [ms (?? every 500)
        stopped (atom false)
        stop (promise-chan)
        ended (promise-chan)]
    (go (await (flow/wait fl)) (close! ended))
    (go (let [live (atom true) final (atom false)]
          (while (deref live)
                 (let [snapshot (flow/inspect fl)]
                   (unless (deref stopped) (f snapshot))
                   (if (or (deref stopped) (%fi-in? (get snapshot :status) %fi-terminal))
                       (reset! live false)
                       (await (alts (list ((deref flow/%timer) ms) stop ended))))))))
    (fn [] (reset! stopped true) (close! stop) nil)))

; ---- watching

(defn watch
  "(watch running [:every ms]) shows a running flow and keeps its display up to date, and once more when it ends: each is shown with display! under the same id, so that a host replaces the one before. It gives a handle, a map with :kind :flow-watch, :id and :stop, for stop-watch. It does not keep the flow alive."
  [fl
   &key (every 500 "the milliseconds between snapshots")]
  (check-arg every (or (nil? every) (and (integer? every) (pos? every))) "a number of milliseconds above zero"
             :hint "Give the time between snapshots, such as :every 500.")
  (let [ms (?? every 500)
        id (str "flow-" (get fl :id))]
    (hash-map :kind :flow-watch :id id
              :stop (flow/subscribe fl (fn [snapshot] (display! (update-display id snapshot))) :every ms))))

(defn stop-watch
  "Stops the watch that gave the handle, so that it shows no more."
  [handle]
  (unless (and (hash-map? handle) (equals (get handle :kind) :flow-watch)) (raise-error (str "stop-watch: expected the handle that watch gave, got " (pr-str handle))))
  ((get handle :stop)))

; A running flow shows as its snapshot at the time it is shown.
(defn %fi-bundle [fl] (%sv-bundle (%fi-inspect fl)))

(register-display! %fi-running? %fi-bundle)

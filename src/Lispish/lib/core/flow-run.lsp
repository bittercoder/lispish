(needs async binding control collections sequences strings errors types channels channel-interop flow flow-transform ch broadcast assume)

; Running a flow. flow/start checks the graph, flattens its subflows, makes one channel for each edge, and starts the nodes
; on those channels with the stage table's :run functions (the ones the eager ch/ stages are made from). The running flow is
; a map: see flow/start. Lifecycle (pause, resume, drain, stop, wait, result) and the failure of a node act on its atoms
; and its channels; nothing here reads the stages' internals.

; What a failed flow gives: the failure of one node, with the item that was being worked on and the attempts made.
(defexception FlowFailed [Node Item Attempts Cause])

; ---- small helpers

(def %frun-ids (atom 0))

; The flows that have been started in this evaluator, by id, which a host reads to attach to a running flow (see flow-registry).
; The newest %frun-keep ended flows are kept so that their last state can still be read.
(def %frun-registry (atom {}))
(def %frun-keep 16)

; Registers a flow, and forgets the oldest of the flows that have ended beyond the newest %frun-keep.
(defn %frun-keep-flow! [fl]
  (swap! %frun-registry
         (fn [m]
           (let [added (assoc (%assume (or Map Vector nil) m) (get fl :id) fl)
                 ended (filter (fn [id] (any? (fn [s] (equals s (deref (%assume (or Atom Agent TRef) (get (get added id) :status))))) '(:completed :stopped :failed))) (sort (keys added)))]
             (reduce dissoc added (take (max 0 (- (count ended) %frun-keep)) ended))))))

(defn %frun-now [] :returns Any (.ToUnixTimeMilliseconds System.DateTimeOffset:UtcNow))

(defn %frun-in? [x xs] (any? (fn [y] (equals x y)) (%assume (or Seq nil) xs)))

(defn %frun-task? [x] (instance? (typeof System.Threading.Tasks.Task) x))

; What a node's call is cut short with when the flow is cancelled. It is one object for the flow, so that a cancellation
; that the node's own function raises (an HTTP timeout, say) is not mistaken for it.
(defn %frun-cancelled? [fl e] (equals e (get fl :cancelled-error)))

(defn %frun-node [fl id] :returns Any (get (get (get fl :flat) :nodes) id))

; ---- settings of a node: its options, then the matching policy, then the graph's defaults

(defn %frun-eff [fl node k] :returns Any
  (let [opts (?? (get node :opts) {}) defaults (?? (get (get fl :flat) :defaults) {})]
    (cond (has? opts k) (get opts k)
          (has? defaults k) (get defaults k)
          :else (get flow/default-options k))))

; k is the key of the option on the node, pk the key of the same thing in a policy.
(defn %frun-resolve [fl id node k pk] :returns Any
  (let [opts (?? (get node :opts) {}) flat (get fl :flat)]
    (if (has? opts k)
        (get opts k)
        (let [p (first (filter (fn [p] (and (has? p pk) (%ft-policy-matches? (%assume Map p) (%assume Map node) id))) (%assume (or Seq nil) (?? (get flat :policies) '()))))]
          (cond (some? p) (get p pk)
                (has? (?? (get flat :defaults) {}) k) (get (get flat :defaults) k)
                :else (get flow/default-options k))))))

(defn %frun-policy [fl id node]
  (hash-map :retry (?? (%frun-resolve fl id node :retry :retry) 0)
            :backoff (%frun-resolve fl id node :backoff :backoff)
            :action (?? (%frun-resolve fl id node :on-error :then) :fail-flow)))

; The buffer and overflow of an edge: its own, else the producer's, else the defaults. Without a buffer there is no overflow.
(defn %frun-size [fl producer e]
  (let [buffer (?? (if (some? e) (get e :buffer) nil) (%frun-eff fl producer :buffer))
        overflow (?? (if (some? e) (get e :overflow) nil) (%frun-eff fl producer :overflow))]
    (list buffer (if (zero? buffer) :block overflow))))

(defn %frun-chan [size]
  (let [buffer (first (%assume (or Seq nil) size)) overflow (second (%assume (or Seq nil) size))]
    (cond (zero? buffer) (chan)
          (equals overflow :block) (chan buffer)
          :else (chan buffer overflow))))

; ---- edges

(defn %frun-key [to i] (str to "#" i))

(defn %frun-edges [flat] :returns Any
  (%flow-vec
   (apply concat
          (map (fn [id]
                 (let [ins (?? (get (get (get flat :nodes) id) :in) [])]
                   (map (fn [i]
                          (let [e (nth i ins)]
                            (assoc (assoc (assoc (%assume (or Map Vector nil) e) :to id) :idx i) :key (%frun-key id i))))
                        (range (%assume Number (%flow-count ins))))))
               (%assume (or Seq nil) (get flat :order))))))

(defn %frun-out-edges [fl id]
  (filter (fn [e] (equals (get e :from) id)) (%assume (or Seq nil) (get fl :edges))))

(defn %frun-register! [fl e ch]
  (swap! (%assume (or Atom TRef) (get fl :chans)) (fn [m] (assoc (%assume (or Map Vector nil) m) (get e :key) ch))))

(defn %frun-input [fl id i] :returns Any (get (deref (%assume (or Atom Agent TRef) (get fl :chans))) (%frun-key id i)))

(defn %frun-inputs [fl id node]
  (map (fn [i] (%frun-input fl id i)) (range (%assume Number (%flow-count (get node :in))))))

(defn %frun-all-chans [fl]
  (concat (vals (%assume (or Map nil) (deref (%assume (or Atom Agent TRef) (get fl :chans))))) (%assume (or Seq nil) (deref (%assume (or Atom Agent TRef) (get fl :extra))))))

; ---- failure, and shutting down

(defn %frun-discard! [c]
  (try (while (some? (poll! (%assume Chan c))) nil) (catch System.Exception e nil)))

(defn %frun-open-pause-gate! [fl]
  (let [g (deref (%assume (or Atom Agent TRef) (get fl :gate)))]
    (when (some? g) (reset! (%assume (or Atom TRef) (get fl :gate)) nil) (close! (%assume Chan g)))))

; Opens the gate of a pause, and ends the stepping of items, which was the gate that was left once the pause was lifted.
(defn %frun-open-gate! [fl]
  (%frun-open-pause-gate! fl)
  (%frun-step-release! fl))

; Cancels every worker at its next wait and closes every channel the flow made, with the error if there is one. Items still
; in the channels are discarded, so that no more calls are made on them.
(defn %frun-shutdown! [fl err]
  (reset! (%assume (or Atom TRef) (get fl :cancelled)) true)
  (close! (%assume Chan (get fl :halt)))
  (close! (%assume Chan (get fl :cancel)))
  (%frun-open-gate! fl)
  (let [chans (%frun-all-chans fl)]
    (doseq [c chans] (if (some? err) (close! (%assume Chan c) err) (close! (%assume Chan c))))
    (doseq [c chans] (%frun-discard! c))))

(defn %frun-note-error! [ns x e attempt] :returns Any
  (swap! (%assume (or Atom TRef) (get ns :errors)) inc)
  (reset! (%assume (or Atom TRef) (get ns :last-error)) (hash-map :at (%frun-now) :message (.Message e) :item x :attempt attempt)))

; A node's failure: the first one ends the flow, and later ones are kept.
(defn %frun-fail! [fl id x e attempts]
  (unless (deref (%assume (or Atom Agent TRef) (get fl :stop-requested)))
    (let [err (new FlowFailed (str "flow " (get fl :name) ": node " id ": " (.Message e)) id x attempts e)]
      (swap! (%assume (or Atom TRef) (get fl :errors)) (fn [xs] (append (%assume (or Seq nil) xs) (list err))))
      (when (some? (get (get fl :ns) id)) (reset! (%assume (or Atom TRef) (get (get (get fl :ns) id) :failed)) true))
      (when (compare-and-set! (%assume (or Atom TRef) (get fl :error)) nil err)
        (%flow-failed! (get fl :seen) (str (get fl :name)) (str id) x e (get (get (get (get fl :flat) :nodes) id) :loc))
        (%frun-shutdown! fl err)))))

(defn %frun-finish! [fl]
  (let [status (cond (some? (deref (%assume (or Atom Agent TRef) (get fl :error)))) :failed
                     (deref (%assume (or Atom Agent TRef) (get fl :stop-requested))) :stopped
                     :else :completed)]
    (flow/%metrics-close! (get fl :id))
    ; Every branch has ended, but a mult or pub with no taps left still takes items, so the sources are stopped.
    (reset! (%assume (or Atom TRef) (get fl :halted)) true)
    (close! (%assume Chan (get fl :halt)))
    (%frun-open-gate! fl)
    (reset! (%assume (or Atom TRef) (get fl :status)) status)
    (offer! (%assume Chan (get fl :done)) status)))

; ---- debugging: breakpoints on nodes, and stepping the items of a paused flow
;
; Nothing here runs unless flow/%debugging? says that a debugger wants it, which is one call for each item of a node. A node
; breakpoint is flow/%debug-enter, called as an item enters the node's wrapper, before the function. Stepping is a gate at
; the input of each node whose function is wrapped, and at the output of a source: while a flow is stepped, an item that
; arrives at one waits there for a ticket, and the flow's stepper, a process of its own, gives one at a time. It reads these
; events from a channel, so that nothing in it is shared with the nodes but the tickets:
;   {:op :arrive :node id :item x :ticket t}  an item is waiting at a node
;   {:op :done :ticket t}                     the item with this ticket has been through its node
;   {:op :kick}                               a step was asked for
;   {:op :settle :n k}                        no item has arrived at the node after step k, within the time allowed

(def %frun-settle-ms 150)

; Whether items wait at the node when the flow is stepped: a source, and a node that calls a function of the program.
(defn %frun-gated? [node] :returns Any
  (let [k (get node :kind) f (get node :fn)]
    (or (equals k :source)
        (and (%frun-in? k '(:stage :split :sink)) (some? f) (not (chan? f))))))

; The nodes at which an item that has been through this one can next wait, past the nodes at which none waits.
(defn %frun-landing [fl id] :returns Any
  (apply concat
         (map (fn [e]
                (let [to (get e :to)]
                  (if (%frun-gated? (%frun-node fl to)) (list to) (%frun-landing fl to))))
              (%frun-out-edges fl id))))

; Waits for the stepper to let this item through the node. Gives the ticket that it will be told is done with, or nil if
; the flow is not being stepped.
(defn-async %frun-step-gate [fl id x]
  (let [s (deref (%assume (or Atom Agent TRef) (get fl :step)))]
    (if (some? s)
        (let [ticket (promise-chan)]
          (if (offer! (%assume Chan (get s :events)) (hash-map :op :arrive :node id :item x :ticket ticket))
              (do (<! ticket) ticket)
              nil))
        nil)))

(defn %frun-step-done! [fl ticket]
  (when (some? ticket)
    (let [s (deref (%assume (or Atom Agent TRef) (get fl :step)))]
      (when (some? s) (offer! (%assume Chan (get s :events)) (hash-map :op :done :ticket ticket))))))

; An item enters a node, its turn come if the flow is stepped: the debugger may stop at it.
(defn %frun-debug-enter [fl id node x] :returns Any
  (flow/%debug-enter (str (get fl :name)) (str id) (get node :loc) x
                     (fn [] (try (get (flow/%node-stats fl) id) (catch System.Exception e (hash-map :state :starting))))))

; Ends the stepping: every item that waits is let through, and nothing waits again.
(defn %frun-step-release! [fl]
  (let [s (deref (%assume (or Atom Agent TRef) (get fl :step)))]
    (when (some? s)
      (reset! (%assume (or Atom TRef) (get fl :step)) nil)
      (close! (%assume Chan (get s :events))))))

; The arrival to let through: the one at the node furthest along the graph, then the one that came first, so that an item is
; taken on to its end before another is taken from a source.
(defn %frun-step-pick [s] :returns Any
  (let [rank (get s :rank)]
    (reduce (fn [best a]
              (if (or (nil? best) (> (get rank (get a :node)) (get rank (get best :node)))) a best))
            nil (%assume (or Seq nil) (deref (%assume (or Atom Agent TRef) (get s :queue)))))))

(defn %frun-step-admit! [s a mode path]
  (swap! (%assume (or Atom TRef) (get s :queue)) (fn [q] (filter (fn [b] (not (equals (get b :seq) (get a :seq)))) (%assume (or Seq nil) q))))
  (reset! (%assume (or Atom TRef) (get s :current))
          (hash-map :ticket (get a :ticket) :node (get a :node) :item (get a :item) :mode mode
                    :n (swap! (%assume (or Atom TRef) (get s :count)) inc) :after (deref (%assume (or Atom Agent TRef) (get s :seq))) :completed false
                    :source? (equals (get (%frun-node (get s :fl) (get a :node)) :kind) :source)
                    :path (append (%assume (or Seq nil) path) (list (get a :node)))))
  (close! (%assume Chan (get a :ticket))))

(defn %frun-step-try! [s]
  (when (and (some? (deref (%assume (or Atom Agent TRef) (get s :armed)))) (nil? (deref (%assume (or Atom Agent TRef) (get s :current)))))
    (let [a (%frun-step-pick s) mode (deref (%assume (or Atom Agent TRef) (get s :armed)))]
      (when (some? a)
        (reset! (%assume (or Atom TRef) (get s :armed)) nil)
        (%frun-step-admit! s a mode '())))))

(defn %frun-step-finish! [s cur landed] :returns Any
  (reset! (%assume (or Atom TRef) (get s :current)) nil)
  (flow/%debug-stepped (get (get s :fl) :id) (get cur :node) (if (some? landed) (get landed :node) nil)
                       (if (some? landed) (get landed :item) (get cur :item)) (%flow-vec (get cur :path))))

; Once the item has been through its node, the next arrival at a node it can go on to is the item: a step by node stops
; there, and a step by item lets it through.
(defn %frun-step-check! [s] :returns Any
  (let [cur (deref (%assume (or Atom Agent TRef) (get s :current)))]
    (when (and (some? cur) (get cur :completed))
      (let [landed (first (filter (fn [a] (and (> (get a :seq) (get cur :after)) (%frun-in? (get a :node) (get cur :land))))
                                  (%assume (or Seq nil) (deref (%assume (or Atom Agent TRef) (get s :queue))))))]
        (when (some? landed)
          (if (equals (get cur :mode) :item)
              (%frun-step-admit! s landed :item (get cur :path))
              (%frun-step-finish! s cur landed)))))))

(defn %frun-step-done-event! [s ev] :returns Any
  (let [cur (deref (%assume (or Atom Agent TRef) (get s :current)))]
    (when (and (some? cur) (equals (get ev :ticket) (get cur :ticket)))
      (let [land (%frun-landing (get s :fl) (get cur :node))]
        (reset! (%assume (or Atom TRef) (get s :current))
                (assoc (assoc (assoc (%assume (or Map Vector nil) cur) :completed true) :land land)
                       :after (if (get cur :source?) (get cur :after) (deref (%assume (or Atom Agent TRef) (get s :seq))))))
        (if (empty? (%assume (or Seq String nil) land))
            (%frun-step-finish! s cur nil)
            (let [n (get cur :n) events (get s :events)]
              (%frun-step-check! s)
              (go (<! (timeout %frun-settle-ms)) (offer! (%assume Chan events) (hash-map :op :settle :n n)))))))))

(defn %frun-step-handle! [s ev]
  (let [op (get ev :op)]
    (cond (equals op :arrive)
          (do (swap! (%assume (or Atom TRef) (get s :queue)) (fn [q] (append (%assume (or Seq nil) q) (list (assoc (%assume (or Map Vector nil) ev) :seq (swap! (%assume (or Atom TRef) (get s :seq)) inc))))))
            (%frun-step-check! s))
          (equals op :done) (%frun-step-done-event! s ev)
          (equals op :settle)
          (let [cur (deref (%assume (or Atom Agent TRef) (get s :current)))]
            (when (and (some? cur) (get cur :completed) (equals (get cur :n) (get ev :n)))
              (%frun-step-finish! s cur nil))))
    (%frun-step-try! s)))

(defn-async %frun-step-loop [s]
  (let [events (get s :events) going (atom true)]
    (while (deref going)
           (let [ev (<! events)]
             (if (nil? ev) (reset! going false) (%frun-step-handle! s ev))))
    (doseq [a (deref (%assume (or Atom Agent TRef) (get s :queue)))] (close! (%assume Chan (get a :ticket))))))

(defn %frun-step-begin! [fl]
  (let [order (get (get fl :flat) :order)
        s (hash-map :fl fl :events (chan 4096) :queue (atom '()) :current (atom nil) :armed (atom nil) :seq (atom 0) :count (atom 0)
                    :rank (reduce (fn [m i] (assoc m (nth i order) i)) {} (range (%assume Number (%flow-count order)))))]
    (reset! (%assume (or Atom TRef) (get fl :step)) s)
    (%frun-open-pause-gate! fl)
    (go (%frun-step-loop s))
    s))

(defn flow/%step!
  "For the debugger: lets one item of a paused flow go on. mode :node takes the item that is furthest along through the function of its node, and stops it at the next node it can wait at; mode :item takes it through every node to the end of its path. The first step makes every node wait for the next, the other items stay where they are, and flow/resume lets them all go. Each step ends with a call of flow/%debug-stepped. Throws unless the flow is paused."
  [fl mode] :returns Any
  (%frun-flow "flow/%step!" fl)
  (unless (%frun-in? mode '(:node :item))
    (raise-error (str "flow/%step!: the mode is :node or :item, got " (pr-str mode))))
  (unless (equals (flow/status fl) :paused)
    (raise-error (str "flow " (get fl :name) " is " (flow/status fl) ": only a paused flow can be stepped, so pause it first")))
  (unless (flow/%debug-stepping!)
    (raise-error "flow/%step!: stepping needs a debugger"))
  (let [s (?? (deref (get fl :step)) (%frun-step-begin! fl))]
    (when (or (some? (deref (%assume (or Atom Agent TRef) (get s :armed)))) (some? (deref (%assume (or Atom Agent TRef) (get s :current)))))
      (raise-error "a step is already under way: wait for the flow to say where the item is"))
    (reset! (%assume (or Atom TRef) (get s :armed)) mode)
    (offer! (%assume Chan (get s :events)) (hash-map :op :kick))
    mode))

; ---- calling a node's function

(defn-async %frun-wait-gate [fl] :returns Any
  (let [g (deref (%assume (or Atom Agent TRef) (get fl :gate)))]
    (when (some? g) (<! g))))

; Waits for the result of a task, or for the flow to be cancelled.
(defn-async %frun-await-or-cancel [fl task] :returns Any
  (let [c (chan 1)]
    (go (try (>! c (vector :ok (await task)))
          (catch System.Exception e (>! c (vector :err e)))))
    (let [r (nth 0 (await (alts (list (get fl :cancel) c))))]
      (cond (nil? r) (throw (get fl :cancelled-error))
            (equals (nth 0 r) :ok) (nth 1 r)
            :else (throw (nth 1 r))))))

; Puts to a channel that is not the flow's, and gives up when the flow is cancelled. True if it was accepted.
(defn-async %frun-put! [fl to x] :returns Any
  (select :priority
          ((<! (get fl :cancel)) _ false)
          ((>! to x) accepted accepted)))

(defn-async %frun-dead-letter! [fl id x e] :returns Any
  (let [dl (get fl :dl) record (hash-map :node id :value x :error e)]
    (when (some? dl) (await (%frun-put! fl dl record)))))

; What a node does once its retries are used up.
(defn-async %frun-exhausted! [fl id ns x e attempts policy] :returns Any
  (let [action (get policy :action)]
    (cond (equals action :skip) (swap! (%assume (or Atom TRef) (get ns :dropped)) inc)
          (equals action :dead-letter) (await (%frun-dead-letter! fl id x e))
          :else (%frun-fail! fl id x e attempts))))

; Calls (f x), retrying as the policy says, and gives the result. A failure that the policy handles is thrown after it has been
; handled, to be dropped by the stage, which is given :on-error :skip for that reason. validate checks a result.
(defn-async %frun-attempt [fl id ns f x policy validate] :returns Any
  (let [retries (get policy :retry)
        attempt (atom 0)
        failure (atom nil)
        result (atom nil)
        done (atom false)]
    (while (not (deref done))
           (await (%frun-wait-gate fl))
           (when (deref (%assume (or Atom Agent TRef) (get fl :cancelled))) (throw (get fl :cancelled-error)))
           (reset! failure nil)
           (let [started (flow/%time (deref (%assume (or Atom Agent TRef) (get ns :timing))))]
             (try
               (let [r (f x)]
                 (reset! result (validate (if (%frun-task? r) (await (%frun-await-or-cancel fl r)) r))))
               (catch System.Exception e
                 (reset! failure e)
                 (when (and (flow/%debugging?) (not (%frun-cancelled? fl e)))
                   (flow/%debug-error (str (get fl :name)) (str id) (get (%frun-node fl id) :loc) x e (+ (deref attempt) 1)))))
             (flow/%time! (deref (%assume (or Atom Agent TRef) (get ns :timing))) started))
           (let [e (deref failure)]
             (cond (nil? e) (reset! done true)
                   (%frun-cancelled? fl e) (throw e)
                   :else
                   (do (swap! attempt inc)
                     (%frun-note-error! ns x e (deref attempt))
                     (if (<= (deref attempt) retries)
                         (let [ms (%ch-backoff-ms (get policy :backoff) (- (deref attempt) 1))]
                           (when (pos? (%assume Number ms)) (await (alts (list (timeout (%assume Number ms)) (get fl :cancel))))))
                         (do (await (%frun-exhausted! fl id ns x e (deref attempt) policy))
                           (throw e)))))))
    (deref result)))

(defn %frun-wrap [fl id node ns f validate] :returns Any
  (let [policy (%frun-policy fl id node)]
    (fn-async [x]
      (let [debug (flow/%debugging?)
            ticket (if debug (await (%frun-step-gate fl id x)) nil)]
        (swap! (%assume (or Atom TRef) (get ns :busy)) inc)
        (try
          (when debug (%frun-debug-enter fl id node x))
          (await (%frun-attempt fl id ns f x policy validate))
          (finally (swap! (%assume (or Atom TRef) (get ns :busy)) dec)
            (%frun-step-done! fl ticket)))))))

; :drop-if with the node's policy; an item it fails on is dropped when the policy drops it.
(defn %frun-wrap-drop-if [fl id node ns pred] :returns Any
  (let [policy (%frun-policy fl id node)]
    (fn-async [x]
      (let [failure (atom nil) result (atom false)]
        (await (%frun-wait-gate fl))
        (try
          (let [r (pred x)]
            (reset! result (if (%frun-task? r) (await (%frun-await-or-cancel fl r)) r)))
          (catch System.Exception e (reset! failure e)))
        (let [e (deref failure)]
          (if (and (some? e) (not (%frun-cancelled? fl e)))
              (do (%frun-note-error! ns x e 1)
                (await (%frun-exhausted! fl id ns x e 1 policy))
                true)
              (deref result)))))))

; ---- the arguments of a stage's run function

(def %frun-reserved '(:id :label :retry :backoff :on-error :drop-if :buffer :overflow :parallel :ordered :dead-letter))

(defn %frun-run-args [fl id node ns size f validate]
  (let [op (?? (get node :op) (get node :kind))
        entry (flow/stage op)
        allowed (get entry :opts)
        names (get entry :args)
        fn-arg (get entry :fn-arg)
        opts (?? (get node :opts) {})
        excluded (concat %frun-reserved (map %flow-kw (%assume (or Seq nil) names)))
        wrapped (if (and (some? f) (not (chan? f))) (%frun-wrap fl id node ns f validate) f)
        positional (map (fn [n] (if (equals n fn-arg) wrapped (get opts (%flow-kw n)))) (%assume (or Seq nil) names))
        plain (filter (fn [k] (and (%frun-in? k allowed) (not (%frun-in? k excluded)))) (keys (%assume (or Map nil) opts)))
        pairs (apply concat (map (fn [k] (list k (get opts k))) plain))
        drop-if (get opts :drop-if)
        mine (concat
              (if (%frun-in? :buffer allowed) (list :buffer (first (%assume (or Seq nil) size))) '())
              (if (and (%frun-in? :overflow allowed) (not (equals (second (%assume (or Seq nil) size)) :block))) (list :overflow (second (%assume (or Seq nil) size))) '())
              (if (%frun-in? :parallel allowed) (list :parallel (%frun-eff fl node :parallel)) '())
              (if (%frun-in? :ordered allowed) (list :ordered (%frun-eff fl node :ordered)) '())
              (if (and (some? drop-if) (%frun-in? :drop-if allowed)) (list :drop-if (%frun-wrap-drop-if fl id node ns drop-if)) '())
              (if (%frun-in? :on-error allowed) (list :on-error :skip) '()))]
    (hash-map :run (get entry :run) :positional positional :options (concat (%assume (or Seq nil) pairs) mine))))

; ---- the nodes

; A terminal node ends a branch, and the flow is complete when every terminal has finished. A failure of its task that no
; node reported (a source or a mult's key function, which has no policy) fails the flow at the terminal that saw it.
(defn %frun-terminal? [node] :returns Any
  (or (equals (get node :kind) :sink) (and (equals (get node :kind) :stage) (equals (get node :op) :each))))

(defn %frun-watch! [fl id ns task main?] :returns Any
  (go (try
        (let [v (await task)]
          (unless (nil? v) (swap! (%assume (or Atom TRef) (get fl :results)) (fn [m] (assoc (%assume (or Map Vector nil) m) id v)))))
        (catch System.Exception e
          (unless (deref (%assume (or Atom Agent TRef) (get fl :cancelled)))
            (%frun-fail! fl id nil e 1))))
      (reset! (%assume (or Atom TRef) (get ns :ended)) true)
      (when main?
        (when (and (zero? (swap! (%assume (or Atom TRef) (get fl :main-remaining)) dec)) (some? (get fl :dl-sink)))
          (close! (%assume Chan (get fl :dl)))))
      (when (zero? (swap! (%assume (or Atom TRef) (get fl :remaining)) dec))
        (%frun-finish! fl))))

; An output that nobody reads is emptied, and what it takes is counted as dropped.
(defn %frun-discard-unread! [fl ns ch] :returns Any
  (swap! (%assume (or Atom TRef) (get fl :extra)) (fn [xs] (cons ch (%assume (or Seq nil) xs))))
  (go (let [going (atom true)]
        (try
          (while (deref going)
                 (let [x (<! ch)]
                   (if (nil? x) (reset! going false) (swap! (%assume (or Atom TRef) (get ns :dropped)) inc))))
          (catch System.Exception e nil)))))

(defn %frun-attach! [fl ns e ch] :returns Any
  (if (some? e) (%frun-register! fl e ch) (%frun-discard-unread! fl ns ch)))

(defn %frun-clr-type-names [t]
  (if (nil? t)
      '()
      (concat (list (.Name t)) (map (fn [i] (.Name i)) (.GetInterfaces t)) (%frun-clr-type-names (.BaseType t)))))

; A channel for a .NET object that is a ChannelReader or an IAsyncEnumerable, else nil.
(defn %frun-clr-channel [x]
  (let [names (%frun-clr-type-names (.GetType x))]
    (cond (any? (fn [n] (.StartsWith n "ChannelReader")) names) (from-reader (expect Object x))
          (any? (fn [n] (.StartsWith n "IAsyncEnumerable")) names) (from-async-seq (expect Object x))
          :else nil)))

(defn %frun-chan-pull [fl src] :returns Any
  (fn-async []
    (select :priority
            ((<! (get fl :halt)) _ nil)
            ((<! src) v v))))

(defn %frun-fn-pull [f] :returns Any
  (fn-async []
    (let [r (f)] (if (%frun-task? r) (await r) r))))

(defn %frun-seq-pull [coll] :returns Any
  (let [s (atom coll)]
    (fn-async []
      (let [cur (deref s)]
        (if (empty? (%assume (or Seq String nil) cur))
            nil
            (do (reset! s (rest (%assume (or Seq nil) cur))) (first (%assume (or Seq nil) cur))))))))

; Takes items from pull, one at a time as the out channel has room, until it gives nil, the flow is drained or stopped, or
; the source fails. Then closes out, and the channel it read from if the flow owns it.
(defn-async %frun-pump [fl id ns pull out owned closing]
  (let [going (atom true) failure (atom nil)]
    (try
      (while (deref going)
             (await (%frun-wait-gate fl))
             (if (deref (%assume (or Atom Agent TRef) (get fl :halted)))
                 (reset! going false)
                 (do (reset! (%assume (or Atom TRef) (get ns :waiting)) true)
                   (let [x (await (pull))]
                     (reset! (%assume (or Atom TRef) (get ns :waiting)) false)
                     (await (%frun-wait-gate fl))
                     (if (nil? x)
                         (reset! going false)
                         (do (swap! (%assume (or Atom TRef) (get ns :pulled)) inc)
                           (let [ticket (if (flow/%debugging?) (await (%frun-step-gate fl id x)) nil)
                                 taken (>! out x)]
                             (%frun-step-done! fl ticket)
                             (unless taken (reset! going false)))))))))
      (catch System.Exception e (reset! failure e)))
    (reset! (%assume (or Atom TRef) (get ns :waiting)) false)
    (when (some? owned) (close! (%assume Chan owned)))
    (when (and (some? closing) (not (%assume Boolean (deref (%assume (or Atom Agent TRef) (get fl :cancelled)))))) (close! (%assume Chan closing)))
    (let [e (deref failure)]
      (if (and (some? e) (not (%assume Boolean (deref (%assume (or Atom Agent TRef) (get fl :cancelled))))))
          (%frun-fail! fl id nil e 1)
          (close! (%assume Chan out))))))

(defn %frun-start-source! [fl id node ns out-edges] :returns Any
  (let [x (get node :fn)
        e (first (%assume (or Seq nil) out-edges))
        out (%frun-chan (%frun-size fl node e))
        close-source? (equals (get (?? (get node :opts) {}) :close-source) true)
        clr (if (or (%flow-code? x) (chan? x)) nil (try (%frun-clr-channel x) (catch System.Exception e nil)))
        src (cond (some? clr) clr (chan? x) x :else nil)
        closing (if (and (some? src) close-source? (nil? clr)) src nil)
        pull (cond (some? src) (%frun-chan-pull fl src)
                   (%flow-code? x) (%frun-fn-pull x)
                   :else (%frun-seq-pull x))]
    (%frun-attach! fl ns e out)
    (%frun-pump fl id ns pull out clr closing)))

(defn %frun-start-stage! [fl id node ns ins out-edges] :returns Any
  (let [size (%frun-size fl node (first (%assume (or Seq nil) out-edges)))
        args (%frun-run-args fl id node ns size (get node :fn) (fn [r] r))
        result (apply (get args :run) (concat (%assume (or Seq nil) (get args :positional)) (%assume (or Seq nil) (get args :options)) (list (first (%assume (or Seq nil) ins)))))]
    (if (equals (get node :op) :each)
        (%frun-watch! fl id ns result true)
        (%frun-attach! fl ns (first (%assume (or Seq nil) out-edges)) result))))

(defn %frun-start-split! [fl id node ns ins out-edges]
  (let [ports (get node :ports)
        validate (fn [r]
                   (unless (%frun-in? r ports)
                     (throw (new System.InvalidOperationException
                                 (str "classify gave " (pr-str r) ", which is not one of the ports " (pr-str ports)))))
                   r)
        size (%frun-size fl node (first (filter (fn [e] (some? (get e :buffer))) (%assume (or Seq nil) out-edges))))
        args (%frun-run-args fl id node ns size (get node :fn) validate)
        outs (apply (get args :run) (concat (%assume (or Seq nil) (get args :positional)) (list :ports ports) (%assume (or Seq nil) (get args :options)) (list (first (%assume (or Seq nil) ins)))))]
    (doseq [e out-edges] (%frun-register! fl e (get outs (get e :port))))
    (doseq [p ports]
      (unless (any? (fn [e] (equals (get e :port) p)) (%assume (or Seq nil) out-edges))
        (%frun-discard-unread! fl ns (get outs p))))))

(defn %frun-start-merge! [fl id node ns ins out-edges] :returns Any
  (let [size (%frun-size fl node (first (%assume (or Seq nil) out-edges)))
        args (%frun-run-args fl id node ns size nil (fn [r] r))
        out (apply (get args :run) (concat (%assume (or Seq nil) (get args :options)) (%assume (or Seq nil) ins)))]
    (%frun-attach! fl ns (first (%assume (or Seq nil) out-edges)) out)))

(defn %frun-taps [fl node out-edges]
  (map (fn [e] (let [c (%frun-chan (%frun-size fl node e))] (%frun-register! fl e c) c)) (%assume (or Seq nil) out-edges)))

(defn %frun-start-mult! [fl id node ns ins out-edges] :returns Any
  (let [taps (%frun-taps fl node out-edges)]
    (reset! (%assume (or Atom TRef) (get ns :object)) ((get (flow/stage :mult) :run) node (first (%assume (or Seq nil) ins)) (%flow-vec taps)))))

(defn %frun-start-pub! [fl id node ns ins out-edges] :returns Any
  (let [taps (%frun-taps fl node out-edges)
        topics (reduce (fn [m i]
                         (let [topic (get (nth i out-edges) :port)]
                           (assoc m topic (%flow-vec (append (%assume (or Seq nil) (?? (get m topic) '())) (list (nth i taps)))))))
                       {} (range (%assume Number (%flow-count out-edges))))]
    (reset! (%assume (or Atom TRef) (get ns :object)) ((get (flow/stage :pub) :run) node (first (%assume (or Seq nil) ins)) topics))))

; Puts each item of in on the channel to, until in closes or the flow is cancelled. Closes to after, if the sink says so.
(defn-async %frun-sink-pump [fl to in close?]
  (let [going (atom true) failure (atom nil)]
    (try
      (while (deref going)
             (await (%frun-wait-gate fl))
             (let [x (<! in)]
               (if (nil? x)
                   (reset! going false)
                   (unless (await (%frun-put! fl to x)) (reset! going false) (close! (%assume Chan in))))))
      (catch System.Exception e (reset! failure e)))
    (when (and close? (not (%assume Boolean (deref (%assume (or Atom Agent TRef) (get fl :cancelled))))))
      (if (some? (deref failure)) (close! (%assume Chan to) (deref failure)) (close! (%assume Chan to))))
    (when (some? (deref failure)) (throw (deref failure)))
    nil))

(defn %frun-start-sink! [fl id node ns ins out-edges] :returns Any
  (let [in (if (equals id (get fl :dl-sink))
               (ch/merge :buffer 16 (first (%assume (or Seq nil) ins)) (get fl :dl))
               (first (%assume (or Seq nil) ins)))
        x (get node :fn)
        args (%frun-run-args fl id node ns (list 0 :block) x (fn [r] r))
        result (if (chan? x)
                   (%frun-sink-pump fl x in (equals (get (?? (get node :opts) {}) :close-sink) true))
                   (apply (get args :run) (concat (%assume (or Seq nil) (get args :positional)) (%assume (or Seq nil) (get args :options)) (list in))))]
    (%frun-watch! fl id ns result (not (equals id (get fl :dl-sink))))))

(defn %frun-start-node! [fl id node] :returns Any
  (let [kind (get node :kind)
        ns (get (get fl :ns) id)
        ins (%frun-inputs fl id node)
        out-edges (%frun-out-edges fl id)]
    (cond (equals kind :source) (%frun-start-source! fl id node ns out-edges)
          (equals kind :stage) (%frun-start-stage! fl id node ns ins out-edges)
          (equals kind :split) (%frun-start-split! fl id node ns ins out-edges)
          (equals kind :merge) (%frun-start-merge! fl id node ns ins out-edges)
          (equals kind :mult) (%frun-start-mult! fl id node ns ins out-edges)
          (equals kind :pub) (%frun-start-pub! fl id node ns ins out-edges)
          (equals kind :sink) (%frun-start-sink! fl id node ns ins out-edges)
          :else (raise-error (str "flow/start: node " id " is a " kind ", which cannot be run")))))

; Starts a node after the nodes it reads.
(defn %frun-ensure! [fl id] :returns Any
  (unless (has? (deref (%assume (or Atom Agent TRef) (get fl :started))) id)
    (swap! (%assume (or Atom TRef) (get fl :started)) (fn [m] (assoc (%assume (or Map Vector nil) m) id true)))
    (let [node (%frun-node fl id)]
      (doseq [e (get node :in)] (%frun-ensure! fl (get e :from)))
      (%frun-start-node! fl id node))))

; ---- start

(defn %frun-node-state [node]
  (hash-map :busy (atom 0) :errors (atom 0) :last-error (atom nil) :pulled (atom 0) :waiting (atom false)
            :dropped (atom 0) :ended (atom false) :failed (atom false) :object (atom nil) :timing (atom nil)
            :total (let [k (get node :kind)]
                     (cond (equals k :merge) (%flow-count (get node :in))
                           (or (equals k :stage) (equals k :sink)) 0
                           :else 1))))

; A sink is given a function or a channel. A plain value would fail at the first item, with nothing to show where.
(defn %frun-check-callable [graph id node]
  (when (equals (get node :kind) :sink)
    (let [f (get node :fn)]
      (when (or (number? f) (string? f) (keyword? f) (equals f true) (equals f false))
        (raise-error (str "flow " (get graph :name) ": node " id " takes a function or a channel, not " (pr-str f))
                     :title "Not a function" :label "a node of this flow cannot call what it was given"
                     :hint (str "Give node " id " a function of one item."))))))

(defn %frun-check-startable [graph]
  ; With no node that ends, a flow would never be done.
  (when (empty? (%assume (or Seq String nil) (get graph :order)))
    (raise-error (str "flow " (get graph :name) ": has no nodes, so there is nothing to run")
                 :title "Empty flow" :label "this flow has no nodes" :hint "Add a source and a sink to the flow."))
  (doseq [id (get graph :order)]
    (%frun-check-callable graph id (get (get graph :nodes) id)))
  (when (or (not (empty? (%assume (or Seq String nil) (?? (get graph :inputs) {})))) (not (empty? (%assume (or Seq String nil) (?? (get graph :outputs) {})))))
    (%flow-fail (get graph :name) :not-startable nil nil
                "has open :inputs or :outputs, so it is meant to be a subflow, and cannot be started by itself" {})))

(defn %frun-dead-letter-of [flat]
  (let [dl (get (?? (get flat :defaults) {}) :dead-letter)]
    (cond (chan? dl) (hash-map :dl dl :sink nil)
          (some? dl) (hash-map :dl (chan 16) :sink dl)
          :else (hash-map :dl nil :sink nil))))

; What the flow meter is told (see FlowMetrics): each node with the atoms of its state, and each edge with its channel.
(defn %frun-metric-nodes [fl] :returns Any
  (%flow-vec
   (map (fn [id]
          (let [node (%frun-node fl id) ns (get (get fl :ns) id)]
            (hash-map :id id :kind (get node :kind) :op (get node :op) :ns ns
                      :total (if (> (get ns :total) 0) (get ns :total) (%frun-eff fl node :parallel)))))
        (%assume (or Seq nil) (get (get fl :flat) :order)))))

(defn %frun-metric-edges [fl] :returns Any
  (%flow-vec (map (fn [e] (hash-map :from (get e :from) :to (get e :to) :idx (get e :idx) :chan (%frun-edge-chan fl e))) (%assume (or Seq nil) (get fl :edges)))))

(defn flow/start
  "(flow/start graph [:name n]) checks the graph, flattens its subflows, makes a channel for each edge, starts every node, and gives the running flow: a map with :kind :running-flow, :id, :name, :graph (the graph as given), :flat (the graph with its subflows inlined, which is what runs) and the state the other flow/ functions use. Pass it to flow/status, pause, resume, drain, stop, wait, result, error and errors."
  [graph
   &key (name nil "what to call the run, in place of the graph's name")]
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (let [_ (flow/check graph)
        _ (%frun-check-startable graph)
        flat (flow/inline graph)
        edges (%frun-edges flat)
        terminals (filter (fn [id] (%frun-terminal? (get (get flat :nodes) id))) (%assume (or Seq nil) (get flat :order)))
        dead (%frun-dead-letter-of flat)
        fl (hash-map :kind :running-flow
                     :id (swap! %frun-ids inc)
                     :name (?? name (get graph :name))
                     :graph graph :flat flat :edges edges
                     :started-at (%frun-now)
                     :status (atom :running) :halt (promise-chan) :cancel (promise-chan) :done (promise-chan)
                     :halted (atom false) :cancelled (atom false) :cancelled-error (new System.OperationCanceledException "the flow was stopped") :stop-requested (atom false)
                     :gate (atom nil) :step (atom nil) :error (atom nil) :errors (atom '()) :results (atom {})
                     :chans (atom {}) :extra (atom (if (some? (get dead :sink)) (list (get dead :dl)) '()))
                     :started (atom {}) :samples (atom '())
                     ; Set once something waits for the flow or looks at it, which is what a failure needs.
                     :seen (atom false)
                     :dl (get dead :dl) :dl-sink (get dead :sink)
                     :remaining (atom (%flow-count terminals))
                     :main-remaining (atom (- (%assume Number (%flow-count terminals)) (if (some? (get dead :sink)) 1 0)))
                     :ns (reduce (fn [m id] (assoc m id (%frun-node-state (get (get flat :nodes) id)))) {} (%assume (or Seq nil) (get flat :order))))]
    (when (and (some? (get dead :sink)) (zero? (deref (%assume (or Atom Agent TRef) (get fl :main-remaining))))) (close! (%assume Chan (get dead :dl))))
    (%frun-keep-flow! fl)
    (flow/%metrics-open! (get fl :id) (get fl :name) (get fl :status) (%frun-metric-nodes fl))
    (try
      (doseq [id (get flat :order)] (%frun-ensure! fl id))
      (flow/%metrics-edges! (get fl :id) (%frun-metric-edges fl))
      (catch System.Exception e
        (flow/%metrics-close! (get fl :id))
        (%frun-shutdown! fl e)
        (throw e)))
    fl))

(defn flow/run
  "(flow/run graph option...) starts the graph and gives a task for its result: what flow/result gives, or it throws FlowFailed."
  [graph
   &key (name nil "what to call the run, in place of the graph's name")] :returns Any
  (check-arg graph (%flow-graph? graph) "a flow graph" :hint "flow and flow/graph make one.")
  (flow/result (flow/start graph :name name)))

; ---- lifecycle

(defn %frun-flow [who fl] :returns Map
  (unless (and (hash-map? fl) (equals (get fl :kind) :running-flow))
    (raise-error (str who ": expected a running flow, from flow/start, got " (pr-str fl))
                 :title "Not a running flow" :label "this is not given a running flow"
                 :hint "flow/start gives one, as in (flow/start graph)."))
  (reset! (expect Atom (get fl :seen)) true)
  fl)

(defn flow/status
  "The status of a running flow: :running, :paused, :draining, or at the end :completed, :stopped or :failed."
  [fl] :returns Keyword
  (%assume Keyword (deref (%assume (or Atom Agent TRef) (get (%frun-flow "flow/status" fl) :status)))))

(defn flow/pause
  "Stops the flow starting new work: sources stop pulling, and a worker that is working on an item finishes it and puts its result, but starts no other until flow/resume. Buffers keep their items. Gives a task for the status, which is :paused unless the flow was not running (then it is the status it had)."
  [fl] :returns Any
  (%frun-flow "flow/pause" fl)
  (when (and (equals (deref (%assume (or Atom Agent TRef) (get fl :status))) :running) (not (%assume Boolean (deref (%assume (or Atom Agent TRef) (get fl :cancelled))))))
    (compare-and-set! (%assume (or Atom TRef) (get fl :gate)) nil (promise-chan))
    (when (or (not (compare-and-set! (%assume (or Atom TRef) (get fl :status)) :running :paused)) (deref (%assume (or Atom Agent TRef) (get fl :cancelled))))
      (%frun-open-gate! fl)))
  (go (flow/status fl)))

(defn flow/resume
  "Lets a paused flow start new work again. Does nothing to a flow that is not paused. Gives a task for the status."
  [fl] :returns Any
  (%frun-flow "flow/resume" fl)
  (when (compare-and-set! (%assume (or Atom TRef) (get fl :status)) :paused :running)
    (%frun-open-gate! fl))
  (go (flow/status fl)))

(defn flow/wait
  "A task for the end of the flow, however it ends: :completed, :stopped or :failed. It does not throw."
  [fl] :returns Any
  (chan-take (%assume Chan (get (%frun-flow "flow/wait" fl) :done))))

(defn flow/drain
  "Closes the sources (a channel given as a source is left open and is no longer read) and lets what is in flight flow out: each node, once its inputs have ended and emptied, flushes and ends. A paused flow is resumed. Gives a task for the end status, as flow/wait does."
  [fl] :returns Any
  (%frun-flow "flow/drain" fl)
  (when (or (compare-and-set! (%assume (or Atom TRef) (get fl :status)) :running :draining) (compare-and-set! (%assume (or Atom TRef) (get fl :status)) :paused :draining))
    (reset! (%assume (or Atom TRef) (get fl :halted)) true)
    (close! (%assume Chan (get fl :halt)))
    (%frun-open-gate! fl))
  (flow/wait fl))

(defn flow/stop
  "Ends the flow now: workers are cancelled at their next wait, items in the channels are discarded and every channel the flow made is closed. A call that is running is let return, and its result is discarded. Channels given as sources or sinks are left open. Gives a task for the end status, as flow/wait does."
  [fl] :returns Any
  (%frun-flow "flow/stop" fl)
  (when (%frun-in? (flow/status fl) '(:running :paused :draining))
    (reset! (%assume (or Atom TRef) (get fl :stop-requested)) true)
    (reset! (%assume (or Atom TRef) (get fl :halted)) true)
    (%frun-shutdown! fl nil))
  (flow/wait fl))

(defn flow/errors
  "A vector of the errors that failed nodes of the flow, the first first. Each is a FlowFailed, with Node, Item, Attempts and Cause."
  [fl] :returns Vector
  (%assume Vector (%flow-vec (deref (%assume (or Atom Agent TRef) (get (%frun-flow "flow/errors" fl) :errors))))))

(defn flow/error
  "The error that failed the flow, a FlowFailed with Node, Item, Attempts and Cause, or nil."
  [fl] :returns Any
  (deref (%assume (or Atom Agent TRef) (get (%frun-flow "flow/error" fl) :error))))

(defn flow/result
  "A task for the outcome of the flow: it throws the FlowFailed if the flow failed, and otherwise gives a map from the id of each sink that finished with a value to that value (nil values are left out)."
  [fl] :returns Any
  (%frun-flow "flow/result" fl)
  (go (let [status (await (flow/wait fl))
            fl (%assume {:error Atom :results Atom} fl)]
        (if (equals status :failed)
            (throw (deref (get fl :error)))
            (deref (get fl :results))))))

; ---- what flow/inspect reads

(defn %frun-edge-chan [fl e] :returns Any (get (deref (%assume (or Atom Agent TRef) (get fl :chans))) (get e :key)))

(defn %frun-sum [f xs] (reduce (fn [a x] (+ a (%assume Number (f x)))) 0 (%assume (or Seq nil) xs)))

; The state of the channel of each edge, grouped by the node it goes into and the node it comes out of, read once for all nodes.
(defn %frun-edge-view [fl]
  (reduce (fn [v e]
            (let [info (chan-info (%assume Chan (%frun-edge-chan fl e)))]
              (hash-map :ins (assoc (%assume (or Map Vector nil) (get v :ins)) (get e :to) (append (%assume (or Seq nil) (?? (get (get v :ins) (get e :to)) '())) (list info)))
                        :outs (assoc (%assume (or Map Vector nil) (get v :outs)) (get e :from) (append (%assume (or Seq nil) (?? (get (get v :outs) (get e :from)) '())) (list info))))))
          (hash-map :ins {} :outs {})
          (%assume (or Seq nil) (get fl :edges))))

(defn %frun-node-state-of [fl id node ns ins outs]
  (let [status (deref (%assume (or Atom Agent TRef) (get fl :status)))
        closed? (fn [i] (get i :closed?))]
    (cond (deref (%assume (or Atom Agent TRef) (get ns :failed))) :failed
          (or (if (empty? (%assume (or Seq String nil) outs)) (deref (%assume (or Atom Agent TRef) (get ns :ended))) (every? closed? (%assume (or Seq nil) outs))) (%frun-in? status '(:completed :stopped :failed))) :done
          (equals status :paused) :idle
          (> (deref (%assume (or Atom Agent TRef) (get ns :busy))) 0) :running
          (any? (fn [i] (> (get i :pending-puts) 0)) (%assume (or Seq nil) outs)) :blocked-on-put
          (or (deref (%assume (or Atom Agent TRef) (get ns :waiting))) (any? (fn [i] (> (get i :pending-takes) 0)) (%assume (or Seq nil) ins))) :blocked-on-take
          :else :running)))

(defn %frun-node-stats-of [fl id view]
  (let [node (%frun-node fl id)
        ns (get (get fl :ns) id)
        ins (?? (get (get view :ins) id) '())
        outs (?? (get (get view :outs) id) '())
        object (deref (%assume (or Atom Agent TRef) (get ns :object)))
        total (if (> (get ns :total) 0) (get ns :total) (%frun-eff fl node :parallel))]
    (hash-map :kind (get node :kind)
              :op (get node :op)
              :state (%frun-node-state-of fl id node ns ins outs)
              :workers (vector (min (%assume (or Number Char) (deref (%assume (or Atom Agent TRef) (get ns :busy)))) (%assume (or Number Char) total)) total)
              :in (if (equals (get node :kind) :source) (deref (%assume (or Atom Agent TRef) (get ns :pulled))) (%frun-sum (fn [i] (get i :out)) ins))
              :out (%frun-sum (fn [i] (get i :in)) outs)
              :dropped (+ (%assume Number (deref (%assume (or Atom Agent TRef) (get ns :dropped)))) (%frun-sum (fn [i] (get i :dropped)) outs)
                          (if (and (some? object) (equals (get object :kind) :pub)) (ch/dropped (%assume Map object)) 0))
              :errors (deref (%assume (or Atom Agent TRef) (get ns :errors)))
              :last-error (deref (%assume (or Atom Agent TRef) (get ns :last-error))))))

(defn flow/%node-stats
  "For flow/inspect: a map from the id of each node of the flattened graph to its live counters: :kind, :op, :state (:idle :running :blocked-on-put :blocked-on-take :done :failed), :workers [busy total], :in and :out (items taken and put since the start), :dropped, :errors (counting attempts that were retried) and :last-error, nil or {:at ms :message :item :attempt}."
  [fl]
  (%frun-flow "flow/%node-stats" fl)
  (let [view (%frun-edge-view fl)]
    (reduce (fn [m id] (assoc m id (%frun-node-stats-of fl id view))) {} (%assume (or Seq nil) (get (get fl :flat) :order)))))

(defn flow/%edge-stats
  "For flow/inspect: a vector with an entry for each edge of the flattened graph, in the order of the renderers (consumer order, then input position): :from, :port, :to, :into, :buffer and :overflow as written on the edge, and the channel's :depth, :cap, :pending-puts, :pending-takes, :closed, :error, :in, :out and :dropped."
  [fl] :returns Any
  (%frun-flow "flow/%edge-stats" fl)
  (%flow-vec
   (map (fn [e]
          (let [i (chan-info (%assume Chan (%frun-edge-chan fl e)))]
            (hash-map :from (get e :from) :port (get e :port) :to (get e :to) :into (get e :into)
                      :buffer (get e :buffer) :overflow (get e :overflow)
                      :depth (get i :count) :cap (get i :capacity)
                      :pending-puts (get i :pending-puts) :pending-takes (get i :pending-takes)
                      :closed (get i :closed?) :error (get i :error)
                      :in (get i :in) :out (get i :out) :dropped (get i :dropped))))
        (%assume (or Seq nil) (get fl :edges)))))

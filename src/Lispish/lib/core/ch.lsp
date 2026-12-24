(needs async binding control collections sequences errors channels flow)

; The eager stages. (ch/map f :parallel 4 in) starts the stage on the channels now, and gives its output channel. The
; channel is the last argument so that a ->> chain reads in order, the options are keyword pairs before it, and the stage
; owns its input: the output closes when the input has closed and drained, and closing the output (or an error) closes
; the input, so that the producers upstream stop. A stage that fails closes its output with the error.

; ---- reading the arguments

(define %ch-overflows #{:block :slide :drop})

(define (%ch-fail who detail)
  (raise-error (str "ch/" who ": " detail)))

; The option pairs of a list, as a map; the keywords must be in allowed.
(define (%ch-pairs who allowed xs)
  (cond (empty? xs) {}
        (empty? (rest xs)) (%ch-fail who (str "option " (pr-str (first xs)) " has no value"))
        (not (keyword? (first xs))) (%ch-fail who (str "expected an option keyword, got " (pr-str (first xs))))
        (not (some (lambda (k) (equals k (first xs))) allowed)) (%unknown-option (str "ch/" who) (first xs) allowed nil)
        :else (assoc (%ch-pairs who allowed (rest (rest xs))) (first xs) (second xs))))

(define (%ch-check-options who opts)
  (let (n (get opts :parallel) buffer (get opts :buffer) retry (get opts :retry) on-error (get opts :on-error)
        overflow (get opts :overflow) backoff (get opts :backoff) timeout (get opts :timeout))
    (when (and (has? opts :parallel) (not (and (integer? n) (pos? n))))
      (%ch-fail who ":parallel needs an integer of 1 or more"))
    (when (and (has? opts :buffer) (not (and (integer? buffer) (not (neg? buffer)))))
      (%ch-fail who ":buffer needs an integer of 0 or more"))
    (when (and (has? opts :overflow) (not (has? %ch-overflows overflow)))
      (%ch-fail who ":overflow is :block, :slide or :drop"))
    (when (and (has? opts :overflow) (not (equals overflow :block)) (zero? (or buffer 0)))
      (%ch-fail who (str ":overflow " overflow " needs a :buffer of at least 1")))
    (when (and (has? opts :retry) (not (and (integer? retry) (not (neg? retry)))))
      (%ch-fail who ":retry needs an integer of 0 or more"))
    (when (and (has? opts :backoff) (not (or (number? backoff) (hash-map? backoff))))
      (%ch-fail who ":backoff is a number of milliseconds, or {:initial :factor :max}"))
    (when (and (has? opts :timeout) (not (and (integer? timeout) (pos? timeout))))
      (%ch-fail who ":timeout needs a number of milliseconds above 0"))
    (when (and (has? opts :on-error) (not (has? #{:fail-flow :skip} on-error)))
      (%ch-fail who (if (equals on-error :dead-letter)
                        ":on-error :dead-letter needs a flow, which has a place for dead letters"
                        ":on-error is :fail-flow or :skip")))
    opts))

(define (%ch-channel who x)
  (unless (chan? x) (%ch-fail who (str "expected a channel, got " (pr-str x))))
  x)

; (%ch-args who allowed positional-count args) splits (positional... option pairs... channel) into a map of :args, :opts
; and :in. The allowed options are those the stage's table entry names.
(define (%ch-args who allowed n args)
  (let (items (apply vector args))
    (when (< (count items) (+ n 1))
      (%ch-fail who (str "needs " n " argument(s), options and a channel at the end")))
    (let (in (%ch-channel who (nth (- (count items) 1) items)))
      (hash-map :args (take n args)
                :opts (%ch-check-options who (%ch-pairs who allowed (take (- (count items) n 1) (drop n args))))
                :in in))))

(define (%ch-allowed op) (get (flow/stage op) :opts))

; ---- the output channel, and calling the function

(define (%ch-out opts)
  (let (buffer (or (get opts :buffer) 0)
        overflow (or (get opts :overflow) :block))
    (cond (zero? buffer) (chan)
          (equals overflow :block) (chan buffer)
          :else (chan buffer overflow))))

(define (%ch-task? x) (instance? (typeof System.Threading.Tasks.Task) x))

; The wait before the nth retry, in ms.
(define (%ch-backoff-ms backoff attempt)
  (cond (nil? backoff) 0
        (number? backoff) backoff
        :else (let (initial (or (get backoff :initial) 0) factor (or (get backoff :factor) 2) top (get backoff :max)
                    ms (* initial (apply * (map (lambda (i) factor) (range attempt)))))
                (if top (min top ms) ms))))

; Calls (f x), awaiting a task, and retrying a failure as the options say. Gives the result, or throws the last failure.
(define-async (%ch-invoke f x opts)
  (let (retries (or (get opts :retry) 0)
        attempt (atom 0)
        failure (atom nil)
        result (atom nil)
        done (atom false))
    (while (not (deref done))
           (reset! failure nil)
           (try
             (let (r (f x))
               (reset! result (if (%ch-task? r) (await r) r)))
             (catch System.Exception e (reset! failure e)))
           (cond (nil? (deref failure)) (reset! done true)
                 (< (deref attempt) retries)
                 (let (ms (%ch-backoff-ms (get opts :backoff) (deref attempt)))
                   (swap! attempt inc)
                   (when (pos? ms) (<! (timeout ms))))
                 :else (throw (deref failure))))
    (deref result)))

; The work of one item: a vector of the items to emit. A :drop-if item gives none, and a failure that retries could not
; clear gives none under :on-error :skip and is thrown otherwise.
(define (%ch-work f shape opts)
  (let (drop-if (get opts :drop-if) skip? (equals (get opts :on-error) :skip))
    (async-lambda (x)
      (let (failure (atom nil) result (atom '()))
        (try
          (unless (and drop-if (let (d (drop-if x)) (if (%ch-task? d) (await d) d)))
            (reset! result (shape x (await (%ch-invoke f x opts)))))
          (catch System.Exception e (reset! failure e)))
        (cond (nil? (deref failure)) (deref result)
              skip? '()
              :else (throw (deref failure)))))))

; ---- the workers

(define (%ch-some items) (filter (lambda (v) (not (nil? v))) items))

; Starts n workers that each take an item, work on it and put what it gives, in completion order. The output is closed
; when the workers have finished, or with the error of the first one that failed.
(define (%ch-run-unordered work n in out)
  (let (stopped (atom false)
        remaining (atom n)
        stop! (lambda () (reset! stopped true) (close! in))
        fail! (lambda (e) (close! out e) (reset! stopped true) (close! in)))
    (dotimes (i n)
      (go (let (going (atom true))
            (try
              (while (and (deref going) (not (deref stopped)))
                     (let (x (<! in))
                       (if (nil? x)
                           (reset! going false)
                           (doseq (r (await (work x)))
                             (when (deref going)
                               (unless (>! out r) (reset! going false) (stop!)))))))
              (catch System.Exception e (fail! e)))
            (when (zero? (swap! remaining dec)) (close! out)))))
    out))

; Starts n workers, and keeps the order of the input: the items go in order to workers, each with a slot of one for its
; result, and the slots are read in order. An item that failed fails the output when its turn comes, after the results
; before it.
(define (%ch-run-ordered work n in out)
  (let (jobs (chan n)
        slots (chan n)
        stopped (atom false)
        source-error (atom nil)
        stop! (lambda () (reset! stopped true) (close! in) (close! jobs) (close! slots))
        fail! (lambda (e) (close! out e) (stop!)))
    (go (let (going (atom true))
          (try
            (while (deref going)
                   (let (x (<! in))
                     (if (nil? x)
                         (reset! going false)
                         (let (slot (chan 1))
                           (unless (and (>! slots slot) (>! jobs (vector x slot)))
                             (reset! going false))))))
            (catch System.Exception e (reset! source-error e)))
          (close! jobs)
          (close! slots)))
    (dotimes (i n)
      (go (let (going (atom true))
            (while (deref going)
                   (let (job (<! jobs))
                     (if (nil? job)
                         (reset! going false)
                         (let (slot (nth 1 job))
                           (try
                             (if (deref stopped)
                                 (>! slot (vector))
                                 (>! slot (apply vector (await (work (nth 0 job))))))
                             (catch System.Exception e (close! slot e)))
                           (close! slot))))))))
    (go (let (going (atom true))
          (try
            (while (deref going)
                   (let (slot (<! slots))
                     (if (nil? slot)
                         (reset! going false)
                         (doseq (r (<! slot))
                           (when (deref going)
                             (unless (>! out r) (reset! going false) (stop!)))))))
            (catch System.Exception e (fail! e) (reset! source-error nil)))
          (if (deref source-error) (fail! (deref source-error)) (close! out))))
    out))

(define (%ch-stage who op shape f args)
  (let (parsed (%ch-args who (%ch-allowed op) 1 (cons f args))
        opts (get parsed :opts)
        n (or (get opts :parallel) 1)
        work (%ch-work f shape opts)
        out (%ch-out opts))
    (if (and (> n 1) (not (equals (get opts :ordered) false)))
        (%ch-run-ordered work n (get parsed :in) out)
        (%ch-run-unordered work n (get parsed :in) out))))

(define (ch/map f & args)
  "(ch/map f option... in) applies f to each item of the channel in, and gives the output channel of the results. A nil result gives no item, and a function that gives a task is awaited. Options: :parallel n workers, :ordered false for completion order (the default keeps input order), :buffer n, :overflow :slide or :drop, :drop-if pred, :retry n, :backoff ms, :on-error :skip."
  (check-arg f (%function? f) "a function")
  (%ch-stage "map" :map (lambda (x r) (if (nil? r) '() (list r))) f args))

(define (ch/filter pred & args)
  "(ch/filter pred option... in) gives the output channel of the items of in for which pred is true. It takes the options of ch/map."
  (check-arg pred (%function? pred) "a function")
  (%ch-stage "filter" :filter (lambda (x r) (if r (list x) '())) pred args))

(define (ch/mapcat f & args)
  "(ch/mapcat f option... in) gives the output channel of the items of each sequence (f item), in order. It takes the options of ch/map."
  (check-arg f (%function? f) "a function")
  (%ch-stage "mapcat" :mapcat (lambda (x r) (%ch-some (or r '()))) f args))

(define (ch/distinct & args)
  "(ch/distinct option... in) gives the output channel of the items of in, each the first time it is seen. :by key-fn compares (key-fn item). It remembers every key it has seen. It takes :buffer and :overflow."
  (let (parsed (%ch-args "distinct" (%ch-allowed :distinct) 0 args)
        by (get (get parsed :opts) :by)
        seen (atom #{}))
    (%ch-run-unordered
     (async-lambda (x)
       (let (k (if by (by x) x))
         (if (has? (deref seen) k)
             '()
             (do (swap! seen conj k) (list x)))))
     1 (get parsed :in) (%ch-out (get parsed :opts)))))

; ---- batch

; Puts a batch of the items collected (newest first) on out; false if out is closed.
(define-async (%ch-flush out items)
  (if (empty? items) true (await (chan-put out (apply vector (reverse items))))))

(define (ch/batch size & args)
  "(ch/batch n option... in) gives the output channel of vectors of n items of in, and the rest when in closes. :timeout ms emits a partial batch that long after its first item. It takes :buffer and :overflow."
  (let (parsed (%ch-args "batch" (%ch-allowed :batch) 1 (cons size args))
        opts (get parsed :opts)
        in (get parsed :in)
        ms (get opts :timeout)
        out (%ch-out opts))
    (unless (and (integer? size) (pos? size)) (%ch-fail "batch" "the size needs an integer of 1 or more"))
    (go (let (items (atom '()) n (atom 0) timer (atom nil) going (atom true) failure (atom nil)
              take! (lambda ()
                      (let (batch (deref items))
                        (reset! items '()) (reset! n 0) (reset! timer nil)
                        batch))
              emit! (async-lambda (batch)
                      (unless (await (%ch-flush out batch)) (reset! going false) (close! in))))
          (try
            (while (deref going)
                   (let (r (if (deref timer)
                               (await (alts (list in (deref timer))))
                               (list (<! in) in))
                         v (nth 0 r))
                     (cond (nil? v)
                           (do (when (equals (nth 1 r) in) (reset! going false))
                             (await (emit! (take!))))
                           :else
                           (do (when (and ms (nil? (deref timer))) (reset! timer (timeout ms)))
                             (swap! items (lambda (xs) (cons v xs)))
                             (swap! n inc)
                             (when (>= (deref n) size) (await (emit! (take!))))))))
            (catch System.Exception e (reset! failure e)))
          (when (deref failure) (await (%ch-flush out (deref items))))
          (if (deref failure) (do (close! out (deref failure)) (close! in)) (close! out))))
    out))

; ---- merge, split, take

; The leading option pairs of the arguments, and the arguments after them.
(define (%ch-leading who allowed args)
  (if (and (not (empty? args)) (keyword? (first args)))
      (let (more (%ch-leading who allowed (drop 2 args)))
        (%ch-pairs who allowed (take 2 args))
        (hash-map :opts (assoc (get more :opts) (first args) (second args)) :rest (get more :rest)))
      (hash-map :opts {} :rest args)))

(define (ch/merge & args)
  "(ch/merge option... in...) gives one channel of the items of every input channel as they arrive, closed when all the inputs have closed. Unlike the other stages its options come first and then the channels. It takes :buffer and :overflow."
  (let (parsed (%ch-leading "merge" (%ch-allowed :merge) args)
        opts (%ch-check-options "merge" (get parsed :opts))
        ins (get parsed :rest)
        out (%ch-out opts)
        remaining (atom (count ins))
        stop! (lambda () (doseq (c ins) (close! c))))
    (when (empty? ins) (%ch-fail "merge" "needs at least one channel"))
    (doseq (c ins) (%ch-channel "merge" c))
    (doseq (c ins)
      (go (let (going (atom true))
            (try
              (while (deref going)
                     (let (x (<! c))
                       (if (nil? x)
                           (reset! going false)
                           (unless (>! out x) (reset! going false) (stop!)))))
              (catch System.Exception e (close! out e) (stop!)))
            (when (zero? (swap! remaining dec)) (close! out)))))
    out))

(define (%ch-check-ports ports)
  (unless (and (or (vector? ports) (list? ports)) (not (empty? ports)) (every? keyword? ports))
    (%ch-fail "split" "needs :ports, a vector of keywords"))
  ports)

(define (ch/split classify & args)
  "(ch/split classify :ports #(:a :b) option... in) sends each item of in to the port (classify item) names, and gives a map from each port to its channel. Each port channel closes when in has. Closing a port drops the items for that port, which chan-info counts in its :dropped, and the split carries on; it closes in once every port is closed. It takes :buffer and :overflow."
  (let (parsed (%ch-args "split" (%ch-allowed :split) 1 (cons classify args))
        opts (get parsed :opts)
        in (get parsed :in)
        ports (%ch-check-ports (get opts :ports))
        outs (reduce (lambda (m port) (assoc m port (%ch-out opts))) {} ports)
        close-all! (lambda (e) (doseq (port ports) (if e (close! (get outs port) e) (close! (get outs port)))))
        work (%ch-work classify (lambda (x r) (list r)) opts))
    (go (let (going (atom true) failure (atom nil))
          (try
            (while (deref going)
                   (let (x (<! in))
                     (if (nil? x)
                         (reset! going false)
                         (let (classes (await (work x)))
                           (unless (empty? classes)
                             (let (port (first classes) target (get outs port))
                               (when (nil? target)
                                 (throw (new System.InvalidOperationException (str "ch/split: classify gave " (pr-str port) ", which is not one of the ports " (pr-str ports)))))
                               ; A closed port loses only its own items. The split ends once every port is closed.
                               (unless (>! target x)
                                 (chan-drop! target)
                                 (when (every? (lambda (p) (get (chan-info (get outs p)) :closed?)) ports)
                                   (reset! going false)
                                   (close! in)))))))))
            (catch System.Exception e (reset! failure e) (close! in)))
          (close-all! (deref failure))))
    outs))

(define (ch/take n & args)
  "(ch/take n option... in) gives the output channel of the first n items of in, then closes it and closes in. It takes :buffer and :overflow."
  (let (parsed (%ch-args "take" '(:buffer :overflow) 1 (cons n args))
        in (get parsed :in)
        out (%ch-out (get parsed :opts)))
    (unless (and (integer? n) (not (neg? n))) (%ch-fail "take" "needs a count of 0 or more"))
    (go (let (left (atom n) failure (atom nil))
          (try
            (while (pos? (deref left))
                   (let (x (<! in))
                     (if (or (nil? x) (not (>! out x)))
                         (reset! left 0)
                         (swap! left dec))))
            (catch System.Exception e (reset! failure e)))
          (close! in)
          (if (deref failure) (close! out (deref failure)) (close! out))))
    out))

; ---- pipe, each, sink

; Puts each item of in on to, until in closes, and then closes to if close? says so. An error of in closes to with it, and
; is thrown; a closed to closes in.
(define-async (%ch-pump to in close?)
  (let (going (atom true) failure (atom nil))
    (try
      (while (deref going)
             (let (x (<! in))
               (if (nil? x)
                   (reset! going false)
                   (unless (>! to x) (reset! going false) (close! in)))))
      (catch System.Exception e (reset! failure e)))
    (when close?
      (if (deref failure) (close! to (deref failure)) (close! to)))
    (when (deref failure) (throw (deref failure)))
    nil))

(define (ch/pipe to & args)
  "(ch/pipe to in) puts each item of in on the channel to, and gives to. To is closed when in closes, unless :close-sink false is given first. An error of in closes to with it."
  (let (parsed (%ch-args "pipe" '(:close-sink) 1 (cons to args))
        close? (not (equals (get (get parsed :opts) :close-sink) false)))
    (%ch-channel "pipe" to)
    (go (try (await (%ch-pump to (get parsed :in) close?)) (catch System.Exception e nil)))
    to))

(define (%ch-each f opts in)
  (let (out (chan))
    (%ch-run-unordered (%ch-work f (lambda (x r) '()) opts) (or (get opts :parallel) 1) in out)
    (go (<! out) nil)))

(define (ch/each f & args)
  "(ch/each f option... in) calls (f item) for each item of in, and gives a task that completes once in has closed and drained, or throws the first error. A function that gives a task is awaited. Options: :parallel n, :drop-if pred, :retry n, :backoff ms, :on-error :skip."
  (check-arg f (%function? f) "a function")
  (let (parsed (%ch-args "each" (%ch-allowed :each) 1 (cons f args)))
    (%watch "ch/each" (%ch-each f (get parsed :opts) (get parsed :in)))))

(define (ch/sink x & args)
  "(ch/sink x option... in) puts each item of in on the channel x, or calls the function x on it, and gives a task that completes once in has closed and drained. :close-sink true closes the channel x after. A function also takes :parallel, :retry, :backoff and :on-error."
  (let (parsed (%ch-args "sink" (%ch-allowed :sink) 1 (cons x args))
        opts (get parsed :opts))
    (%watch "ch/sink"
            (if (chan? x)
                (%ch-pump x (get parsed :in) (equals (get opts :close-sink) true))
                (%ch-each x opts (get parsed :in))))))

; ---- collecting

(define-async (%ch-fold f init in)
  (let (acc (atom init) going (atom true))
    (try
      (while (deref going)
             (let (x (<! in))
               (if (nil? x)
                   (reset! going false)
                   (let (r (f (deref acc) x))
                     (reset! acc (if (%ch-task? r) (await r) r))))))
      (finally (close! in)))
    (deref acc)))

(define (ch/reduce f init in)
  "(ch/reduce f init in) gives a task for the result of (f result item) over the items of in, from init, once in has closed. A closed-with-error in throws it."
  (check-arg f (%function? f) "a function")
  (%ch-fold f init (%ch-channel "reduce" in)))

(define-async (%ch-into coll in)
  (let (items (reverse (await (%ch-fold (lambda (acc x) (cons x acc)) '() in))))
    (cond (vector? coll) (apply vector (concat coll items))
          (list? coll) (apply list (concat coll items))
          :else (reduce conj coll items))))

(define (ch/into coll in)
  "(ch/into coll in) gives a task for coll with every item of in added, in the order they came, once in has closed. A vector stays a vector, a list a list, and a set or map is added to."
  (%ch-into coll (%ch-channel "into" in)))

; ---- the stage table: what a later interpreter calls for an op, with the node's arguments, options and input channel

(flow/stage-run! :map ch/map)
(flow/stage-run! :filter ch/filter)
(flow/stage-run! :mapcat ch/mapcat)
(flow/stage-run! :batch ch/batch)
(flow/stage-run! :distinct ch/distinct)
(flow/stage-run! :each ch/each)
(flow/stage-run! :split ch/split)
(flow/stage-run! :merge ch/merge)
(flow/stage-run! :sink ch/sink)

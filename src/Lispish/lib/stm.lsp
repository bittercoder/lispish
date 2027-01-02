; A queue and a semaphore made of trefs, which wait by retry. So they can be used together with each other, and with
; other trefs, in one transaction.
(module lispish.stm (export Queue queue queue-of queue? put! take! size semaphore semaphore? acquire! release! available with-permit))

; The items are those to take next, then those put since, the newest first.
(deftype QueueState {:front (Seq Any) :back (Seq Any) :n Integer})
(deftype Queue %Queue)
(deftype %Items (TRef QueueState))
(defrecord counting-semaphore [(free :type (TRef Integer)) (limit :type Integer)])

(defn %count? [x] :returns Boolean
  (and (integer? x) (> x 0)))

(defn %empty-queue [limit witness] :returns Any
  (%queue (tref {:front () :back () :n 0}) limit witness))

(defn queue
  "Makes a first-in, first-out queue of anything. With a limit, put! waits while it holds that many."
  [&optional limit] :returns (Queue Any)
  (check-arg limit (or (nil? limit) (%count? limit)) "a whole number above 0, or nothing for no limit"
             :hint "Give the most it should hold, as in (queue 10), or leave it out.")
  (expect (Queue Any) (%empty-queue limit nil)))

(defn %queue-of [witness &optional limit] :returns Any
  (unless (or (nil? limit) (%count? limit))
    (raise-error (str "queue-of: the limit must be a whole number above 0, but was " (pr-str limit)) :title "Bad limit"
                 :label "this queue cannot be made"
                 :hint "Give the most it should hold, as in (queue-of String 10), or leave it out."))
  (%empty-queue limit witness))

(defmacro queue-of [type & limit]
  "Makes a first-in, first-out queue that holds only values of the type. With a limit, put! waits while it holds that
  many."
  (declare (shape (:type type) &optional limit (:example (queue-of String 10))))
  `(%queue-of (fn [(item# :type ~type)] nil) ~@limit))

(defn queue?
  "True if x is a queue."
  [x] :returns Boolean
  (%assume Boolean (%queue? x)))

(defn put!
  "Adds item to the end of the queue, waiting while the queue is full. Call it inside dosync to make it one with other
  changes."
  [queue item] :returns nil
  (check-arg queue (%queue? queue) "a queue, made by queue"
             :hint "Make one first, as in (def jobs (queue)), and pass that.")
  (let [held (expect (or (Vector Any) nil) (%queue-admit queue item))]
    (when (nil? held)
      (raise-error (str "put!: this queue holds " (%queue-item-type queue) ", but was given " (pr-str item))
                   :title "Wrong item" :label "the queue does not take this"
                   :hint "Put a value of the queue's type, or make the queue for another type with queue-of."))
    (%put queue (first held))))

(defn %put [queue item] :returns nil
  (dosync
    (let [items (expect %Items (%queue-items queue))
          limit (expect (or Integer nil) (%queue-limit queue))
          {:keys [front back n]} (expect QueueState @items)]
      (when (and (some? limit) (>= n limit))
        (retry))
      (reset! items {:front front :back (cons item back) :n (inc n)})
      nil)))

(defn take!
  "Removes the oldest item from the queue and returns it, waiting while the queue is empty. Call it inside dosync to make
  it one with other changes."
  [queue] :returns Any
  (check-arg queue (%queue? queue) "a queue, made by queue"
             :hint "Make one first, as in (def jobs (queue)), and pass that.")
  (dosync
    (let [items (expect %Items (%queue-items queue))
          {:keys [front back n]} (expect QueueState @items)]
      (when (= n 0)
        (retry))
      ; Turned round only when front runs out, so that each item is moved once.
      (let [ready (if (empty? front)
                      (reverse back)
                      front)]
        (reset! items {:front (rest ready) :back (if (empty? front) () back) :n (dec n)})
        (first ready)))))

(defn size
  "How many items the queue holds."
  [queue] :returns Integer
  (check-arg queue (%queue? queue) "a queue, made by queue"
             :hint "Make one first, as in (def jobs (queue)), and pass that.")
  (:n (expect QueueState @(expect %Items (%queue-items queue)))))

(defn semaphore
  "Makes a semaphore with that many permits, to limit how much runs at once."
  [permits] :returns counting-semaphore
  (check-arg permits (%count? permits) "a whole number above 0"
             :hint "Give how many may hold a permit at once, as in (semaphore 3).")
  (counting-semaphore (tref permits) (expect Integer permits)))

(defn semaphore?
  "True if x is a semaphore."
  [x] :returns Boolean
  (counting-semaphore? x))

(defn acquire!
  "Takes a permit, waiting while there are none. Give it back with release!, or use with-permit."
  [semaphore] :returns nil
  (check-arg semaphore (counting-semaphore? semaphore) "a semaphore, made by semaphore"
             :hint "Make one first, as in (def permits (semaphore 3)), and pass that.")
  (dosync
    (let [free (:free semaphore)]
      (when (= @free 0)
        (retry))
      (swap! free dec)
      nil)))

(defn release!
  "Gives a permit back."
  [semaphore] :returns nil
  (check-arg semaphore (counting-semaphore? semaphore) "a semaphore, made by semaphore"
             :hint "Make one first, as in (def permits (semaphore 3)), and pass that.")
  (dosync
    (let [free (:free semaphore)]
      (when (>= @free (:limit semaphore))
        (raise-error "release!: every permit has already been given back" :title "Too many releases"
                     :label "no permit is out"
                     :hint "Call release! once for each acquire!, or use with-permit, which does that."))
      (swap! free inc)
      nil)))

(defn available
  "How many permits of the semaphore are free."
  [semaphore] :returns Integer
  (check-arg semaphore (counting-semaphore? semaphore) "a semaphore, made by semaphore"
             :hint "Make one first, as in (def permits (semaphore 3)), and pass that.")
  (expect Integer @(:free semaphore)))

(defn-async %with-permit [semaphore body] :returns Any
  (when (not (counting-semaphore? semaphore))
    (raise-error (str "with-permit: expected a semaphore, got " (pr-str semaphore)) :title "Not a semaphore"
                 :label "this needs a semaphore, made by semaphore"
                 :hint "Make one first, as in (def permits (semaphore 3)), and pass that."))
  (await (dosync-async (acquire! semaphore)))
  (try (await (body))
    (finally (release! semaphore))))

(defmacro with-permit [semaphore & body]
  "Runs the body while holding a permit of the semaphore, and gives the permit back however the body ends. It waits for
  the permit with await, so use it where await is allowed."
  (when (empty? body)
    (raise-error "with-permit: there is nothing to run" :title "Missing body" :label "this holds a permit for nothing"
                 :hint "Write what to run after the semaphore, as in (with-permit permits (fetch url))."))
  `(await (%with-permit ~semaphore (fn-async [] "%helper" nil ~@body))))

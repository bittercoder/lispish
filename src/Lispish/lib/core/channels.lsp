(needs async binding control collections)

; (<! ch) waits for the next value of a channel, which is nil once it is closed and drained. It awaits, so it is used
; where await is: at the top level, in an async function, a go block or a process.
(defmacro <! [ch]
  "Waits for the next value of the channel: (await (chan-take ch))."
  `(await (%<! ~ch)))

; (>! ch value) waits until a channel accepts a value, and is true, or false if the channel is closed.
(defmacro >! [ch value]
  "Waits until the channel accepts the value: (await (chan-put ch value))."
  `(await (%>! ~ch ~value)))

; (go body...) starts the body as an async function, and gives its task. The body can await.
(defmacro go [& body]
  "Starts the body as an async function and gives its task. The body can use await, <! and >!."
  (when (empty? body)
    (%syntax-error nil "Missing body" "go: needs a body" "this go has nothing to run"
                   "Write what it should run, as in (go (>! out 1))."))
  `(%watch "go" ((fn-async [] "%helper" nil ~@body))))

; (onto-chan! ch coll [:keep-open]) puts each item of coll on the channel, waiting for room, and closes it when done unless
; :keep-open is given. It gives a task, which is true once the items have all been put, and false if the channel was closed.
(defn onto-chan!
  "Puts each item of coll on the channel, and closes it when done unless :keep-open is given. Gives a task for whether every item was accepted. An error from coll closes the channel with it."
  [ch coll & options] :returns System.Threading.Tasks.Task
  (check-arg ch (chan? ch) "a channel")
  (check-arg coll (%seqable? coll) "a collection")
  (doseq [option options]
    (unless (equals option :keep-open) (%unknown-option "onto-chan!" option (list :keep-open) nil)))
  (%outside-transaction "onto-chan!")
  (%assume System.Threading.Tasks.Task (%onto-chan ch coll (not (empty? options)))))

(defn-async %onto-chan [(ch :type Chan) coll keep-open?] :returns Boolean
  (%assume Boolean
           (let [accepted (atom true)]
             (try
               (doseq [x coll]
                 (when (deref accepted)
                   (reset! accepted (await (chan-put ch x)))))
               ; The takers are told, or what they have would pass for everything.
               (catch System.Exception e
                 (unless keep-open? (close! ch e))
                 (throw e))
               (finally
                 (unless keep-open? (close! ch))))
             (deref accepted))))

; (to-chan coll) makes a channel that gives the items of coll, and then closes.
(defn to-chan
  "Makes a channel that gives the items of coll in turn and then closes."
  [coll]
  (check-arg coll (%seqable? coll) "a collection")
  (%outside-transaction "to-chan")
  (let [ch (chan 1)]
    (onto-chan! ch coll)
    ch))

; (doseq-chan [x ch] body...) evaluates the body for each value taken from ch, until it is closed. It awaits.
(defmacro doseq-chan [[x ch] & body]
  "Evaluates the body for each value taken from the channel, with x bound to it, until the channel is closed. It awaits."
  (declare (shape [(:name x) (:outside ch)] & forms
                  (:example (doseq-chan [x in] (println x)))))
  `(let [source# ~ch
         loop# (fn-async []
                 (let [~x (<! source#)]
                   (unless (nil? ~x)
                     ~@body
                     (await (loop#)))))]
     (await (loop#))))

; The operation a select clause tests, as a form that gives what alts takes: (<! ch) and a bare channel take from it, and
; (>! ch value) puts to it as a (channel value) pair.
(defn %select-operation [test] :returns Any
  (cond (and (list? test) (equals (first test) '>!)) `(vector ~(nth 1 test) ~(nth 2 test))
        (and (list? test) (equals (first test) '<!)) (nth 1 test)
        true test))

(defn %select-default? [(clause :type (or Seq nil))] :returns Boolean
  (equals (first clause) :default))

; The code for a clause's body, with the clause's binding naming the value, and the channel if it is a [value channel] pair.
(defn %select-body [binding result body] :returns Any
  (let [written (%binding-list binding "select")
        names (if (list? written) written (list written))]
    `(let [~(first names) (nth 1 ~result)
           ~@(if (> (count names) 1) `(~(second names) (nth 2 ~result)) '())]
       ~@body)))

; A clause is (test binding body...), or (:default body...). What is not is shown with the shape.
(defn %select-fail [part label] :returns Any
  (%syntax-error part "Bad clause" (str "select: a clause is (test binding body...), and " label) label
                 "Write each clause in its own parentheses, as in (select ((<! in) x x) ((>! out 1) sent sent) (:default nil))."))

(defn %select-named? [binding] :returns Boolean
  (let [written (%binding-list binding "select")]
    (or (symbol? written)
        (and (list? written) (= (count written) 2) (symbol? (first written)) (symbol? (second written))))))

(defn %select-check [clause] :returns Any
  (cond (not (and (list? clause) (not (empty? clause)))) (%select-fail clause "this is not a clause")
        (equals (first clause) :priority) (%select-fail clause ":priority goes before the clauses")
        (%select-default? clause) nil
        (or (equals (first clause) '<!) (equals (first clause) '>!))
        (%select-fail clause "this is an operation, not a clause around one")
        (< (count clause) 2) (%select-fail clause "this has no name for the value")
        (and (list? (first clause)) (equals (first (expect (or Seq nil) (first clause))) '>!) (not (= (count (expect (or Seq nil) (first clause))) 3)))
        (%select-fail (first clause) ">! takes a channel and a value")
        (and (list? (first clause)) (equals (first (expect (or Seq nil) (first clause))) '<!) (not (= (count (expect (or Seq nil) (first clause))) 2)))
        (%select-fail (first clause) "<! takes a channel")
        (not (%select-named? (second clause)))
        (%select-fail (second clause) "this is not a name for the value, or [value channel]")
        :else nil))

; (select clause...) waits for the first of several channel operations, and gives the result of its clause. A clause is
; (test binding body...), where the test is (<! ch) or a channel expression to take from, or (>! ch value) to put, and the binding is a
; symbol for the value (the value taken, or true or false for a put), or [value channel] to name the channel as well. A clause
; (:default body...) is used if no other is ready at once, and a first argument :priority prefers the clauses in order
; rather than a random ready one. It awaits.
(defmacro select [& forms]
  "Waits for the first of several channel operations and gives the result of its clause. A clause is (test binding body...): the test is (<! ch), a channel to take from, or (>! ch value) to put, and the binding names the value, or is [value channel] to name the channel too. (:default body...) is used if nothing is ready at once, and a first argument :priority prefers earlier clauses. It awaits."
  (let [priority? (equals (first forms) :priority)
        clauses (if priority? (rest forms) forms)
        _ (doseq [c clauses] (%select-check c))
        default (first (filter %select-default? clauses))
        operations (filter (fn [(c :type (or Seq nil))] (not (%select-default? c))) clauses)
        defaults (filter %select-default? clauses)
        result (gensym "select")
        chosen (gensym "chosen")]
    (when (> (count defaults) 1)
      (%select-fail (second defaults) "there is one :default at most"))
    `(let [~result (await (%alts (list ~@(map (fn [c] (%select-operation (first c))) operations))
                                 ~@(if priority? '(:priority true) '())
                                 ~@(if (some? default) '(:default nil) '())))
           ~chosen (nth 0 ~result)]
       (cond
        ~@(apply concat (map (fn [i (c :type (or Seq nil))] `((equals ~chosen ~i) ~(%select-body (second c) result (rest (rest c))))) (range (count operations)) (expect (Seq (or Seq nil)) operations)))
        true ~(if (some? default) `(do ~@(rest (expect (or Seq nil) default))) `(throw (new System.InvalidOperationException "select: no clause was chosen")))))))

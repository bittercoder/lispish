; What goes with dosync, which is a special form of its own.

(defn %after-clause? [(form :type Any)] :returns Boolean
  (and (list? form) (not (empty? form)) (symbol? (first form)) (equals (str (first form)) "after")))

(defmacro or-else [branch other & more]
  "Gives the value of the first branch that doesn't call retry. What a branch that retries changed or sent is dropped. If
every branch retries, the transaction waits until something that any of them read changes. An (after milliseconds body...)
as the last branch runs if it is still waiting after that long."
  (let [all (concat (list branch other) more)
        timed? (%after-clause? (last all))
        branches (if timed? (take (- (count all) 1) all) all)
        thunks (map (fn [each] `(fn [] "%helper" nil ~each)) branches)]
    (doseq [each branches]
      (when (%after-clause? each)
        (%syntax-error each "Time limit out of place" "or-else: after has to be the last branch"
                       "branches after this would never be tried"
                       "Move it to the end, as in (or-else (take-one a) (after 1000 :none)).")))
    (if timed?
        (let [clause (expect (Seq Any) (last all))]
          (when (< (count clause) 2)
            (%syntax-error clause "Missing timeout" "or-else: after expects (after milliseconds body...)"
                           "this after says nothing of how long to wait"
                           "Give the milliseconds and what to do then, as in (after 1000 :none)."))
          `(%or-else-after ~(second clause) (fn [] "%helper" nil ~@(rest (rest clause))) ~@thunks))
        `(%or-else ~@thunks))))

(defmacro dosync-async [& body]
  "Like dosync, but gives a task for the result. A retry waits without holding a thread, so use it where many processes or
async functions wait on trefs. It takes :isolation :snapshot or :serializable first, as dosync does."
  (when (empty? body)
    (%syntax-error nil "Missing body" "dosync-async: needs a body" "this dosync-async has nothing to run"
                   "Write what it should run, as in (await (dosync-async (swap! total inc)))."))
  `(do (%outside-transaction "dosync-async")
     (%watch "dosync-async"
             (%dosync-until (fn [] "%helper" nil (dosync ~@body)) ~(%dosync-snapshot? "dosync-async" body)))))

(defn-async %dosync-until [body snapshot] :returns Any
  (loop [deadlines nil]
    (let [[changed result later] (%attempt-dosync body deadlines snapshot)]
      (if (some? changed)
          (do (await changed) (recur later))
          result))))

(defmacro after-commit [& body]
  "Runs the body once the transaction that it is in has committed, and not at all if it does not. Use it for what a
transaction that is run again would otherwise do again, such as printing."
  `(%after-commit (fn [] "%helper" nil ~@body)))

; What goes with dosync, which is a special form of its own.

(defmacro or-else [branch other & more]
  "Gives the value of the first branch that doesn't call retry. What a branch that retries changed or sent is dropped. If
every branch retries, the transaction waits until something that any of them read changes."
  `(%or-else ~@(map (fn [each] `(fn [] "%helper" nil ~each)) (concat (list branch other) more))))

(defmacro dosync-async [& body]
  "Like dosync, but gives a task for the result. A retry waits without holding a thread, so use it where many processes or
async functions wait on trefs."
  (when (empty? body)
    (%syntax-error nil "Missing body" "dosync-async: needs a body" "this dosync-async has nothing to run"
                   "Write what it should run, as in (await (dosync-async (swap! total inc)))."))
  `(do (%outside-transaction "dosync-async")
       (%watch "dosync-async" (%dosync-until (fn [] "%helper" nil (dosync ~@body))))))

(defn-async %dosync-until [body]
  (loop [outcome (%attempt-dosync body)]
    (let [changed (%waiting outcome)]
      (if changed
          (do (await changed)
              (recur (%attempt-dosync body)))
          outcome))))

(defmacro after-commit [& body]
  "Runs the body once the transaction that it is in has committed, and not at all if it does not. Use it for what a
transaction that is run again would otherwise do again, such as printing."
  `(%after-commit (fn [] "%helper" nil ~@body)))

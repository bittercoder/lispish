; What goes with dosync, which is a special form of its own.

(defmacro or-else [branch other & more]
  "Gives the value of the first branch that doesn't call retry. What a branch that retries changed or sent is dropped. If
every branch retries, the transaction waits until something that any of them read changes."
  `(%or-else ~@(map (fn [each] `(fn [] "%helper" nil ~each)) (concat (list branch other) more))))

(defmacro after-commit [& body]
  "Runs the body once the transaction that it is in has committed, and not at all if it does not. Use it for what a
transaction that is run again would otherwise do again, such as printing."
  `(%after-commit (fn [] "%helper" nil ~@body)))

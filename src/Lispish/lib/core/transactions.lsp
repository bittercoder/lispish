; What goes with dosync, which is a special form of its own.

(defmacro after-commit [& body]
  "Runs the body once the transaction that it is in has committed, and not at all if it does not. Use it for what a
transaction that is run again would otherwise do again, such as printing."
  `(%after-commit (fn [] "%helper" nil ~@body)))

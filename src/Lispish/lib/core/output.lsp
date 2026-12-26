(needs format-clojure)

(defn print
  "Writes the arguments to the console with a space between each, and nil as nil."
  [& xs]
  (System.Console:Write (%spaced xs)))

;; (doc name) prints the signature of what name is bound to, and what it does if that was written.
(defmacro doc [name]
  "Prints the signature of a name, and what it does if that was written."
  `(println (doc-string '~name)))

(defn println
  "Writes the arguments to the console with a space between each, and nil as nil, then a new line."
  [& xs]
  (System.Console:WriteLine (%spaced xs)))

(defn printf
  "Writes what cj-format would give to the console."
  [control & args]
  (System.Console:Write (apply cj-format control args)))

(needs format-clojure)

(defn print
  "Writes the arguments to the console with a space between each, and nil as nil."
  [& xs]
  (System.Console:Write (%spaced xs)))

;; (doc name) prints the signature of what name is bound to, and what it does if that was written.
(defmacro doc [name]
  "Prints the signature of a name, and what it does if that was written."
  `(println (doc-string '~name)))

;; (signature name) gives how name is called as data: a map for each way of calling it, which has its parameters.
(defmacro signature [name]
  "Gives how a name is called, as a list with a map for each way. Each map has :name, :doc, :parameters, :result, :effect, :knowledge and :reason, and each parameter :name, :kind, :type, :default and :doc."
  (check-arg name (or (symbol? name) (string? name)) "a name, such as map")
  `(%signature '~name))

(defn println
  "Writes the arguments to the console with a space between each, and nil as nil, then a new line."
  [& xs]
  (System.Console:WriteLine (%spaced xs)))

(defn printf
  "Writes what cj-format would give to the console."
  [control & args]
  (System.Console:Write (apply cj-format control args)))

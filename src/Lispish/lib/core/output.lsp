(needs format-clojure)

(defn print
  "Writes the arguments to the console with a space between each, and nil as nil."
  [& xs] :returns nil
  (%assume nil (System.Console:Write (%spaced xs))))

;; (doc name) prints the signature of what name is bound to, and what it does if that was written.
(defmacro doc [name]
  "Prints what is known of a name: a function, macro, type, metadata key or .NET method, or a type that types gave."
  (if (and (list? name) (not (empty? name)) (symbol? (first name)) (not (equals (str (first name)) "quote")))
      `(println (doc-string ~name))
      `(println (doc-string '~name))))

;; (signature name) gives how name is called as data: a map for each way of calling it, which has its parameters.
(defmacro signature [name]
  "Gives how a name is called, as a list with a map for each way. Each map has :name, :doc, :parameters, :result, :effect, :knowledge and :reason, and each parameter :name, :kind, :type, :default and :doc."
  (check-arg name (or (symbol? name) (string? name)) "a name, such as map")
  `(%signature '~name))

;; (effect-of name) says what a function does besides giving a result, and which calls make it so.
(defmacro effect-of [f]
  "Says what a function does besides giving a result, without running it: a map with :effect, which is :pure, :reads, :effects or :unknown, :because, the calls that make it so, and :of, the parameters whose effects it has too."
  (check-arg f (or (symbol? f) (and (list? f) (not (empty? f)) (symbol? (first f)) (equals (str (first f)) "fn")))
             "a function, or its name")
  `(%effect-of '~f))

(defn println
  "Writes the arguments to the console with a space between each, and nil as nil, then a new line."
  [& xs] :returns nil
  (%assume nil (System.Console:WriteLine (%spaced xs))))

(defn printf
  "Writes what cj-format would give to the console."
  [control & args] :returns nil
  (check-arg control (string? control) "a string" :hint "Write the text to format first, as in (printf \"~a items\" count).")
  (%assume nil (System.Console:Write (apply cj-format control args))))

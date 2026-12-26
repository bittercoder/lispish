(defn not
  "True if x is false or nil, and otherwise false."
  [x]
  (if x false true))

; nil? is true only of nil, and not of the empty list. The Common Lisp null, which is true of both, is in the lispish.common-lisp module.
(defn nil?
  "True only of nil."
  [x]
  (equals x nil))

(defn not=
  "True unless all the arguments are equal, as = would say."
  [& args]
  (not (apply = args)))

(defn !=
  "The same as not=, spelled as in C#."
  [& args]
  (apply not= args))

; Whether exactly one of the two is true.
(defn xor
  "True if exactly one of the two is true."
  [a b]
  (if a (not b) (if b true false)))

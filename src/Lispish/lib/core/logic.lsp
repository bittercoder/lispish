; nil? is true only of nil, and not of the empty list.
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

(defn some?
  "True unless x is nil. False is a value, so it gives true for false."
  [x]
  (not (nil? x)))

; Whether exactly one of the two is true.
(defn xor
  "True if exactly one of the two is true."
  [a b]
  (if a (if b false true) (if b true false)))

(needs logic errors)

(defn identity
  "Gives x."
  [x] :returns Any
  x)

; A function that gives x whatever it is called with.
(defn constantly
  "Makes a function that gives x whatever it is called with."
  [x] :returns Function
  (fn [& ignored] x))

; The opposite of a predicate.
(defn complement
  "Makes a function that gives the opposite of what f gives."
  [f] :returns Function
  (check-arg f (%function? f) "a function")
  (fn [& args] (if (apply f args) false true)))

; ((comp f g) x) is (f (g x)).
(defn comp
  "Makes a function from functions: ((comp f g) x) is (f (g x))."
  [& fs] :returns Function
  (%check-each fs f (%function? f) "a function")
  (%comp fs))

(defn %comp [(fs :type (Seq Function))] :returns Function
  (cond (empty? fs) identity
        (empty? (rest fs)) (first fs)
        :else (let [f (first fs)
                    g (%comp (rest fs))]
                (fn [& args] (f (apply g args))))))

; f with its first arguments already given.
(defn partial
  "Makes f with its first arguments already given."
  [f & given] :returns Function
  (check-arg f (%function? f) "a function")
  (fn [& args] (apply f `(~@given ~@args))))

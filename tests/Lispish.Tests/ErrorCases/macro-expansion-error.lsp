(defmacro bad (x) `(+ ,x "a"))
(bad 1)

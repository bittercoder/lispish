(defmacro m (x) (check-arg x (symbol? x) "a name") x)
(m 5)

(defmacro my-unless (c body) (if (symbol? c) `(if ,c nil ,body) (throw (new System.ArgumentException "my-unless wants a symbol"))))
(my-unless 1 2)

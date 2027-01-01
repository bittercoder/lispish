(defclass Counter
  (method Add [this (n int)] int
    (set! n "one")
    n))
(println (.Add (new Counter) 1))

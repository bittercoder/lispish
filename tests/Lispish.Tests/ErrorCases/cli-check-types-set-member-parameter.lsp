(defclass Counter
  (method Add [this (n int)] int
    (set! n "one")
    n))

(defmacro shout [word]
  (declare (shape (:expr word String) (:example (shout 5))))
  `(str ~word "!"))

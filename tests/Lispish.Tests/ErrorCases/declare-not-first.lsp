(defmacro twice [x]
  (def y x)
  (declare (shape x))
  `(do ~y ~y))

(defmacro twice (x)
  (declare (shape x))
  (declare (shape x))
  `(do ,x ,x))

(defmacro twice (x)
  (define y x)
  (declare (shape x))
  `(do ,y ,y))

(defmacro twice (x) (declare (shape x) x) `(do ,x ,x))

(defmacro twice (x) (declare (shape &rest x)) `(do ,x ,x))

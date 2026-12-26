(defmacro m (x y) (declare (shape x &optional y)) `(list ,x ,y))

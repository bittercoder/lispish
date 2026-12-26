(defmacro unless-empty (x & body)
  (declare (shape x & body &key label))
  `(if (empty? ,x) nil (do ,@body)))
(unless-empty (list 1) :lable "a" 1)

(defmacro forever () '(+ 1 (forever)))
(forever)

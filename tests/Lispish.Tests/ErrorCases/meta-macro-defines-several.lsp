(defmacro two [] `(do (def a 1) (def b 2)))
(two (:meta (since "1.0")))

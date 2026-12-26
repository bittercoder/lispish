(defmacro def-getter (name field) (declare (shape (:nam name) field)) `(define (,name r) (get r ,field)))

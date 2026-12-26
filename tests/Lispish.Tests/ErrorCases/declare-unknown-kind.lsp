(defmacro def-getter [name field] (declare (shape (:nam name) field)) `(defn ~name [r] (get r ~field)))

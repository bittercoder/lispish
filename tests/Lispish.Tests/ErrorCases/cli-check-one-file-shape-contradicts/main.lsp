(defn needs-number [(n :type Integer)] n)

(defmacro wrong [word]
  (declare (shape (:expr word String)))
  `(needs-number ~word))

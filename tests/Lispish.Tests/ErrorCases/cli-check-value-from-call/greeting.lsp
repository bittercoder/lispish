(module greeting (export greeting))
(defn make-greeting [] :returns String "hello")
(def greeting (make-greeting))

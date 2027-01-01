(defn add [(total :type Integer)] (+ total 1))
(defgeneric area [shape])
(defmethod area [(s String)] (add s))

(defmacro for-range [[name from to] & body]
  (declare (shape [(:name name) from to] & body
                  (:example (for-range [i 0 3] (println i)))))
  `(map (fn [~name] ~@body) (range ~from ~to)))

(for-range [5 2 3] 1)

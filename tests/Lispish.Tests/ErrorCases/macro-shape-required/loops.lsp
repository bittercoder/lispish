(module loops (export for-range))
(defmacro for-range ((name from to) & body)
  (declare (shape ((:name name) from to) & body
                  (:example (for-range (i 0 3) (println i)))))
  `(map (lambda (,name) ,@body) (range ,from ,to)))


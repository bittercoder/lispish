(defn run []
  (spawn (fn-async []
           (receive (:greet name) (println name)))))
(send (run) (list :greet "Ada"))
(<! (timeout 200))

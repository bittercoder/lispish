(def total (tref 0))
(defn start []
  (dosync-async (reset! total (+ @total "one"))))
(start)
(<!! (timeout 200))

(def total (tref 0))
(defn elsewhere []
  (let [other (new System.Threading.Thread (fn [] (dosync (swap! total inc))))]
    (.Start other)
    (.Join other)))
(dosync
  (let [seen @total]
    (elsewhere)
    (reset! total (inc seen))))

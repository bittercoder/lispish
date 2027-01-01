; Ten processes, each committing transactions that change a tref of its own and a total that all of them share.
(def total (tref 0))
(def own (apply list (map (fn [(i :type Integer)] :returns TRef (tref 0)) (range 10))))

(defn-async worker [(mine :type TRef) (done :type Chan)] :returns nil
  (dotimes [i 2000]
    (dosync
      (swap! mine inc)
      (swap! total inc)))
  (>! done true)
  nil)

(defn-async run [] :returns nil
  (let [done (chan 10)]
    (doseq [mine own]
      (spawn worker mine done))
    (dotimes [i 10]
      (<! done))
    nil))

(defn main [] :returns nil
  (.Wait (run)))

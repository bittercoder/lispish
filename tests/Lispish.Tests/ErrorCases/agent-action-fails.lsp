(def a (agent 0))
(send a (fn [n] (+ n "ten")))
(<!! (timeout 200))

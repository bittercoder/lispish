(def a (agent 0 :error-handler (fn [ag e] nil) :error-mode :fail))
(send a (fn [n] (throw (new System.InvalidOperationException "boom"))))
(<!! (timeout 200))
(send a inc)

(def a (agent 0))
(send a (fn-async [n] (await a) n))
(<!! (timeout 200))

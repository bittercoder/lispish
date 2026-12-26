(def f (flow/start (flow f
(a (flow/source (list 1)))
(b (flow/sink (fn [x] x)) :in a))))
(flow/control f "halt")

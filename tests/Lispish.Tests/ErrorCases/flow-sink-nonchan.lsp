(flow f (a (flow/source (list 1))) (b (flow/sink 5) :in a))
(def r (flow/start f))
(<! (timeout 200))

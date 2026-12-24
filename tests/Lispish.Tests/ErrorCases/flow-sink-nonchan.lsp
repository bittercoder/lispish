(flow f (a (flow/source (list 1))) (b (flow/sink 5) :in a))
(define r (flow/start f))
(<! (timeout 200))

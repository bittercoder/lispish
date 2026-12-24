(flow f (a (flow/source (list 1))) (b (flow/map (lambda (x y) x)) :in a) (c (flow/sink (chan 10)) :in b))
(flow/start f)
(<! (timeout 200))

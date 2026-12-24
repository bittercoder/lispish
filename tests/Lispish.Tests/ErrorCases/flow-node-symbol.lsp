(define g (flow f (a (flow/source (list 1))) (b (flow/sink (chan 10)) :in a)))
(flow/remove-node g :b)

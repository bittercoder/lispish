(define ledger (chan 10))
(flow f (a (flow/source (list 1))) (b (flow/split odd? :ports #(:yes :no)) :in a) (c (flow/sink ledger) :in #(b :maybe)) (d (flow/sink ledger) :in #(b :no)))

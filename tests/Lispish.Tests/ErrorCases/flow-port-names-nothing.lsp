(flow f (:inputs {p zz})
  (a (flow/source (list 1)))
  (b (flow/sink (chan 10)) :in a))

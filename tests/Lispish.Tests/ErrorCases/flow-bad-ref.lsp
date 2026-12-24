(flow f
  (a (flow/source (list 1)))
  (b (flow/sink (chan 10)) :in (a :bufer 5)))

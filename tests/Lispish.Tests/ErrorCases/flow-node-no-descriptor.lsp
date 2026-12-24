(flow f
  (a (flow/source (list 1)))
  (b inc :in a)
  (c (flow/sink (chan 10)) :in b))

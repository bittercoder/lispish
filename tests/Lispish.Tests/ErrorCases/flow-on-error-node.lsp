(flow f
  (a (flow/source (list 1)))
  (b (flow/sink (chan 10)) :in a)
  (on-error c :retry 1))

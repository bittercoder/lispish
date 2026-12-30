(flow chain
  (xs (flow/source (list 1 2)))
  (zs (flow/sink identity) :in xs))

(def running (flow/start chain))
(watch running :every 0)

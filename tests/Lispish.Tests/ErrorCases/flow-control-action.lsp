(define f (flow/start (flow f
  (a (flow/source (list 1)))
  (b (flow/sink (lambda (x) x)) :in a))))
(flow/control f "halt")

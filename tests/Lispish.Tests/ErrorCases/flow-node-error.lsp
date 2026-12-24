(define out (chan 10 :drop))
(flow f (a (flow/source (list 1))) (b (flow/map (lambda (x) (+ x "a"))) :in a) (c (flow/sink out) :in b))
(define r (flow/start f))
(<! (timeout 200))

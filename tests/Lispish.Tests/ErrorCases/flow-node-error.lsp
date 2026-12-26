(def out (chan 10 :drop))
(flow f (a (flow/source (list 1))) (b (flow/map (fn [x] (+ x "a"))) :in a) (c (flow/sink out) :in b))
(def r (flow/start f))
(<! (timeout 200))

;; title: Build a pipeline
;; starter: flows
;; watch: item

(flow fruit
  (words (flow/source (list "fig" "banana" "kiwi" "cherry")))
  (shout (flow/map (fn [w] (.ToUpper w))) :in words)
  (long  (flow/filter (fn [w] (> (count w) 3))) :in shout)
  (show  (flow/sink println) :in long))

(await (flow/wait (flow/start fruit)))

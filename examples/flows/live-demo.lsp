; A flow slow enough to watch. Run it under the debugger (F5 on this file) and the Lispish Flows panel opens by itself;
; or serve it with the flow endpoints and attach to it ("Lispish: Attach to flows endpoint...").
;
; The "enrich" stage is the slow one, so the edge in front of it fills up and the stage before it blocks; the "check" stage
; fails on every seventh order, which the flow skips and counts, so its node shows an error and its last error.

(define-async (enrich-order n)
  (await (<! (timeout 120)))
  {:id n :total (* n 3) })

(define (check-order order)
  (if (= 0 (mod (get order :id) 7))
      (raise-error (str "order " (get order :id) " has a bad total"))
      order))

(flow orders
  (defaults :buffer 8 :on-error :skip)
  (source (flow/source (range 1 400)))
  (parse (flow/map (lambda (n) n) :parallel 2) :in source)
  (enrich (flow/map enrich-order :parallel 2) :in parse)
  (check (flow/map check-order) :in enrich)
  (store (flow/sink (lambda (order) order)) :in check))

(define running (flow/start orders))
(await (flow/wait running))
(println "done")

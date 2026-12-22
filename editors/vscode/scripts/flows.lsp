; The flows whose drawings are kept as fixtures (see scripts/render-fixtures.mjs). Prints one JSON object per flow.
(define (classify x) :normal)
(define (add-customer x) x)
(define (log-spam x) x)
(flow triage
  (defaults :buffer 64 :on-error :skip)
  (tickets (flow/source (list 1 2 3)))
  (route (flow/split classify :ports #(:urgent :normal :spam)) :in tickets)
  (enrich (flow/map add-customer :parallel 4) :in #(route :normal))
  (all (flow/merge) :in #(route :urgent) (enrich :buffer 10 :slide))
  (store (flow/sink (lambda (x) x)) :in all)
  (drop-spam (flow/each log-spam) :in #(route :spam))
  (on-error enrich :retry 3 :backoff 200 :then :skip))

(flow enrichment
  (:inputs {:in lookup})
  (:outputs {:out normalise})
  (lookup (flow/map add-customer :parallel 8))
  (normalise (flow/map add-customer) :in lookup))
(flow orders
  (src (flow/source (list 1)))
  (enrich (flow/subflow enrichment) :in src)
  (out (flow/sink println) :in enrich))

(flow twin
  (a (flow/source (list 1)))
  (b (flow/map add-customer) :in a)
  (c (flow/map add-customer) :in (b :buffer 3 :slide))
  (d (flow/sink println) :in c))

; What the live panel is given: the Mermaid of a snapshot of the flow once it has run, which labels every edge with its occupancy.
(define-async (show g)
  (let (running (flow/start g))
    (await (flow/wait running))
    (let (snapshot (flow/inspect running))
      (println (str "@@" (get g :name) "\t" (pr-str (flow/->mermaid snapshot :key false)) "\t" (pr-str (flow/mermaid-ids g)))))))
(await (show triage))
(await (show orders))
(await (show twin))
; The same flow as a definition, unrun: its edges have no labels but those of a buffer, as a viewer of a source file sees.
(println (str "@@twin-static\t" (pr-str (flow/->mermaid twin)) "\t" (pr-str (flow/mermaid-ids twin))))

(needs flow flow-run flow-render flow-inspect async collections sequences)

; The flows that are running in this evaluator, described as plain data for a host (the web host's /_lispish/flows
; endpoints) to serve. Flows are registered by flow/start; the ended ones that are kept are the newest 16.

(define (%freg-ended? fl) (some (lambda (s) (equals s (flow/status fl))) %fi-terminal))

(define (flow/registered)
  "The flows started in this evaluator that are running, and the newest 16 that have ended, oldest first."
  (let (all (map (lambda (id) (get (deref %frun-registry) id)) (sort (keys (deref %frun-registry))))
        old (take (max 0 (- (count (filter %freg-ended? all)) %frun-keep)) (filter %freg-ended? all)))
    (apply vector (filter (lambda (fl) (not (some (lambda (o) (= (get o :id) (get fl :id))) old))) all))))

(define (flow/find id)
  "The registered flow with the id, or nil."
  (get (deref %frun-registry) id))

(define (flow/info fl)
  "{:id :name :status} of a running flow."
  (hash-map :id (get fl :id) :name (get fl :name) :status (flow/status fl)))

(define (flow/graph-info fl)
  "The drawing of a running flow's graph: {:name :mermaid :mermaidIds :nodes [{:id :kind :label :loc}]}. The Mermaid text is of a snapshot, so it carries the state of each node, and has no key to the colours, as the viewer that patches it has its own."
  (let (snapshot (flow/inspect fl)
        view (%fr-view snapshot)
        ids (%fr-mermaid-ids view))
    (hash-map :name (get fl :name)
              :mermaid (flow/->mermaid snapshot :key false)
              :mermaidIds (reduce (lambda (m k) (assoc m k (get ids k))) {} (keys ids))
              :nodes (apply vector (map (lambda (e) (hash-map :id (get e :id) :kind (get (get e :node) :kind)
                                                              :label (get e :label) :loc (get (get e :node) :loc)))
                                        (get view :nodes))))))

(define (flow/control fl action)
  "Pauses, resumes or stops a running flow (action is \"pause\", \"resume\" or \"stop\") and gives its flow/info once it has done so."
  (%frun-flow "flow/control" fl)
  (unless (some (lambda (a) (equals a action)) '("pause" "resume" "stop"))
    (raise-error (str "flow/control: the action is \"pause\", \"resume\" or \"stop\", not " (pr-str action))
                 :title "Unknown action" :blame action :label "flow/control has no such action"
                 :expected "\"pause\", \"resume\" or \"stop\""))
  (%freg-control fl action))

(define-async (%freg-control fl action)
  (await (cond (equals action "pause") (flow/pause fl)
               (equals action "resume") (flow/resume fl)
               :else (flow/stop fl)))
  (flow/info fl))

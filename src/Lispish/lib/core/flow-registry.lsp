(needs flow flow-run flow-render flow-inspect async collections sequences)

; The flows that are running in this evaluator, described as plain data for a host (the web host's /_lispish/flows
; endpoints) to serve. Flows are registered by flow/start; the ended ones that are kept are the newest 16.

(define (%freg-ended? fl) (some (lambda (s) (equals s (flow/status fl))) %fi-terminal))

(define (flow/registered)
  "The flows started in this evaluator that are running or were kept after they ended, oldest first."
  (let (all (map (lambda (id) (get (deref %frun-registry) id)) (sort (keys (deref %frun-registry))))
        old (take (max 0 (- (count (filter %freg-ended? all)) %frun-keep)) (filter %freg-ended? all))
        kept (filter (lambda (fl) (not (some (lambda (o) (= (get o :id) (get fl :id))) old))) all))
    (swap! %frun-registry (lambda (m) (reduce (lambda (acc o) (dissoc acc (get o :id))) m old)))
    (apply vector kept)))

(define (flow/find id)
  "The registered flow with the id, or nil."
  (get (deref %frun-registry) id))

(define (flow/info fl)
  "{:id :name :status} of a running flow."
  (hash-map :id (get fl :id) :name (get fl :name) :status (flow/status fl)))

(define (flow/graph-info fl)
  "The drawing of a running flow's graph: {:name :mermaid :mermaidIds :nodes [{:id :kind :label :loc}]}. The Mermaid text is of a snapshot, so it carries the state of each node."
  (let (snapshot (flow/inspect fl)
        view (%fr-view snapshot)
        ids (%fr-mermaid-ids view))
    (hash-map :name (get fl :name)
              :mermaid (flow/->mermaid snapshot)
              :mermaidIds (reduce (lambda (m k) (assoc m k (get ids k))) {} (keys ids))
              :nodes (apply vector (map (lambda (e) (hash-map :id (get e :id) :kind (get (get e :node) :kind)
                                                              :label (get e :label) :loc (get (get e :node) :loc)))
                                        (get view :nodes))))))

(define-async (flow/control fl action)
  "Pauses, resumes or stops a running flow (action is \"pause\", \"resume\" or \"stop\") and gives its flow/info once it has done so."
  (await (cond (equals action "pause") (flow/pause fl)
               (equals action "resume") (flow/resume fl)
               (equals action "stop") (flow/stop fl)
               :else (raise-error (str "flow/control: the action is pause, resume or stop, got " (pr-str action)))))
  (flow/info fl))

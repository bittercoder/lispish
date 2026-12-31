(needs flow flow-run flow-render flow-inspect async collections sequences)

; The flows that are running in this evaluator, described as plain data for a host (the web host's /_lispish/flows
; endpoints) to serve. Flows are registered by flow/start; the ended ones that are kept are the newest 16.

(defn %freg-ended? [fl] (any? (fn [s] (equals s (flow/status fl))) %fi-terminal))

(defn flow/registered
  "The flows started in this evaluator that are running, and the newest 16 that have ended, oldest first."
  []
  (let [all (map (fn [id] (get (deref %frun-registry) id)) (sort (keys (deref %frun-registry))))
        old (take (max 0 (- (count (filter %freg-ended? all)) %frun-keep)) (filter %freg-ended? all))]
    (apply vector (filter (fn [fl] (not (any? (fn [o] (= (get o :id) (get fl :id))) old))) all))))

(defn flow/find
  "The registered flow with the id, or nil."
  [id]
  (get (deref %frun-registry) id))

(defn flow/info
  "{:id :name :status} of a running flow."
  [fl]
  (hash-map :id (get fl :id) :name (get fl :name) :status (flow/status fl)))

(defn flow/graph-info
  "The drawing of a running flow's graph: {:name :mermaid :mermaidIds :nodes [{:id :kind :label :loc}]}. The Mermaid text is of a snapshot, so it carries the state of each node, and has no key to the colours, as the viewer that patches it has its own."
  [fl]
  (let [snapshot (flow/inspect fl)
        view (%fr-view snapshot)
        ids (%fr-mermaid-ids view)]
    (hash-map :name (get fl :name)
              :mermaid (flow/->mermaid snapshot :key false)
              :mermaidIds (reduce (fn [m k] (assoc m k (get ids k))) {} (keys ids))
              :nodes (apply vector (map (fn [e] (hash-map :id (get e :id) :kind (get (get e :node) :kind)
                                                          :label (get e :label) :loc (get (get e :node) :loc)))
                                        (get view :nodes))))))

(defn flow/control
  "Pauses, resumes or stops a running flow (action is \"pause\", \"resume\" or \"stop\") and gives its flow/info once it has done so."
  [fl action]
  (%frun-flow "flow/control" fl)
  (unless (any? (fn [a] (equals a action)) '("pause" "resume" "stop"))
    (raise-error (str "flow/control: the action is \"pause\", \"resume\" or \"stop\", not " (pr-str action))
                 :title "Unknown action" :blame action :label "flow/control has no such action"
                 :expected "\"pause\", \"resume\" or \"stop\""))
  (%freg-control fl action))

(defn-async %freg-control [fl action]
  (await (cond (equals action "pause") (flow/pause fl)
               (equals action "resume") (flow/resume fl)
               :else (flow/stop fl)))
  (flow/info fl))

(needs flow flow-run flow-render flow-inspect async collections sequences)

; The flows that are running in this evaluator, described as plain data for a host (the web host's /_lispish/flows
; endpoints) to serve. Flows are registered by flow/start; the ended ones that are kept are the newest 16.

(defn %freg-ended? [(fl :type Map)] :returns Boolean (any? (fn [s] (equals s (flow/status fl))) %fi-terminal))

(defn %freg-all [] :returns Map (%assume Map (deref %frun-registry)))

(defn flow/registered
  "The flows started in this evaluator that are running, and the newest 16 that have ended, oldest first."
  [] :returns Vector
  (%assume Vector
           (let [all (map (fn [id] (expect Map (get (%freg-all) id))) (sort (keys (%freg-all))))
                 old (take (max 0 (- (count (filter %freg-ended? all)) %frun-keep)) (filter %freg-ended? all))]
             (apply vector (filter (fn [(fl :type Map)] (not (any? (fn [(o :type Map)] (= (get o :id) (get fl :id))) old))) all)))))

(defn flow/find
  "The registered flow with the id, or nil."
  [id] :returns (or Map nil)
  (expect (or Map nil) (get (%freg-all) id)))

(defn flow/info
  "{:id :name :status} of a running flow."
  [fl] :returns Map
  (let [fl (expect Map (%frun-flow "flow/info" fl))]
    (hash-map :id (get fl :id) :name (get fl :name) :status (flow/status fl))))

(defn flow/graph-info
  "The drawing of a running flow's graph: {:name :mermaid :mermaidIds :nodes [{:id :kind :label :loc}]}. The Mermaid text is of a snapshot, so it carries the state of each node, and has no key to the colours, as the viewer that patches it has its own."
  [fl] :returns Map
  (let [fl (expect Map (%frun-flow "flow/graph-info" fl))
        snapshot (flow/inspect fl)
        view (%fr-view snapshot)
        ids (expect Map (%fr-mermaid-ids view))]
    (hash-map :name (get snapshot :name)
              :mermaid (flow/->mermaid snapshot :key false)
              :mermaidIds (reduce (fn [(m :type Map) k] (assoc m k (get ids k))) {} (keys ids))
              :nodes (apply vector (map (fn [(e :type Map)] (hash-map :id (get e :id) :kind (get (expect Map (get e :node)) :kind)
                                                                      :label (get e :label) :loc (get (expect Map (get e :node)) :loc)))
                                        (expect (Seq Map) (get view :nodes)))))))

(defn flow/control
  "Pauses, resumes or stops a running flow (action is \"pause\", \"resume\" or \"stop\") and gives its flow/info once it has done so."
  [fl action] :returns Any
  (%frun-flow "flow/control" fl)
  (unless (any? (fn [a] (equals a action)) '("pause" "resume" "stop"))
    (raise-error (str "flow/control: the action is \"pause\", \"resume\" or \"stop\", not " (pr-str action))
                 :title "Unknown action" :blame action :label "flow/control has no such action"
                 :expected "\"pause\", \"resume\" or \"stop\""))
  (%freg-control (expect Map fl) action))

(defn-async %freg-control [(fl :type Map) action] :returns Map
  (await (cond (equals action "pause") (flow/pause fl)
               (equals action "resume") (flow/resume fl)
               :else (flow/stop fl)))
  (flow/info fl))

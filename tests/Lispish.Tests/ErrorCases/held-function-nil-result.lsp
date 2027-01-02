(defn run [(log :type (fn [String] String))] :returns Any
  (log "started"))

(run (fn [message] nil))

(defn report []
  (dosync (after-commit (println "saved") (recur))))
(report)

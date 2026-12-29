(require lispish.stm :as stm)
(stm/with-permit 3
  (println "working"))

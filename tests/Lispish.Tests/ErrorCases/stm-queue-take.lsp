(require lispish.stm :as stm)
(def jobs (tref []))
(stm/take! jobs)

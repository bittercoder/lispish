(require lispish.stm :as stm)
(def permits (stm/semaphore 0))

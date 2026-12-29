(require lispish.stm :as stm)
(def permits (stm/semaphore 1))
(stm/with-permit permits)

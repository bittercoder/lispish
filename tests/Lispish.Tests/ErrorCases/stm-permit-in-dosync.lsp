(require lispish.stm :as stm)
(def permits (stm/semaphore 1))
(dosync (stm/with-permit permits 1))

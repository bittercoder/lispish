(language :types :strict)
(require lispish.stm :as stm)
(def words (stm/queue-of String))
(stm/put! words 5)

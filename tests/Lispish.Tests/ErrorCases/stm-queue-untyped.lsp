(require lispish.stm :as stm)
(defn names [(q :type (stm/Queue String))] :returns nil nil)
(names (stm/queue))

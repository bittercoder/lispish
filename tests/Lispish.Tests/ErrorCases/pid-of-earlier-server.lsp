(defserver counter (init [] 0))
(def old (spawn counter))
(defserver counter (init [] 1))
(expect (Pid counter) old)

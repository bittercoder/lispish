(defserver counter (init [] 0))
(expect (Pid counter) (spawn (fn-async [] nil)))

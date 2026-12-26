(def p (spawn (fn-async [] (receive :go 1 (after "5" 2)))))
(await (wait-exit p))

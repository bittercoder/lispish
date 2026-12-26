(def p (spawn (fn-async [] (receive :a))))
(await (wait-exit p))
(<! (timeout 200))

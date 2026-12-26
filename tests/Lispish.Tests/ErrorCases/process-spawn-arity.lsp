(def p (spawn (fn-async [a] a)))
(await (wait-exit p))
(<! (timeout 200))

(def p (spawn (fn-async [] (first 5))))
(println (await (wait-exit p)))
(<! (timeout 200))

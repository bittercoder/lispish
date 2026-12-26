(defn-async f [] (trap-exit))
(def p (spawn f))
(await (wait-exit p))
(<! (timeout 200))

(defn w [] 1)
(def sup (spawn supervisor :one-for-one (list (child :a w)) :max-restarts))
(await (wait-exit sup))
(<! (timeout 200))

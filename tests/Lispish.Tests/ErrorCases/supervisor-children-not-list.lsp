(spawn supervisor :one-for-one 5)
(<! (timeout 200))

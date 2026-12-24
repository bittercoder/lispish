(defserver s (init () 1) (tell :go n (if true (reply :ok n) (noreply n))))
(tell (spawn s) :go)
(<! (timeout 200))

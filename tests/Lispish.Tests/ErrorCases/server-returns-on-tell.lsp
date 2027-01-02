(defserver counter (init [] 0) (tell :add n :returns Integer (noreply (+ n 1))))

(defserver counter
  (init [] 0)
  (call :get n :returns Integer :when (> n 0)))

(defserver counter
  (init [] 0)
  (call :get n :when (> n 0) :returns Integer (reply n n)))

(defserver counter
  (init [] 0)
  (call :get :returns Integer n (reply n n)))

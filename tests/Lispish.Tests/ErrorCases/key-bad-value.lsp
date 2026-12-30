(defn connect [host &key port]
  (check-arg port (number? port) "a number")
  port)
(connect "a" :port "80")

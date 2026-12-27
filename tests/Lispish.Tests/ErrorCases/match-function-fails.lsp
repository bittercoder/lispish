; A function that a list pattern takes out of a message is not named after the variable that match reads it into.
(defn run [message]
  (match message
    [:act f] (do (f 0) :done)))
(run [:act (fn [n] (first n))])

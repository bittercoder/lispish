(defprotocol Shown (show (x)))
(extend Nothing Shown (show (x) "n"))

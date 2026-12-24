(defprotocol Shown (show (x)))
(extend long Shown (show (x) "n"))

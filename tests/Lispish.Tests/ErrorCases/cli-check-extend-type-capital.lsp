(defprotocol Shout (shout [x]))
(extend String Shout (shout [s] s))

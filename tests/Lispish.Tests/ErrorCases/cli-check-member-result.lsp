(defprotocol Sized (size [x] :returns Integer))
(defrecord Box [n])
(extend Box Sized (size [x] "big"))

(defprotocol Show (show [x (indent :type Integer)] :returns String))
(extend int Show (show [x indent] (str x)))
(show 1 "two")

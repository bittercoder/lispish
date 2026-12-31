(defprotocol Show (show [x] :returns String))
(extend int Show (show [x] x))
(show 1)

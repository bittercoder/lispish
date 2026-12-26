(defprotocol Show (show [x]))
(extend int Show (show "n"))

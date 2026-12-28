(def results (chan 1))
(dosync (offer! results 1))

(def done (atom false))
(dosync (compare-and-set! done false true))

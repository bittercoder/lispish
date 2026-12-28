(def done (atom false))
(dosync (reset! done true))

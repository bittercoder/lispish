(def total (tref 0))
(dosync (alter total inc))

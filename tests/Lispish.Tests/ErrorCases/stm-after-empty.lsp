(def stock (tref 0))
(dosync (or-else @stock (after)))

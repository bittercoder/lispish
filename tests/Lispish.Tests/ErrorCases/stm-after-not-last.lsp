(def stock (tref 0))
(dosync (or-else (after 100 :none) @stock))

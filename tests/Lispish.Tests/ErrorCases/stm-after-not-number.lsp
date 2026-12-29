(def stock (tref 0))
(dosync (or-else (retry) (after "5" :none)))

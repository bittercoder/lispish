(def stock (tref 0))
(dosync (or-else (retry) (after 9999999999 :none)))

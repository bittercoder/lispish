(def stock (tref 1))
(or-else (swap! stock dec) :none)

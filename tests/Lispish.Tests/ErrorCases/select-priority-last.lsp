(def in (chan))
(select ((<! in) x x) (:priority true))

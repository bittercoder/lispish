(def in (chan))
(select ((<! in) 5 1))

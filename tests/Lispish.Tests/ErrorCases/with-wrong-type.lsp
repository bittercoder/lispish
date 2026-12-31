(defrecord book [title (pages :type Integer)])
(with (book "Dune" 412) :pages "many")

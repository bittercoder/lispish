(def server (spawn (fn [] 1)))
(dosync (call server :stock))

(defn load []
  (dosync (await (System.Threading.Tasks.Task:FromResult 1))))
(load)

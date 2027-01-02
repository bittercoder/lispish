(defmacro forever [x] `(forever ~x))
(forever (await (System.Threading.Tasks.Task:FromResult 1)))

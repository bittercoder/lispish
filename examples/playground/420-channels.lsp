;; title: Channels
;; description: Share work between tasks, and wait on several at once.
;; topic: Concurrency
;; icon: channels.svg

(def jobs (chan 10))
(def results (chan 10))

(defn-async worker [(name :type String)] :returns nil
  (doseq-chan [n jobs]
    (<! (timeout (* (expect Integer n) 20)))
    (>! results (str name " squared " n " to get " (* (expect Integer n) (expect Integer n)))))
  nil)

(worker "Ada")
(worker "Alan")
(onto-chan! jobs (list 3 1 4 2))
(dotimes [i 4] (println (<! results)))
(select ((<! results) r r) ((timeout 50) _ "no more"))

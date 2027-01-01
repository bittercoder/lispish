(language :types :loose)
(defn wait-a-while []
  (await (Task:Delay 10)))

(defn drain [ch]
  (<! ch))

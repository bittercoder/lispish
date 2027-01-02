(defrecord Counter [n])
(defn total [(c :type (Pid Counter))] c)

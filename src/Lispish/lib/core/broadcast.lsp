(needs channels flow collections sequences assume)

; A mult copies every item of a source channel to each of its taps, and a pub sends each item to the subscribers of its
; topic. Both are one machinery, a "board" of taps by topic (a mult has one topic) and a pump that takes an item from the
; source and puts it to every tap of its topic at once, before it takes the next. So a tap that is not ready holds back
; the source, and with it the other taps, unless it has room in a buffer.

; A tap is a map {:ch channel :keep-open bool :gone promise-chan}. Closing :gone withdraws the tap, even from a put that
; is waiting for it.

; Puts one item to one tap, and is false if the tap has closed or been withdrawn.
(defn-async %bc-put [entry item] :returns Any
  (select :priority
          ((<! (get entry :gone)) _ false)
          ((>! (get entry :ch) item) accepted accepted)))

(defn %bc-topic-entries [(board :type Atom) topic] :returns Seq
  (%assume Seq (?? (get (%assume Map (deref board)) topic) '())))

; Removes from a topic the entries that satisfy the test, and withdraws them.
(defn %bc-remove! [(board :type Atom) topic (test :type Function)] :returns nil
  (let [gone (atom '())]
    (swap! board (fn [m]
                   (let [m (%assume Map m)
                         entries (%assume Seq (?? (get m topic) '()))]
                     (reset! gone (filter test entries))
                     (assoc m topic (filter (complement test) entries)))))
    (doseq [e (%assume Seq (deref gone))] (close! (%assume Chan (get e :gone))))))

; Puts the item to every entry at once and waits for all of them. An entry that did not accept it is removed. Gives how many
; entries accepted it.
(defn-async %bc-send! [(board :type Atom) topic (entries :type Seq) item] :returns Integer
  (let [puts (apply vector (map (fn [e] (%bc-put e item)) entries))
        refused (atom '())]
    (doseq [i (range (count entries))]
      (unless (await (nth i puts))
        (swap! refused (fn [l] (cons (nth i entries) (%assume Seq l))))))
    (let [lost (%assume Seq (deref refused))]
      (unless (empty? lost)
        (%bc-remove! board topic (fn [e] (any? (fn [r] (equals r e)) lost))))
      (- (count entries) (count lost)))))

; Routes one item: to the taps of its topic, else of :other (a pub only), else it is dropped and counted.
(defn-async %bc-route! [(board :type Atom) (dropped :type Atom) others? topic item] :returns Any
  (let [own (%bc-topic-entries board topic)
        target (if (and (empty? own) others?) :other topic)
        entries (if (equals target topic) own (%bc-topic-entries board :other))
        sent (if (empty? entries) 0 (await (%bc-send! board target entries item)))]
    (when (zero? sent) (swap! dropped inc))))

; Closes every tap that stays closed with its source, with the source's error if it had one, and empties the board.
(defn %bc-finish! [(board :type Atom) (done :type Atom) error] :returns nil
  (reset! done (hash-map :error error))
  (let [all (%assume Seq (apply concat (vals (%assume Map (deref board)))))]
    (reset! board {})
    (doseq [e all]
      (close! (%assume Chan (get e :gone)))
      (unless (get e :keep-open)
        (if (some? error) (close! (%assume Chan (get e :ch)) error) (close! (%assume Chan (get e :ch))))))))

; Takes from the source until it closes, and routes the items. A source closed with an error throws it from the take, and
; the error is passed on to the taps.
(defn-async %bc-pump [(source :type Chan) (board :type Atom) (done :type Atom) (dropped :type Atom) key-fn others?] :returns Any
  (let [error (atom nil)]
    (try
      (doseq-chan [item source]
                  (await (%bc-route! board dropped others? (key-fn item) item)))
      (catch System.Exception e
        (reset! error e)
        (close! source e)))
    (%bc-finish! board done (deref error))))

; Makes the mult or pub, calls (setup it) to add its first taps, and then starts taking from the source, so that no item is
; taken before those taps exist.
(defn %bc-make [kind source key-fn others? extra setup]
  (let [board (atom {})
        done (atom nil)
        dropped (atom 0)
        made (hash-map :kind kind :board board :done done :dropped dropped :buffer-fn (get extra :buffer-fn) :ports (get extra :ports))]
    (setup made)
    (%bc-pump (%assume Chan source) board done dropped key-fn others?)
    made))

; The options of a list that holds flags too: :keep-open is a flag, and the other keywords take a value.
(defn %bc-options [who (allowed :type Seq) options] :returns Any
  (let [step (fn [self items found]
               (let [left (%assume Seq items)
                     out (%assume Map found)]
                 (cond (empty? left) out
                       (not (any? (fn [o] (equals o (first left))) allowed))
                       (%unknown-option who (first left) allowed
                                        (new System.ArgumentException (str who ": unknown option " (pr-str (first left)))))
                       (equals (first left) :keep-open) (self self (rest left) (assoc out :keep-open true))
                       (empty? (rest left)) (throw (new System.ArgumentException (str who ": " (first left) " needs a value")))
                       true (self self (drop 2 left) (assoc out (first left) (second left))))))]
    (step step options {})))

; The arguments of a tap after the mult or pub: an optional channel to use, then options. Gives {:ch ch :keep-open bool :gone ...}.
(defn %bc-tap-entry [who default-buffer (args :type Seq)] :returns Map
  (let [given (if (and (not (empty? args)) (chan? (first args))) (first args) nil)
        options (%bc-options who '(:keep-open :buffer :overflow) (if (some? given) (rest args) args))
        buffer (?? (get options :buffer) (if (some? given) 0 (default-buffer)))
        overflow (?? (get options :overflow) :block)]
    (when (and (some? given) (some? (?? (get options :buffer) (get options :overflow))))
      (throw (new System.ArgumentException (str who ": a channel keeps its own buffer, so :buffer and :overflow cannot be given with one"))))
    (unless (any? (fn [o] (equals o overflow)) '(:block :slide :drop))
      (throw (new System.ArgumentException (str who ": :overflow is :block, :slide or :drop, not " (pr-str overflow)))))
    (hash-map :ch (?? given (if (equals overflow :block) (chan buffer) (chan (max buffer 1) overflow)))
              :keep-open (if (?? (get options :keep-open) false) true false)
              :gone (promise-chan))))

(defn %bc-add! [who b kind topic default-buffer (args :type Seq)] :returns Any
  (%bc-check-kind who b kind)
  (let [entry (%bc-tap-entry who default-buffer args)
        done (deref (%assume Atom (get b :done)))
        board (%assume Atom (get b :board))]
    (unless (some? done)
      (swap! board (fn [m]
                     (let [m (%assume Map m)]
                       (assoc m topic (append (%assume Seq (?? (get m topic) '())) (list entry)))))))
    ; The source may have closed while the entry was being added, after the board was emptied: close it then.
    (let [finished (deref (%assume Atom (get b :done)))]
      (when (some? finished)
        (%bc-remove! board topic (fn [e] (equals e entry)))
        (unless (get entry :keep-open)
          (if (some? (get finished :error))
              (close! (%assume Chan (get entry :ch)) (get finished :error))
              (close! (%assume Chan (get entry :ch)))))))
    (get entry :ch)))

(defn %bc-check-kind [who x kind]
  (unless (and (hash-map? x) (equals (get x :kind) kind))
    (throw (new System.ArgumentException (str who ": expected a " kind ", got " (pr-str x))))))

(defn %bc-check-source [who source]
  (unless (chan? source)
    (throw (new System.ArgumentException (str who ": expected a channel, got " (pr-str source))))))

(defn %bc-mult [source setup]
  (%bc-check-source "ch/mult" source)
  (%bc-make :mult source (fn [item] :all) false {} setup))

(defn %bc-pub [key-fn (args :type Seq) setup] :returns Any
  (let [source (last args)
        options (%bc-options "ch/pub" '(:buffer-fn :ports) (take (- (count args) 1) args))]
    (%bc-check-source "ch/pub" source)
    (%bc-make :pub source key-fn true (hash-map :buffer-fn (get options :buffer-fn) :ports (get options :ports)) setup)))

(defn ch/mult
  "(ch/mult source) copies every item of the source channel to all of its taps, which are made with ch/tap. The mult puts an item to every tap at once and then takes the next, so a tap that is not ready holds back the others unless it is buffered. Items taken while there are no taps are dropped. The taps are closed when the source closes, with its error if it was closed with one."
  [source]
  (%bc-mult source (fn [m] nil)))

(defn ch/tap
  "(ch/tap mult [ch] [:keep-open] [:buffer n] [:overflow :block|:slide|:drop]) adds a tap to the mult and gives its channel: ch if one is given, else a new channel of the buffer n (default 0), where :overflow :slide or :drop makes a sliding or dropping buffer of at least 1. A tap sees only the items taken after it was added. With :keep-open the tap is not closed when the source closes."
  [m & args] :returns Chan
  (%assume Chan (%bc-add! "ch/tap" m :mult :all (fn [] 0) args)))

(defn ch/untap
  "(ch/untap mult ch) removes the tap ch from the mult, without closing it. A put waiting for it is given up."
  [m ch] :returns Any
  (%bc-check-kind "ch/untap" m :mult)
  (%bc-remove! (%assume Atom (get m :board)) :all (fn [e] (equals (get e :ch) ch)))
  ch)

(defn ch/untap-all
  "(ch/untap-all mult) removes every tap of the mult, without closing them."
  [m] :returns Map
  (%bc-check-kind "ch/untap-all" m :mult)
  (%bc-remove! (%assume Atom (get m :board)) :all (fn [e] true))
  (%assume Map m))

(defn ch/pub
  "(ch/pub key-fn [:buffer-fn f] [:ports topics] source) sends each item of the source to the subscribers of the topic (key-fn item), which are made with ch/sub. An item whose topic has none goes to the subscribers of :other, and is otherwise dropped and counted (ch/dropped). Like a mult, it puts to every subscriber at once, so a subscriber that is not ready holds back the source unless it is buffered. (f topic) gives the default buffer of the channels ch/sub makes for a topic. :ports lists the topics that may be subscribed to. The subscriptions are closed when the source closes, with its error if it was closed with one."
  [key-fn & args] :returns Map
  (%assume Map (%bc-pub key-fn args (fn [p] nil))))

(defn ch/sub
  "(ch/sub pub topic [ch] [:keep-open] [:buffer n] [:overflow :block|:slide|:drop]) subscribes to a topic of the pub and gives the channel of the subscription, with the same arguments as ch/tap. Without :buffer, its buffer is (buffer-fn topic) if the pub has a buffer-fn, else 0."
  [p topic & args] :returns Chan
  (%bc-check-kind "ch/sub" p :pub)
  (let [ports (get p :ports)]
    (when (and (some? ports) (not (equals topic :other)) (not (any? (fn [t] (equals t topic)) (%assume Seq ports))))
      (throw (new System.ArgumentException (str "ch/sub: " (pr-str topic) " is not one of the topics " (pr-str ports))))))
  (%assume Chan
           (%bc-add! "ch/sub" p :pub topic (fn [] (if (some? (get p :buffer-fn)) ((get p :buffer-fn) topic) 0)) args)))

(defn ch/unsub
  "(ch/unsub pub topic ch) ends the subscription ch to the topic, without closing it."
  [p topic ch] :returns Any
  (%bc-check-kind "ch/unsub" p :pub)
  (%bc-remove! (%assume Atom (get p :board)) topic (fn [e] (equals (get e :ch) ch)))
  ch)

(defn ch/unsub-all
  "(ch/unsub-all pub [topic]) ends every subscription to the topic, or to every topic, without closing them."
  [p & topic] :returns Map
  (%bc-check-kind "ch/unsub-all" p :pub)
  (if (empty? topic)
      (doseq [t (keys (%assume Map (deref (%assume Atom (get p :board)))))]
        (%bc-remove! (%assume Atom (get p :board)) t (fn [e] true)))
      (%bc-remove! (%assume Atom (get p :board)) (first topic) (fn [e] true)))
  (%assume Map p))

(defn ch/dropped
  "(ch/dropped pub) is how many items the pub dropped because their topic had no subscriber."
  [p] :returns Integer
  (%bc-check-kind "ch/dropped" p :pub)
  (%assume Integer (deref (%assume Atom (get p :dropped)))))

; What flow/start calls for a node: (run node in taps) with the edges' channels, a vector for a mult, and a map from topic
; to a vector of channels for a pub. It gives the mult or pub.
(flow/stage-run! :mult
                 (fn [node source taps]
                   (%bc-mult source (fn [m] (doseq [c taps] (ch/tap m c))))))

(flow/stage-run! :pub
                 (fn [node source topics]
                   (%bc-pub (get node :fn)
                            (list :ports (get node :ports) source)
                            (fn [p] (doseq [t (keys (%assume Map topics))]
                                      (doseq [c (%assume Seq (get topics t))] (ch/sub p t c)))))))

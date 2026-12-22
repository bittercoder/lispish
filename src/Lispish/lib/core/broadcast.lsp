(needs channels flow collections sequences)

; A mult copies every item of a source channel to each of its taps, and a pub sends each item to the subscribers of its
; topic. Both are one machinery, a "board" of taps by topic (a mult has one topic) and a pump that takes an item from the
; source and puts it to every tap of its topic at once, before it takes the next. So a tap that is not ready holds back
; the source, and with it the other taps, unless it has room in a buffer.

; A tap is a map {:ch channel :keep-open bool :gone promise-chan}. Closing :gone withdraws the tap, even from a put that
; is waiting for it.

; Puts one item to one tap, and is false if the tap has closed or been withdrawn.
(define-async (%bc-put entry item)
  (select :priority
          ((<! (get entry :gone)) _ false)
          ((>! (get entry :ch) item) accepted accepted)))

(define (%bc-topic-entries board topic)
  (or (get (deref board) topic) '()))

; Removes from a topic the entries that satisfy the test, and withdraws them.
(define (%bc-remove! board topic test)
  (let (gone (atom '()))
    (swap! board (lambda (m)
                   (let (entries (or (get m topic) '()))
                     (reset! gone (filter test entries))
                     (assoc m topic (filter (complement test) entries)))))
    (doseq (e (deref gone)) (close! (get e :gone)))))

; Puts the item to every entry at once and waits for all of them. An entry that did not accept it is removed. Gives how many
; entries accepted it.
(define-async (%bc-send! board topic entries item)
  (let (puts (apply vector (map (lambda (e) (%bc-put e item)) entries))
        refused (atom '()))
    (doseq (i (range (count entries)))
      (unless (await (nth i puts))
        (swap! refused (lambda (l) (cons (nth i entries) l)))))
    (let (lost (deref refused))
      (unless (empty? lost)
        (%bc-remove! board topic (lambda (e) (some (lambda (r) (equals r e)) lost))))
      (- (count entries) (count lost)))))

; Routes one item: to the taps of its topic, else of :other (a pub only), else it is dropped and counted.
(define-async (%bc-route! board dropped others? topic item)
  (let (entries (%bc-topic-entries board topic)
        sent (if (empty? entries) 0 (await (%bc-send! board topic entries item))))
    (let (total (if (and (empty? entries) others? (not (equals topic :other)))
                    (let (fallback (%bc-topic-entries board :other))
                      (if (empty? fallback) 0 (await (%bc-send! board :other fallback item))))
                    sent))
      (when (zero? total) (swap! dropped inc)))))

; Closes every tap that stays closed with its source, with the source's error if it had one, and empties the board.
(define (%bc-finish! board done error)
  (reset! done (hash-map :error error))
  (let (all (apply concat (vals (deref board))))
    (reset! board {})
    (doseq (e all)
      (close! (get e :gone))
      (unless (get e :keep-open)
        (if error (close! (get e :ch) error) (close! (get e :ch)))))))

; Takes from the source until it closes, and routes the items. A source closed with an error throws it from the take, and
; the error is passed on to the taps.
(define-async (%bc-pump source board done dropped key-fn others?)
  (let (error (atom nil))
    (try
      (doseq-chan (item source)
                  (await (%bc-route! board dropped others? (key-fn item) item)))
      (catch System.Exception e
        (reset! error e)
        (close! source e)))
    (%bc-finish! board done (deref error))))

; Makes the mult or pub, calls (setup it) to add its first taps, and then starts taking from the source, so that no item is
; taken before those taps exist.
(define (%bc-make kind source key-fn others? extra setup)
  (let (board (atom {})
        done (atom nil)
        dropped (atom 0)
        made (hash-map :kind kind :board board :done done :dropped dropped :buffer-fn (get extra :buffer-fn) :ports (get extra :ports)))
    (setup made)
    (%bc-pump source board done dropped key-fn others?)
    made))

; The options of a list that holds flags too: :keep-open is a flag, and the other keywords take a value.
(define (%bc-options who allowed options)
  (let (step (lambda (self left out)
               (cond (empty? left) out
                     (not (some (lambda (o) (equals o (first left))) allowed))
                     (throw (new System.ArgumentException (str who ": unknown option " (pr-str (first left)))))
                     (equals (first left) :keep-open) (self self (rest left) (assoc out :keep-open true))
                     (empty? (rest left)) (throw (new System.ArgumentException (str who ": " (first left) " needs a value")))
                     true (self self (drop 2 left) (assoc out (first left) (second left))))))
    (step step options {})))

; The arguments of a tap after the mult or pub: an optional channel to use, then options. Gives {:ch ch :keep-open bool :gone ...}.
(define (%bc-tap-entry who default-buffer args)
  (let (given (if (and (not (empty? args)) (chan? (first args))) (first args) nil)
        options (%bc-options who '(:keep-open :buffer :overflow) (if given (rest args) args))
        buffer (or (get options :buffer) (if given 0 (default-buffer)))
        overflow (or (get options :overflow) :block))
    (when (and given (or (get options :buffer) (get options :overflow)))
      (throw (new System.ArgumentException (str who ": a channel keeps its own buffer, so :buffer and :overflow cannot be given with one"))))
    (unless (some (lambda (o) (equals o overflow)) '(:block :slide :drop))
      (throw (new System.ArgumentException (str who ": :overflow is :block, :slide or :drop, not " (pr-str overflow)))))
    (hash-map :ch (or given (if (equals overflow :block) (chan buffer) (chan (max buffer 1) overflow)))
              :keep-open (if (get options :keep-open) true false)
              :gone (promise-chan))))

(define (%bc-add! who b kind topic default-buffer args)
  (%bc-check-kind who b kind)
  (let (entry (%bc-tap-entry who default-buffer args)
        done (deref (get b :done)))
    (unless done
      (swap! (get b :board) (lambda (m) (assoc m topic (append (or (get m topic) '()) (list entry))))))
    ; The source may have closed while the entry was being added, after the board was emptied: close it then.
    (let (finished (deref (get b :done)))
      (when finished
        (%bc-remove! (get b :board) topic (lambda (e) (equals e entry)))
        (unless (get entry :keep-open)
          (if (get finished :error) (close! (get entry :ch) (get finished :error)) (close! (get entry :ch))))))
    (get entry :ch)))

(define (%bc-check-kind who x kind)
  (unless (and (hash-map? x) (equals (get x :kind) kind))
    (throw (new System.ArgumentException (str who ": expected a " kind ", got " (pr-str x))))))

(define (%bc-check-source who source)
  (unless (chan? source)
    (throw (new System.ArgumentException (str who ": expected a channel, got " (pr-str source))))))

(define (%bc-mult source setup)
  (%bc-check-source "ch/mult" source)
  (%bc-make :mult source (lambda (item) :all) false {} setup))

(define (%bc-pub key-fn args setup)
  (let (source (last args)
        options (%bc-options "ch/pub" '(:buffer-fn :ports) (take (- (count args) 1) args)))
    (%bc-check-source "ch/pub" source)
    (%bc-make :pub source key-fn true (hash-map :buffer-fn (get options :buffer-fn) :ports (get options :ports)) setup)))

(define (ch/mult source)
  "(ch/mult source) copies every item of the source channel to all of its taps, which are made with ch/tap. The mult puts an item to every tap at once and then takes the next, so a tap that is not ready holds back the others unless it is buffered. Items taken while there are no taps are dropped. The taps are closed when the source closes, with its error if it was closed with one."
  (%bc-mult source (lambda (m) nil)))

(define (ch/tap m & args)
  "(ch/tap mult [ch] [:keep-open] [:buffer n] [:overflow :block|:slide|:drop]) adds a tap to the mult and gives its channel: ch if one is given, else a new channel of the buffer n (default 0), where :overflow :slide or :drop makes a sliding or dropping buffer of at least 1. A tap sees only the items taken after it was added. With :keep-open the tap is not closed when the source closes."
  (%bc-add! "ch/tap" m :mult :all (lambda () 0) args))

(define (ch/untap m ch)
  "(ch/untap mult ch) removes the tap ch from the mult, without closing it. A put waiting for it is given up."
  (%bc-check-kind "ch/untap" m :mult)
  (%bc-remove! (get m :board) :all (lambda (e) (equals (get e :ch) ch)))
  ch)

(define (ch/untap-all m)
  "(ch/untap-all mult) removes every tap of the mult, without closing them."
  (%bc-check-kind "ch/untap-all" m :mult)
  (%bc-remove! (get m :board) :all (lambda (e) true))
  m)

(define (ch/pub key-fn & args)
  "(ch/pub key-fn [:buffer-fn f] [:ports topics] source) sends each item of the source to the subscribers of the topic (key-fn item), which are made with ch/sub. An item whose topic has none goes to the subscribers of :other, and is otherwise dropped and counted (ch/dropped). Like a mult, it puts to every subscriber at once, so a subscriber that is not ready holds back the source unless it is buffered. (f topic) gives the default buffer of the channels ch/sub makes for a topic. :ports lists the topics that may be subscribed to. The subscriptions are closed when the source closes, with its error if it was closed with one."
  (%bc-pub key-fn args (lambda (p) nil)))

(define (ch/sub p topic & args)
  "(ch/sub pub topic [ch] [:keep-open] [:buffer n] [:overflow :block|:slide|:drop]) subscribes to a topic of the pub and gives the channel of the subscription, with the same arguments as ch/tap. Without :buffer, its buffer is (buffer-fn topic) if the pub has a buffer-fn, else 0."
  (%bc-check-kind "ch/sub" p :pub)
  (let (ports (get p :ports))
    (when (and ports (not (equals topic :other)) (not (some (lambda (t) (equals t topic)) ports)))
      (throw (new System.ArgumentException (str "ch/sub: " (pr-str topic) " is not one of the topics " (pr-str ports))))))
  (%bc-add! "ch/sub" p :pub topic (lambda () (if (get p :buffer-fn) ((get p :buffer-fn) topic) 0)) args))

(define (ch/unsub p topic ch)
  "(ch/unsub pub topic ch) ends the subscription ch to the topic, without closing it."
  (%bc-check-kind "ch/unsub" p :pub)
  (%bc-remove! (get p :board) topic (lambda (e) (equals (get e :ch) ch)))
  ch)

(define (ch/unsub-all p & topic)
  "(ch/unsub-all pub [topic]) ends every subscription to the topic, or to every topic, without closing them."
  (%bc-check-kind "ch/unsub-all" p :pub)
  (if (empty? topic)
      (doseq (t (keys (deref (get p :board)))) (%bc-remove! (get p :board) t (lambda (e) true)))
      (%bc-remove! (get p :board) (first topic) (lambda (e) true)))
  p)

(define (ch/dropped p)
  "(ch/dropped pub) is how many items the pub dropped because their topic had no subscriber."
  (%bc-check-kind "ch/dropped" p :pub)
  (deref (get p :dropped)))

; What flow/start calls for a node: (run node in taps) with the edges' channels, a vector for a mult, and a map from topic
; to a vector of channels for a pub. It gives the mult or pub.
(flow/stage-run! :mult
                 (lambda (node source taps)
                   (%bc-mult source (lambda (m) (doseq (c taps) (ch/tap m c))))))

(flow/stage-run! :pub
                 (lambda (node source topics)
                   (%bc-pub (get node :fn)
                            (list :ports (get node :ports) source)
                            (lambda (p) (doseq (t (keys topics))
                                          (doseq (c (get topics t)) (ch/sub p t c)))))))

(needs processes channels servers)

; What a pump does with a value: send it, or tell it, to the pid.
(define (%forward-deliver pid tell?)
  (if tell? (lambda (v) (tell pid v)) (lambda (v) (send pid v))))

; Takes from the channel and delivers to the pid, until the channel closes, the target ends, or the pump is stopped.
; The control channel gets the exit signals of the owner and the pump's stop, and the down message of the target. A
; failure to take is the channel's error; delivering does not fail, as sending to an ended process does nothing.
(define-async (%forward-loop ch control deliver)
  (let (step (try
               (select :priority
                       ((<! control) m (list :stop m))
                       ((<! ch) v (if (nil? v) (list :closed) (list :value v))))
               (catch System.Exception e (list :error (.Message e)))))
    (if (equals (first step) :value)
        (do (deliver (second step)) (await (%forward-loop ch control deliver)))
        step)))

(define-async (%forward-pump ch pid tell? on-error on-close)
  (trap-exit true)
  (let (control (mailbox->chan '(:down :exit))
        deliver (%forward-deliver pid tell?))
    (monitor pid)
    (let (step (await (%forward-loop ch control deliver)))
      (cond
       (equals (first step) :closed)
       (do (when on-close (deliver (list :channel-closed ch))) :normal)
       (equals (first step) :error)
       (if (equals on-error :exit)
           (exit (list :channel-error (second step)))
           (do (deliver (list :channel-error ch (second step))) :normal))
       :else :normal))))

; (forward ch pid [:tell true] [:on-error :message|:exit] [:on-close true]) starts a pump process, linked to the process
; that runs forward, that takes each value of the channel and sends it to the pid, until the channel is closed, the pid
; ends, or the owner ends or (stop-forward pump) is called. It gives the pump's pid.
(define (forward ch pid & options)
  "Starts a pump, a process linked to the one that runs this, that sends each value taken from the channel to the pid, until the channel closes, the pid ends, the owner ends, or (stop-forward pump). Options: :tell true tells (so a server gets it) rather than sends; :on-error :message (default) sends (:channel-error ch message) if the channel was closed with an error, :exit ends the pump with that reason instead; :on-close true sends (:channel-closed ch) when it closes. Gives the pump's pid."
  (let (opts (apply hash-map options)
        spawn-pump (if (try (pid? (self)) (catch System.Exception e false)) spawn-link spawn))
    (unless (chan? ch) (throw (new System.ArgumentException "forward: the first argument is a channel")))
    (unless (pid? pid) (throw (new System.ArgumentException "forward: the second argument is a pid")))
    (spawn-pump %forward-pump ch pid (get opts :tell false) (get opts :on-error :message) (get opts :on-close false))))

(define (stop-forward pump)
  "Stops a pump that forward started, and lets it finish what it is doing first: it takes no more from the channel."
  (exit pump :shutdown))

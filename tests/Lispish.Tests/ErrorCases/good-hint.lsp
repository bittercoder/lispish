(define (set-volume level)
  (check-arg level (<= level 10) "a number from 0 to 10" :hint "Did you mean (set-volume 10)?")
  level)
(set-volume 11)

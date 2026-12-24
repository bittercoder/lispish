(define (set-volume level)
  (check-arg level (<= level 10) "a number from 0 to 10" :fix "10")
  level)
(set-volume 11)

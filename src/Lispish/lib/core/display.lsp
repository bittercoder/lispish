(needs output strings collections)

; Rich output. A value that is displayable has a bundle: a map of media type to text, which always has "text/plain". A
; host that can draw a media type does, and one that cannot shows the plain text.

(defprotocol Displayable
  "What can be shown as more than text. A type that has display-bundle is displayed by a host that can draw what it gives."
  (display-bundle (x) "A map of media type to text, such as text/html, which must have text/plain, the text for a host that can draw none of the others."))

; A value that is only for showing: a bundle, and an id if it is to replace what was shown with the same one.
(defrecord displayed (bundle update-id))

(extend displayed Displayable
        (display-bundle (d) (displayed-bundle d)))

(define (display mime data)
  "A value that is shown as data of a media type, such as text/html, with the data itself as the plain text."
  (displayed (if (= mime "text/plain") { "text/plain" data} {mime data "text/plain" data}) nil))

(define (show-mermaid text)
  "A value that is shown as the Mermaid diagram that the text describes, or as the text where it cannot be drawn."
  (display "text/vnd.mermaid" text))

; Values that are displayed without being of a type of their own, such as the plain maps that describe a flow: a list of
; (test bundle-function) in the order they were registered, which is asked before the protocol.
(define %display-hooks (atom '()))

(define (register-display! test bundle)
  "Makes every value for which (test value) is true displayable, as the bundle that (bundle value) gives; registering the same bundle function again replaces it. The test must not throw. For values that are plain data and so have no type to extend Displayable for."
  (swap! %display-hooks
         (lambda (hooks) (append (filter (lambda (hook) (not (equals (second hook) bundle))) hooks) (list (list test bundle))))))

(define (%display-hook value)
  (first (filter (lambda (hook) ((first hook) value)) (deref %display-hooks))))

(define (%displayable? value) (or (%display-hook value) (satisfies? Displayable value)))

(define (%bundle-of value)
  (let (hook (%display-hook value))
    (if hook ((second hook) value) (display-bundle value))))

(define (update-display id value)
  "The displayable value, shown so that it replaces what was shown before with the same id."
  (displayed (%bundle-of value) (str id)))

; The forms other than the plain text, by name, but with the images last: an image is a picture of what the others
; describe, so a host that can draw the description (a page, which draws Mermaid) takes the first, and one that is
; given pictures only (a terminal) takes them.
(define (%display-order keys)
  (let (images (filter (lambda (k) (.StartsWith k "image/")) keys))
    (concat (sort (filter (lambda (k) (not (.StartsWith k "image/"))) keys)) (sort images))))

; For a host to call: nil for a value that is not displayable, otherwise a list of its update id (or nil) and the pairs
; of media type and text, the plain text first. It is an error for the bundle to lack text/plain or to hold anything
; but text.
(define (%display-parts value)
  (when (%displayable? value)
    (let (bundle (%bundle-of value))
      (unless (and (hash-map? bundle) (string? (get bundle "text/plain")))
        (raise-error (str "display-bundle must give a map with text/plain as a string, got " (pr-str bundle))))
      (doseq (k (keys bundle))
        (unless (and (string? k) (string? (get bundle k)))
          (raise-error (str "display-bundle: media types and their data must be strings, got " (pr-str k)))))
      (list (if (displayed? value) (displayed-update-id value) nil)
            (apply list
                   (map (lambda (k) (list k (get bundle k)))
                        (cons "text/plain" (%display-order (filter (lambda (k) (not (= k "text/plain"))) (keys bundle))))))))))

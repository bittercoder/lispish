(needs output strings collections ordering)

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

(define (show-html markup)
  "A value that is shown as the HTML that the text is, or as the markup itself where it cannot be drawn. A page draws it with scripts, handlers and addresses outside the page removed."
  (display "text/html" markup))

(define (show-svg text)
  "A value that is shown as the SVG picture that the text is, or as the text where it cannot be drawn."
  (display "image/svg+xml" text))

; JSON, from data: maps (keys by their names), vectors and lists, strings, numbers, true, false and nil.
(define (%json-string s)
  (let (text (-> (str s) (.Replace "\\" "\\\\") (.Replace "\"" "\\\"") (.Replace "\n" "\\n") (.Replace "\r" "\\r") (.Replace "\t" "\\t")))
    (str "\"" (join (map (lambda (c) (let (code (System.Convert:ToInt32 c)) (if (< code 32) (str "\\u" (.ToString code "x4")) (str c)))) (.ToCharArray text))) "\"")))

; A number as JSON writes it, the same in every culture; NaN and the infinities, which JSON has no way to write, are null.
(define (%json-number x)
  (let (text (.ToString x System.Globalization.CultureInfo:InvariantCulture))
    (if (or (= text "NaN") (= text "Infinity") (= text "-Infinity")) "null" text)))

; Keys are written in the order of their names, as a map has none of its own, so that the same data is the same text.
(define (%json-key k)
  (let (text (str k))
    (if (and (keyword? k) (.StartsWith text ":")) (.Substring text 1) text)))

(define (%json x)
  (cond (nil? x) "null"
        (equals x true) "true"
        (equals x false) "false"
        (string? x) (%json-string x)
        (number? x) (%json-number x)
        (keyword? x) (%json-string (%json-key x))
        (hash-map? x) (str "{" (join "," (map (lambda (k) (str (%json-string (%json-key k)) ":" (%json (get x k)))) (sort (lambda (a b) (ordered? (%json-key a) (%json-key b))) (keys x)))) "}")
        (or (vector? x) (list? x) (instance? (typeof Lispish.ISequence) x)) (str "[" (join "," (map %json x)) "]")
        :else (%json-string (str x))))

(define (show-json data)
  "A value that is shown as JSON, which a page draws as a tree that can be opened. The data is text that is JSON already, or maps, vectors, lists, strings, numbers, booleans and nil, which are written as JSON."
  (display "application/json" (if (string? data) data (%json data))))

(define (show-table columns rows)
  "A value that is shown as a table: the names of the columns, and the rows, each a vector or list of cells. A page draws it as a table, and where it cannot it is text with the columns aligned."
  (let (heads (map str columns)
        cells (map (lambda (row) (map (lambda (i) (if (< i (count row)) (str (nth i row)) "")) (range 0 (count heads)))) rows)
        widths (map (lambda (i) (apply max (map (lambda (row) (count (nth i row))) (cons heads cells))))
                    (range 0 (count heads)))
        line (lambda (row)
               (.TrimEnd (join "  " (map (lambda (i) (pad-right (nth i widths) (nth i row))) (range 0 (count heads))))))
        bundle (str "{\"columns\":" (%json columns) ",\"rows\":" (%json rows) "}"))
    (displayed (hash-map "text/plain" (join "\n" (map line (cons heads cells))) "application/x-lispish-table" bundle) nil)))

; Pictures from bytes. A picture is told by the first bytes of it, and its data in a bundle is base64, as media types that
; are not text go.
(define (image-type bytes)
  "The media type of the picture that the bytes are, if they are a PNG, JPEG, GIF or WebP, otherwise nil."
  (when (>= (.Length bytes) 4)
    (let (head (System.Convert:ToHexString bytes 0 (min 12 (.Length bytes))))
      (cond (.StartsWith head "89504E470D0A1A0A") "image/png"
            (.StartsWith head "FFD8FF") "image/jpeg"
            (or (.StartsWith head "474946383961") (.StartsWith head "474946383761")) "image/gif"
            (and (.StartsWith head "52494646") (.EndsWith head "57454250")) "image/webp"
            :else nil))))

(define (%bytes? x) (instance? (typeof System.Byte[]) x))

(define (%decode-base64 text)
  (try (System.Convert:FromBase64String text)
    (catch System.FormatException e nil)))

(define (%image mime bytes)
  (displayed (hash-map "text/plain" (str "[" mime ", " (.Length bytes) " bytes]") mime (System.Convert:ToBase64String bytes)) nil))

(define (show-image x & more)
  "A value that is shown as a picture: (show-image bytes) or (show-image base64-text), or with the media type first, (show-image \"image/png\" data), which says it where the first bytes do not. The bytes are those of a PNG, JPEG, GIF or WebP file."
  (let (mime (when (not (empty? more)) x)
        data (if (empty? more) x (first more))
        bytes (cond (%bytes? data) data
                    (string? data) (%decode-base64 data)
                    :else nil))
    (let (found (and bytes (or mime (image-type bytes))))
      (when (and mime (not (and (string? mime) (.StartsWith mime "image/"))))
        (raise-error "show-image: the media type must be that of an image, such as image/png"))
      (when (= mime "image/svg+xml")
        (raise-error "show-image: an SVG is text, not base64; show it with show-svg"))
      (unless found
        (raise-error "show-image: expected the bytes of a PNG, JPEG, GIF or WebP picture, or text that is them in base64"))
      (%image found bytes))))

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

; Bytes that are the file of a picture are shown as one.
(register-display! (lambda (x) (and (%bytes? x) (image-type x)))
                   (lambda (bytes) (displayed-bundle (show-image bytes))))

; Pictures of ImageSharp and SkiaSharp, which are shown as PNG files.
(register-display! (lambda (x) (Lispish.ImageEncoding:IsImage x))
                   (lambda (image)
                     (let (png (Lispish.ImageEncoding:ToPng image))
                       (if png
                           (displayed-bundle (show-image png))
                           (hash-map "text/plain" (str "[" (.Name (.GetType image)) "]"))))))

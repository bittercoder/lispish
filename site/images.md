# Images and binary data

`show-image` shows the bytes of a PNG, JPEG, GIF or WebP file as a picture. It reads the type from the first bytes.

```lisp
(define bytes (System.Convert:FromBase64String "iVBORw0KGgoAAAANSUhEUgAAAEAAAABAAQMAAACQp+OdAAAABlBMVEV8bPBc0LgiB9HrAAAAGklEQVR42mNgYPj/H4IHB2NwuYaBYTR88DIA8wL/AcYaMQYAAAAASUVORK5CYII="))
(image-type bytes)
;=> "image/png"
(show-image bytes)
;=> [image/png, 101 bytes]
```

The plain text gives the type and size. A [bundle](displayables.md#bundles) holds only strings, so the picture goes in
as *base64*.

Data that isn't a picture throws when you call `show-image`:

```lisp
(show-image "this is not a picture")
;error> show-image: expected the bytes of a PNG, JPEG, GIF or WebP picture, or text that is them in base64
```

## Bytes and base64

A byte array that holds one of those four formats is displayable without `show-image`. This covers the bytes of a file
or an HTTP response. Any other byte array shows as an ordinary value.

```lisp
(System.Convert:FromBase64String "iVBORw0KGgoAAAANSUhEUgAAAEAAAABAAQMAAACQp+OdAAAABlBMVEV8bPBc0LgiB9HrAAAAGklEQVR42mNgYPj/H4IHB2NwuYaBYTR88DIA8wL/AcYaMQYAAAAASUVORK5CYII=")
;=> [image/png, 101 bytes]
```

`show-image` also takes base64 text, from a web API for example.

## Stating the media type

You can pass the media type first. It isn't checked against the data.

```lisp
(show-image "image/bmp" "Qk0=")
;=> [image/bmp, 2 bytes]
```

The type must begin `image/`. Browser pages and the terminal REPL don't draw types beyond the four above, so this is
for a host of your own. SVG is text, so use [`show-svg`](show-forms.md#svg) for it: `show-image` throws.

## .NET pictures

Picture objects from two libraries are displayable. Each is encoded as a PNG when it's shown.

- **ImageSharp**: `SixLabors.ImageSharp.Image`, of any pixel type.
- **SkiaSharp**: `SKImage` and `SKBitmap`.

```lisp no-run
(package "SixLabors.ImageSharp" "3.1.12")
(import (SixLabors.ImageSharp Image))
(define img (Image:Load "photo.jpg"))
img
```

A picture that the library can't encode, such as a disposed one, shows as its type name, such as ``[Image`1]``. It
doesn't throw.

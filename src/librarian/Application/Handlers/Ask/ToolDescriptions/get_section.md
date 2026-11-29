Read one section whole: its heading and its complete text, with the document's kind, issuer and validity.

`get_section` takes the `section_id` of a section: the id a search returned, or the `id` of a row
from `sql` on `sections`. A section already read comes back as `already_returned`, without its
text again.

It reads one section whole, by id: no query to write, no window around a match — the full text.

# Voice package: share and import a generated voice (design)

Approved in chat on 2026-12-04.

## What the user gets

- **Share** (`Udostępnij`) in a voice's ⋮ menu, for own voices with at least one language whose generation is done.
  The user confirms they have the voice owner's consent to share it, picks a file in a Save dialog, and PitChief writes
  `<name>.pcvoice` in the background.
- **Import a voice package** (`Importuj paczkę głosu…`) under the voice list: pick a `.pcvoice`, the voice appears in
  the list and can be made active. Every import makes a new voice (no overwrite).

## What is in a package

- `voice.json`: name, created, chattiness, own phrases (only those of the exported languages, with speed and expression).
- `<lang>/phrases.json` and `<lang>/*.wav` of every finished language chosen.
- **Never the sample.** An imported voice has no sample (`VoiceInfo.SampleFile` empty, `CanGenerate` false): it speaks
  on the radio, its chattiness can be changed and its own phrases can be played, but nothing can be generated for it
  (no other language, no new or edited phrase text, speed or expression).

## File format (version 1)

`"PCVOICE" 0x01` (8 bytes) · HMAC-SHA256 (32 bytes) · AES IV (16 bytes) · AES-256-CBC (PKCS7) ciphertext.
The plaintext is a sequence of entries: name (UTF-8, length-prefixed by BinaryWriter) · int64 length · bytes.
The HMAC covers IV and ciphertext (encrypt-then-MAC). Both keys come from one secret built into PitChief (HKDF-SHA256,
infos `pcvoice-enc` / `pcvoice-mac`).

**Limit, said plainly to the user:** the key ships inside PitChief, so anyone who decompiles it can open packages.
It keeps packages out of ordinary archive tools and refuses changed files; it is not DRM.

## Import checks (trust boundary)

- Magic, version and HMAC (constant-time compare) before anything is decrypted.
- Entry names: `voice.json`, or `<two lower-case letters>/<[A-Za-z0-9_-]+>.wav`, or `<lang>/phrases.json`; the full path
  must stay inside the staging folder. At most 20 000 entries and 4 GB in total.
- At least one language folder with `phrases.json`; `voice.json` with a name.
- Everything goes to a staging folder `voices\.import-<guid>` first and is moved into place only when complete; any
  failure deletes the staging folder. Errors surface as `InvalidDataException` → "not a PitChief voice package or damaged".

## Tests

Round trip without the sample; the file is neither a ZIP nor readable text; a changed byte, a foreign file and an
empty file are refused and leave nothing behind; an entry path outside the voice is refused; only the chosen
languages and their phrases are exported; an imported voice refuses changed phrase texts and is never queued for
generation; the built-in voice cannot be exported; UI: Share needs the consent box and writes the file, Import adds the
voice, an imported voice offers no generation and a read-only phrase list.

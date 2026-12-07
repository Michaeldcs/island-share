# Island Share — Android companion app

Phone side of the Dynamic Island + Huawei Share-style file sharing system.
Speaks **LocalSend Protocol v2.2** (public docs: `github.com/localsend/protocol`)
to the Windows island app. All protocol code here is our own implementation
written from those public docs — no LocalSend code was copied.

## Build & test (CI: ubuntu-latest, JDK 17)

```bash
./gradlew assembleDebug        # debug APK -> app/build/outputs/apk/debug/app-debug.apk
./gradlew testDebugUnitTest    # unit tests (fixtures only, NO live network)
```

Local `./gradlew` does NOT run in this VM (Java TCP is blocked here);
builds happen on GitHub Actions.

## Stack

- Kotlin, Jetpack Compose, Material 3 — minSdk 26, targetSdk 34
- Package `com.islandshare`, app name "Island Share"
- OkHttp 4.12.0 — the only network dependency (HTTPS client)
- **No NanoHTTPD**: the receive server is a minimal hand-rolled HTTPS
  server over `SSLSocket` (`server/ReceiveServer.kt` + `net/HttpRequestParser.kt`).
  Reason: the receive path streams multi-hundred-MB uploads straight to
  disk (no whole-file buffering), and a tiny server gives exact control
  over the LocalSend routes, the accept-before-upload handshake and the
  per-file token checks. HTTP parsing is pure and unit-tested.
- No other heavy dependencies. JSON is a hand-rolled minimal parser
  (`protocol/Json.kt`) so the protocol layer is unit-testable on the JVM
  without Android stubs.

## What it does

- **Share-sheet direct target**: one dynamic, long-lived `ShortcutManager`
  shortcut per known PC, so the PC ("Acer Nitro") appears directly in
  Gallery → Share. Tapping it starts the send immediately (progress in
  the notification). `ShareActivity` (ACTION_SEND / ACTION_SEND_MULTIPLE
  intent-filter) is the fallback: it shows a send screen listing
  discovered PCs. Discovery is kept warm from the persisted device cache.
- **Discovery**: UDP multicast `224.0.0.167:53317` announce/listen
  (`MulticastLock`), answers announces with `POST /api/localsend/v2/register`,
  plus a manual subnet sweep (legacy HTTP discovery, docs §3.2) on the
  refresh button. Self-discovery is filtered by our own fingerprint.
- **Send**: `POST /prepare-upload` then `POST /upload?sessionId&fileId&token`
  per file, streaming with progress notifications. Optional SHA-256 is
  included for files ≤ 512 MiB. Shared text becomes a small `.txt` file.
- **Receive**: embedded HTTPS server on port 53317 with a self-signed
  certificate generated once at first run in the Android Keystore and
  persisted (fingerprint = SHA-256 of the cert — never regenerated).
  First receipt from a device shows a notification with **Aceitar** /
  **Aceitar e confiar** / **Recusar**. Auto-accept is OFF by default and
  only applies to trusted devices. Received images/video go to MediaStore
  (`Download/Island Share`, visible in the Gallery); other files to
  MediaStore Downloads in the same folder. On completion: notification
  "Recebido — tocar para abrir".
- **UI (PT-BR)**: Aparelhos (discovered PCs + send), Transferências
  (history), Ajustes (device name, receive folder, auto-accept toggle
  default OFF, trusted devices, our fingerprint, background-server toggle).
  One-line failure hints when no PC is visible ("mesma Wi-Fi?",
  "PC desligado?", "rede Pública?").
- **Foreground service** (`TransferService`, `dataSync`) owns discovery,
  the receive server, send jobs and notifications; restarts at boot when
  the background server is enabled (default ON). `POST_NOTIFICATIONS` is
  requested on Android 13+.

## Contract with the Windows side (important)

- `prepare-upload` **waits up to 120 s** for the user to Accept/Reject
  before answering (200 with sessionId+tokens, or 403). The sender's HTTP
  client must use a read timeout **longer than 120 s** for this call
  (this app uses 180 s). Auto-accepted sessions (trusted device +
  auto-accept ON) answer immediately.
- In HTTPS mode the JSON `fingerprint` field is ignored by the *client*
  when verifying the server — the real fingerprint is the SHA-256 of the
  presented certificate, and this app pins to it. The *server* side cannot
  see the sender's certificate (LocalSend does not use client auth), so it
  identifies the sender by the fingerprint claimed in the JSON body.
- The JSON `version` field is `"2.0"` (protocol major.minor), even though
  the document is titled "Protocol v2.2".
- A response to an announce is only triggered when `announce` is `true`;
  replies carry `announce: false`.
- Upload bodies may arrive with `Content-Length` or chunked
  transfer-encoding — both are supported.
- `prepare-upload` error codes handled: 200 ok, 204 finished (no transfer
  needed), 400 invalid body, 401 PIN required, 403 rejected, 409 busy,
  429 too many requests, 500 server error. Upload: 422 = checksum mismatch.

## Not implemented / partial (honest list)

- **Reverse Download API** (`prepare-download` / `download`, docs §5):
  not implemented. It is only needed for receivers without the app
  (browser download); phone↔PC transfers use the Upload API.
- **PIN support**: the client can send `?pin=` on prepare-upload, but
  there is no UI to enter a PIN and the server never requires one.
- **No resume**: LocalSend v2.2 defines no resume — an interrupted
  transfer restarts from zero (documented in the spec).
- **No per-file progress in the send notification** — overall session
  progress only.
- **No live-network tests**: unit tests are fixtures only (JSON,
  protocol messages, URLs, fingerprints, HTTP parser, file-name
  sanitizing). Nothing here has been run against a real PC or the
  official LocalSend app — that needs a device + the Windows build.
- **Boot restart** relies on `BOOT_COMPLETED` + `startForegroundService`;
  some OEMs delay or block background restarts.
- **Share-sheet shortcut cap**: at most `maxShortcutCountPerActivity`
  PCs are published (queried at runtime); only devices seen in the last
  7 days are published.

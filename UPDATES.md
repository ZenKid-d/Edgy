# Edgy — Update History

## v0.4 — Yandex Music Import *(2026-05-21)*

### New Features
- **Import from Yandex Music** — OAuth sign-in via an in-app WebView2 window; access token is saved in the DPAPI-encrypted library file so it persists across restarts.
- **YandexMusicService** — communicates with `api.music.yandex.net` for liked tracks, playlists, and track metadata using only `HttpClient` + `Newtonsoft.Json` (no new dependencies).
- **Smart track matching** — `YandexImportMatcher` resolves each Yandex track to a playable Edgy track by searching YouTube Music first (artist + title similarity + duration check), falling back to SoundCloud.
- **Import dialog** (`YandexImportDialog`) — sign-in pane, playlist/liked-tracks picker, progress bar, per-track status indicator, and an unmatched-tracks list with copy-to-clipboard.
- Liked tracks are deduplicated and prepended to the library; playlists keep their original Yandex name (a " (Yandex)" suffix is added on name collision).
- Entry point: **"Import from Yandex"** button next to "New playlist" in the Playlists view.

---

## v0.3 — Fullscreen Player & Beat Visualiser *(2026-05-20)*

### New Features
- **Fullscreen now-playing view** — large cover art, waveform seek bar, and full transport controls.
- **Dot-grid beat visualiser** — tiled grid of static dots that flash white on the beat; switchable to blurred cover-art background in Settings.
- **Beat pre-analysis** (`TrackAnalysisService`) — decodes the full track in the background and builds an exact onset envelope so visualisation flashes on the actual beat; NAudio live metering is used as a fallback while analysis is still running. Animation halts when playback is paused.
- **DRM web fallback** — DRM-protected SoundCloud tracks play through the official embedded SoundCloud widget, hidden in a 1×1 WebView2 and fully driven by the native player bar (play/pause, seek, volume, next/prev).
- **Shuffle** and **3-state repeat** (Off / All / One) with persistence.
- Selecting a track from any list (search results, liked, playlist, history) now queues the whole list so Next/Previous traverse it.
- New playlists auto-name themselves "Playlist N" when no name is entered.

---

## v0.2 — Library, Playlists & Pagination *(2026-05-19)*

### New Features
- **Liked tracks** — like button on track cards, in the player bar, and in a dedicated Liked view; stored locally.
- **Playlists** — create, rename, and delete playlists; dedicated Playlists view.
- **DPAPI encryption** — the entire library (liked tracks + playlists) is encrypted with Windows DPAPI via `LibraryService`.
- **Infinite-scroll pagination** — search results for YouTube Music and SoundCloud load more tracks automatically as you scroll to the bottom (with a loading spinner).
- **Correct SoundCloud metadata** — artist and title now come from the track's own metadata instead of the uploader account name.
- **yt-dlp / ffmpeg reliability** — longer availability timeout, output draining to avoid hangs; `ffmpeg` is located explicitly (PATH + winget fallback) and passed via `--ffmpeg-location` so HLS decoding always works.
- Early DRM-fallback prototype via hidden WebView2 SoundCloud widget.

---

## v0.1 — Initial Release *(2026-05-19)*

### Core Features
- **WPF / MVVM** desktop music player for Windows.
- Stream audio from **YouTube Music** and **SoundCloud** via `yt-dlp` + `NAudio`.
- Source switcher to toggle between YouTube Music and SoundCloud.
- Full-text **search** with result cards (thumbnail, title, artist, duration).
- **Playback controls** — play/pause, seek bar, volume slider, progress display.
- **Listen history** — automatically records played tracks, persisted in SQLite via `DatabaseService`.
- **Queue** — add tracks, reorder, clear.
- **Dominant-colour theming** — `DominantColorService` extracts the accent colour from the current track's thumbnail and applies it to the glassmorphism UI.
- Dynamic glassmorphism UI defined in `Styles/Theme.xaml`.

# Edgy — Changelog

## [Unreleased] — Яндекс Музыка Import
> Commit `6474886` · 21 May 2026

### Added
- **Яндекс Музыка OAuth** — in-app WebView2 sign-in flow; access token is stored in the existing DPAPI-encrypted library file and survives restarts.
- **YandexMusicService** — talks to `api.music.yandex.net` to fetch liked tracks and user playlists via `HttpClient` + Newtonsoft.Json (no additional NuGet deps).
- **YandexImportMatcher** — resolves each Yandex track to a playable Edgy track: searches YouTube Music first (artist + title + duration similarity), falls back to SoundCloud.
- **YandexImportDialog** — step-by-step UI: sign-in pane → playlist picker → progress bar with per-track status → unmatched track list with copy-to-clipboard.
- **Import from Yandex** button in the Playlists view (next to "New playlist").

### Behaviour
- Liked tracks are deduplicated and prepended to the existing Liked collection.
- Imported playlists keep their original Yandex name; a `" (Yandex)"` suffix is appended on name collision.

---

## [0.3] — Fullscreen Now-Playing & Playback Controls
> Commit `05068b0` · 20 May 2026

### Added
- **Fullscreen now-playing** — cover art, waveform seek bar, and full transport controls.
- **Beat visualisation** — dot-grid that flashes white on the beat; selectable background: tiled dot grid or blurred cover art (Settings).
- **TrackAnalysisService** — decodes the full track in the background and builds an onset envelope for precise beat detection; NAudio live metering is used as a fallback while analysis is running. Animation pauses when playback is paused.
- **Shuffle** playback mode.
- **3-state Repeat** — Off / All / One, with persistence across sessions.
- **Context-aware queue** — selecting a track from any list (search results, Liked, playlist, history) loads the entire list into the queue so Next/Previous traverse it.
- **Auto-named playlists** — new playlists default to "Playlist N" when no name is entered.

### Changed
- DRM-protected SoundCloud tracks now play through the official embedded SoundCloud Widget in a hidden 1×1 `WebView2`, fully driven by the native player bar (play/pause, seek, volume, next/prev) via the Widget JS API.

---

## [0.2] — Library, Liked Tracks & Paginated Search
> Commit `9a1926d` · 19 May 2026

### Added
- **Liked tracks** — like button on search cards, player bar, and a dedicated Liked view; collection is stored locally encrypted with Windows DPAPI.
- **Playlists** — create, rename, and delete playlists; add/remove tracks; dedicated Playlists view.
- **LibraryService / LibraryViewModel** — unified local library backed by an encrypted JSON file.
- **Infinite-scroll pagination** — search results for both YouTube Music and SoundCloud load more tracks automatically when the user scrolls to the bottom.
- **DRM fallback** — DRM-protected SoundCloud tracks play via an embedded hidden WebView2 SoundCloud web player driven by the native player bar.

### Fixed
- yt-dlp availability check now uses a longer timeout and fully drains stdout/stderr output.
- ffmpeg is located explicitly from PATH and the winget install path and passed via `--ffmpeg-location` so HLS streams always work regardless of how the GUI process inherits its environment.
- SoundCloud tracks now use real artist/title metadata instead of the uploader account name.

---

## [0.1] — Initial Release
> Commit `40b4ad6` · 19 May 2026

### Added
- **WPF/MVVM desktop music player** targeting .NET / Windows.
- **YouTube Music** search and streaming via yt-dlp + NAudio.
- **SoundCloud** search and streaming (source switcher in the search bar).
- **Listen history** — tracks played are stored in SQLite via `DatabaseService`.
- **Playback queue** — add/remove tracks, drag-to-reorder.
- **Dynamic glassmorphism UI** — dominant colour extracted from the cover art drives the accent and background gradient in real time.
- **ThumbnailService** — lazy cover-art loading with in-memory cache.
- **DominantColorService** — extracts the dominant colour from a bitmap for theming.

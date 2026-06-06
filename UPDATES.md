# Edgy — Update History

## Update 3 — Yandex Music Import

- **OAuth sign-in via in-app WebView2** — authenticate with your Yandex account without leaving the app
- **Import liked tracks** from Яндекс Музыка into your Edgy library in one click
- **Import playlists** from Яндекс Музыка with full playlist name and track list preservation
- **Smart source matching** — `YandexImportMatcher` tries YouTube Music first, falls back to SoundCloud, so imported tracks are immediately playable
- **Per-track progress UI** — `YandexImportDialog` shows sign-in flow, live import progress, and per-track status (matched / not found)
- **Duplicate deduplication** — already-liked tracks and identically named playlists are not imported twice
- **Playlist name collision handling** — conflicting playlist names are resolved automatically

---

## Update 2 — Fullscreen & Beat Visualisation

- **Fullscreen now-playing view** — expand the player to a full-screen cover art view with one click
- **Pre-analysed beat visualisation** — `TrackAnalysisService` pre-computes an exact beat envelope offline; a tiled dot-grid overlay flashes white in sync with detected beats during playback
- **Live metering during analysis** — audio level is shown in real time while a track is being analysed
- **Configurable fullscreen background** — choose between animated dots or a blurred cover art background (setting persists across sessions)
- **Shuffle mode** — randomise playback order; state is persisted
- **3-state repeat** — cycle through Off → Repeat All → Repeat One; state is persisted
- **Context-aware queue** — selecting a track from Search, Liked, or a Playlist queues that entire list, not just the single track
- **SoundCloud DRM web fallback** — DRM-protected SoundCloud tracks now play through an embedded official SoundCloud widget (WebView2) with full native ↔ JavaScript bridge for play/pause/seek/progress

---

## Update 1 — Liked Songs, Playlists & Paginated Search

- **Liked songs** — heart any track to save it; stored encrypted with Windows DPAPI
- **Playlists** — create, rename, and delete playlists; track lists stored encrypted with Windows DPAPI
- **Dedicated Library tabs** — separate Liked and Playlists views in the main navigation
- **Infinite-scroll search pagination** — search results load 24 tracks at a time; scroll to the bottom to fetch the next page
- **Robust yt-dlp availability check** — startup detects missing or outdated yt-dlp and surfaces a clear error instead of crashing silently
- **SoundCloud reliability fixes** — improved HLS stream extraction and ffmpeg pipeline stability

---

## Initial Release

- **YouTube Music streaming** — search and stream any track via yt-dlp flat-playlist JSON parsing
- **SoundCloud streaming** — search and stream SoundCloud tracks (HLS + ffmpeg)
- **NAudio-based local playback** — gapless seek, volume control, and playback state management
- **Dynamic glassmorphism UI** — `DominantColorService` extracts the dominant colour from album art and recolours the entire background in real time
- **Queue management** — add, remove, and reorder tracks in the playback queue
- **Listen history** — recently played tracks stored in SQLite via `DatabaseService`
- **Thumbnail caching** — `ThumbnailService` lazily loads and caches album art to avoid redundant network requests

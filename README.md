# Quest Media Center 🎬🎧

A personal VR cinema and music room for Meta Quest. Your **laptop holds the movies and music**. The **Quest plays them over the USB cable** on a giant screen in a dark virtual room. You don't need Wi-Fi or a streaming service, and nothing gets copied to the headset.

- **Movies:** MP4, **MKV**, WebM and MOV, plus AVI/TS/WMV through automatic conversion.
- **Music:** MP3, **FLAC**, **M4A** (AAC/ALAC), OGG, Opus, WAV and more, with an audio-reactive visualizer ring.
- **Subtitles:** `.srt`, `.vtt` and `.ass/.ssa` files next to the video, plus **text subtitles embedded in MKV/MP4**. You can switch tracks, adjust sync (±0.25 s) and change text size. Your choice is remembered per movie.
- **Quality of life:** movies resume where you left off. There are three screen sizes (Small / Cinema / IMAX). Your files show up in the same folders you use on the laptop.

```
┌──────────── laptop ────────────┐     USB-C      ┌──────── Quest ────────┐
│ server/  (Node.js)             │  adb reverse   │ Unity app (APK)       │
│  scans your folders            │ ─────────────▶ │ http://localhost:8080 │
│  ffprobe: can Quest decode it? │                │ VideoPlayer → screen  │
│  ffmpeg:  fix it if not        │                │ subtitles, music, UI  │
└────────────────────────────────┘                └───────────────────────┘
```

## How MKV, FLAC and M4A work

**MKV** is a container, so whether it plays depends on what's inside it. The server checks every file with `ffprobe` and picks one of three paths:

| What's inside | What happens | Cost |
|---|---|---|
| H.264 / HEVC (incl. 10-bit) / VP9 / AV1 video and AAC / Opus / FLAC / MP3 / Vorbis audio | **Direct play.** The Quest's hardware decoders play the original file. | None |
| Good video but AC3 / E-AC3 / DTS / TrueHD audio (very common in MKVs), or a non-English first audio track | **Remux.** The video is copied untouched, and only the audio is converted to AAC stereo. | Seconds to about a minute, then cached |
| Video the Quest can't decode (10-bit "Hi10P" H.264, MPEG-4/XviD, VC-1…) | **Transcode** to H.264 | Slow on a laptop, then cached |

If direct play fails in the headset anyway, the app escalates on its own: direct, then remux, then transcode. You don't have to do anything.

**FLAC / M4A / Opus / WMA** are converted to **lossless 16-bit WAV** on the laptop the first time you play them, because Unity can't decode those formats itself. Hi-res files are resampled to 48 kHz, which is the Quest's output rate anyway. MP3, Ogg Vorbis and WAV play as they are.

**Subtitles** are parsed on the laptop into a simple cue list and drawn by the app on the cinema screen. Text tracks embedded in MKV/MP4 (SRT, ASS, WebVTT, mov_text) are extracted with ffmpeg once and cached. Image-based subtitles (PGS from Blu-ray rips, VobSub from DVDs) show up in the list but can't be selected yet.

> Converted files live in `server/cache/`. Delete that folder any time to reclaim space.
> To convert everything ahead of time (for example overnight), run `cd server && npm run prepare-all`.

---

## One-time setup (Windows laptop)

### 1. Headset: Developer Mode
1. Create a free developer organization at <https://developers.meta.com/horizon/> (sign in with your Meta account).
2. In the **Meta Horizon** phone app go to **Devices → your headset → Headset settings → Developer Mode → On**, then reboot the headset.

### 2. Laptop tools
| Tool | How |
|---|---|
| **Node.js LTS** | <https://nodejs.org> |
| **ffmpeg** (for MKV fixes, FLAC/M4A, embedded subs) | `winget install Gyan.FFmpeg`, then reopen the terminal. Check with `ffmpeg -version`. |
| **Unity Hub + Unity 6 LTS** | <https://unity.com/download>. When adding the editor, tick **Android Build Support** with **OpenJDK** and **Android SDK & NDK Tools**. |
| **adb** | Already included with Unity's Android module or **Meta Quest Developer Hub**. The scripts find it automatically. |

### 3. Point the server at your media
```bat
cd server
copy config.example.json config.json
notepad config.json
```
```json
{
  "videoDirs": ["D:/Movies", "D:/TV Shows", "~/Videos"],
  "musicDirs": ["D:/Music"],
  "preferredLanguages": ["en", "eng"]
}
```
Use forward slashes, or doubled backslashes (`"D:\\Movies"`). `~` means your user folder. `preferredLanguages` decides which audio track gets picked and when subtitles turn on by themselves: a forced track (for signs and foreign lines) in your language, or full subtitles when the audio isn't in your language.

### 4. Create the Unity project
1. In Unity Hub go to **New project → Unity 6 → "VR" template**. Name it **`QuestMediaCenter`** and set its location to this repo's **`unity`** folder, so you end up with `unity/QuestMediaCenter/`.
2. When it opens: **Window → Package Manager → + → Install package from disk…**, then choose `unity/com.questmediacenter.app/package.json`.
3. If Unity asks to import **TMP Essentials**, accept. You can also do it later via **Window → TextMeshPro → Import TMP Essential Resources**.
4. **File → Build Profiles → Android → Switch Platform.**
5. **Edit → Project Settings → XR Plug-in Management → Android tab**: tick **OpenXR**, then under OpenXR enable the **Meta Quest** feature group. Fix anything the Project Validation window flags (it has a "Fix All" button).
6. **Tools → Media Center → Build Scene.** This creates `Assets/QuestMediaCenter/MediaCenter.unity`, makes it the first scene in the build, and sets the Player settings the app needs: plain-HTTP to the laptop allowed, internet permission, and a package name.

## Installing it from the PC (sideloading)

Plug the Quest into the laptop with USB-C. Put the headset on and tap **Allow** on the "Allow USB debugging?" prompt. Tick "Always allow from this computer" so you only see it once.

**Option A, from Unity (easiest):** **File → Build Profiles → Android → Build And Run.** Unity builds the APK and installs it straight onto the headset.

**Option B, from an APK:** **Build** to `unity/QuestMediaCenter/Builds/QuestMediaCenter.apk`, then double-click **`scripts\install-apk.bat`**. You can also drag the APK into Meta Quest Developer Hub or SideQuest.

In the headset, the app is under **Library → (filter) Unknown Sources → Quest Media Center**.

## Every time you want to watch

1. Plug the Quest into the laptop.
2. Double-click **`scripts\start-media-center.bat`**. It runs `adb reverse tcp:8080 tcp:8080` (the USB tunnel) and starts the server.
3. Open **Quest Media Center** in the headset. The status line turns green with your video and track counts.

### Controls
| | |
|---|---|
| Trigger (laser) | Click buttons, drag the seek and volume bars |
| **A / X** | Hide or show all panels (cinema mode) |
| **B / Y** | Recenter the screen and panels in front of you |
| Right stick | Snap turn (smooth walking is off: it's a seated room) |

---

## Repo layout
```
server/                      laptop media server (Node.js, no npm install needed)
  media-server.js            entry point: node media-server.js [--prepare-all] [--config file]
  src/                       library scan, ffprobe decisions, ffmpeg jobs, subtitle parsers, HTTP API
  test/                      unit + end-to-end tests (npm test, e2e needs ffmpeg)
scripts/
  start-media-center.bat     USB tunnel + server
  install-apk.bat            sideload the APK
  find-adb.bat               locates adb (PATH, Android SDK, MQDH, SideQuest, Unity)
unity/com.questmediacenter.app/   the app as a local Unity package
  Runtime/                   MediaCenterApp (orchestrator), VideoScreenController, MusicPlayerController,
                             SubtitleRenderer, LibraryBrowser, TransportBar, AudioVisualizer, ...
  Editor/                    Tools > Media Center > Build Scene
```

### Server API (what the headset calls)
| Endpoint | Returns |
|---|---|
| `GET /api/health` | server and ffmpeg status, library counts |
| `GET /api/library[?refresh=1]` | `{ videos[], tracks[] }` with folder paths |
| `GET /api/video/:id` | playback mode (+ why), duration, subtitle tracks, default subtitle |
| `GET /api/video/:id/prepare[?force=1\|2]` | `{ state, progress, url }`, starts remux/transcode if needed |
| `GET /api/video/:id/subtitles/:n` | `{ state, cues: [{s, e, t}] }` |
| `GET /api/track/:id/prepare` | `{ state, progress, url, audioType }` (FLAC/M4A → WAV) |
| `GET /media/:id…` | the file, with HTTP Range support for seeking |

The server only listens on `127.0.0.1`, so it isn't visible to the rest of your network. The `adb reverse` tunnel is what connects the headset. For Wi-Fi instead of USB, set `"host": "0.0.0.0"` in `config.json`, then change the **Base Url** on the `MediaCenter` object in the scene to `http://<laptop-ip>:8080`.

## Troubleshooting
| Symptom | Fix |
|---|---|
| Red "Laptop not found" | Run `start-media-center.bat` again *after* plugging in, and check the headset's USB-debugging prompt. `adb devices` should list the headset as `device`, not `unauthorized`. |
| Status says "ffmpeg missing" | `winget install Gyan.FFmpeg`, reopen the terminal, restart the server. |
| An MKV says "Re-encoding…" and takes ages | It's 10-bit H.264 or an old codec, which the Quest can't decode in hardware. It's cached after the first time. Use `npm run prepare-all` to batch-convert overnight. |
| Subtitles are early or late | Use **Sync − / Sync +** (0.25 s steps, saved per movie). |
| Subtitle track says "image-based" | PGS/VobSub. Grab an `.srt` for the movie and drop it next to the file as `Movie Name.en.srt`. |
| Non-Latin titles or subtitles show □ | Add a fallback font with those glyphs to TMP Settings (**Edit → Project Settings → TextMesh Pro → Settings → Fallback Font Assets**). |
| HDR movie looks washed out | HDR10 is shown as SDR. Prefer SDR releases for now. |

## Development
```bash
cd server
npm test            # unit tests + end-to-end (generates real MKV/FLAC/M4A with ffmpeg)
node media-server.js --config path/to/test-config.json
```

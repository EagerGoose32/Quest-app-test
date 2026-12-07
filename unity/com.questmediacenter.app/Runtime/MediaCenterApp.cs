using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QuestMediaCenter
{
    /// <summary>
    /// Builds the cinema (screen, panels, visualizer) at runtime and runs the app:
    /// library -> pick a video/album -> laptop prepares it if needed -> play, with subtitles.
    ///
    /// Controller shortcuts: A / X = hide/show all panels, B / Y = recenter in front of you.
    /// (Editor: Tab / R.)
    /// </summary>
    public class MediaCenterApp : MonoBehaviour
    {
        [Header("Assigned by Tools > Media Center > Build Scene")]
        public MediaServerClient client;
        public Material screenMaterial;
        public Material barMaterial;

        struct ScreenPreset
        {
            public string name;
            public float width;
            public float distance;
            public ScreenPreset(string n, float w, float d) { name = n; width = w; distance = d; }
        }

        static readonly ScreenPreset[] Presets =
        {
            new ScreenPreset("Small", 3f, 3.5f),
            new ScreenPreset("Cinema", 8f, 8f),
            new ScreenPreset("IMAX", 16f, 11.5f),
        };

        enum Mode { Idle, Video, Music }

        const string PrefPreset = "qmc.screenPreset";
        const string PrefVolume = "qmc.volume";
        const string PrefSubSize = "qmc.subSize";

        Camera cam;
        Transform stage;
        Transform screenRoot;
        VideoScreenController video;
        MusicPlayerController music;
        SubtitleRenderer subs;
        AudioVisualizer viz;
        LibraryBrowser browser;
        TransportBar bar;

        Mode mode = Mode.Idle;
        bool built;
        bool uiHidden;
        bool libraryOpen = true;
        bool centered;
        float headHeight = 1.2f;
        int presetIndex = 1;
        float volume = 1f;
        bool libraryLoaded;
        int lastVideoCount = -1, lastTrackCount = -1;

        MediaItem currentVideo;
        VideoDetails currentDetails;
        string currentPlaybackMode;
        int forceLevel;
        int currentSubIndex = -1;
        int videoToken;
        int subToken;
        float resumeSaveTimer;
        double lastVideoTime;
        string musicStatus = "";

        InputAction toggleUiAction;
        InputAction recenterAction;

        // ------------------------------------------------------------------ setup

        void OnEnable()
        {
            toggleUiAction = new InputAction("Toggle UI", InputActionType.Button);
            toggleUiAction.AddBinding("<XRController>{LeftHand}/primaryButton");
            toggleUiAction.AddBinding("<XRController>{RightHand}/primaryButton");
            toggleUiAction.AddBinding("<Keyboard>/tab");
            toggleUiAction.performed += OnToggleUi;
            toggleUiAction.Enable();

            recenterAction = new InputAction("Recenter", InputActionType.Button);
            recenterAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
            recenterAction.AddBinding("<XRController>{RightHand}/secondaryButton");
            recenterAction.AddBinding("<Keyboard>/r");
            recenterAction.performed += OnRecenter;
            recenterAction.Enable();
        }

        void OnDisable()
        {
            if (toggleUiAction != null)
            {
                toggleUiAction.performed -= OnToggleUi;
                toggleUiAction.Disable();
                toggleUiAction.Dispose();
                toggleUiAction = null;
            }
            if (recenterAction != null)
            {
                recenterAction.performed -= OnRecenter;
                recenterAction.Disable();
                recenterAction.Dispose();
                recenterAction = null;
            }
        }

        void Start()
        {
            if (client == null) client = GetComponent<MediaServerClient>();
            if (client == null) client = gameObject.AddComponent<MediaServerClient>();
            cam = Camera.main;
            if (cam == null) cam = FindFirstObjectByType<Camera>();

            presetIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefPreset, 1), 0, Presets.Length - 1);
            volume = PlayerPrefs.GetFloat(PrefVolume, 1f);

            stage = new GameObject("Stage").transform;
            screenRoot = new GameObject("Screen").transform;
            screenRoot.SetParent(stage, false);

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Screen Surface";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(screenRoot, false);
            var mat = new Material(screenMaterial != null ? screenMaterial : FallbackMaterial());
            mat.color = Color.white;
            var quadRenderer = quad.GetComponent<Renderer>();
            quadRenderer.sharedMaterial = mat;
            quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            video = gameObject.AddComponent<VideoScreenController>();
            video.Init(quad.transform, mat);
            video.SetVolume(volume);
            video.Prepared += OnVideoPrepared;
            video.Failed += OnVideoFailed;
            video.Finished += OnVideoFinished;

            subs = gameObject.AddComponent<SubtitleRenderer>();
            subs.Init(screenRoot, cam);
            subs.SetSizeStep(PlayerPrefs.GetInt(PrefSubSize, 1));

            music = gameObject.AddComponent<MusicPlayerController>();
            music.Init(client);
            music.SetVolume(volume);
            music.TrackStarted += OnTrackStarted;
            music.Status += OnMusicStatus;
            music.QueueEnded += OnQueueEnded;

            viz = gameObject.AddComponent<AudioVisualizer>();
            viz.Init(music.Source, barMaterial != null ? barMaterial : mat, stage);

            browser = gameObject.AddComponent<LibraryBrowser>();
            browser.Build(stage, cam);
            browser.VideoChosen += PlayVideo;
            browser.TracksChosen += PlayTracks;
            browser.RefreshRequested += () => LoadLibrary(true);
            browser.CloseRequested += () =>
            {
                libraryOpen = false;
                if (mode == Mode.Idle) uiHidden = true;
                RefreshUiVisibility();
            };

            bar = gameObject.AddComponent<TransportBar>();
            bar.Build(stage, cam);
            bar.LibraryPressed += () => { libraryOpen = !libraryOpen; RefreshUiVisibility(); };
            bar.PlayPausePressed += PlayPause;
            bar.PrevPressed += () => music.Prev();
            bar.NextPressed += () => music.Next();
            bar.SkipPressed += Skip;
            bar.SeekCommitted += SeekNormalized;
            bar.SubtitlesPressed += CycleSubtitle;
            bar.SubtitleSizePressed += () =>
            {
                subs.CycleSize();
                PlayerPrefs.SetInt(PrefSubSize, subs.SizeStep);
                bar.SetSubtitleSize(SubtitleRenderer.SizeNames[subs.SizeStep]);
            };
            bar.SyncNudged += NudgeSync;
            bar.ScreenPressed += CycleScreen;
            bar.RecenterPressed += Recenter;
            bar.ShufflePressed += () => { music.ToggleShuffle(); bar.SetShuffle(music.Shuffle); };
            bar.VolumeChanged += SetVolume;
            bar.SetVolume(volume);
            bar.SetScreenLabel(Presets[presetIndex].name);
            bar.SetSubtitleSize(SubtitleRenderer.SizeNames[subs.SizeStep]);
            bar.SetSubtitleLabel("Off");
            bar.SetSync(0);

            built = true;
            ApplyLayout();
            RefreshUiVisibility();
            StartCoroutine(HealthLoop());
        }

        static Material FallbackMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Texture");
            return new Material(shader);
        }

        // ------------------------------------------------------------------ layout

        void Recenter()
        {
            if (!built || cam == null) return;
            var pos = cam.transform.position;
            headHeight = Mathf.Clamp(pos.y, 0.8f, 2.0f);
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            stage.SetPositionAndRotation(new Vector3(pos.x, 0f, pos.z), Quaternion.LookRotation(fwd.normalized, Vector3.up));
            ApplyLayout();
        }

        void ApplyLayout()
        {
            if (!built) return;
            var p = Presets[presetIndex];
            video.SetWidth(p.width);
            float h = video.ScreenHeight;
            float centerY = Mathf.Max(headHeight + 0.1f * h, h * 0.5f + 0.15f);
            screenRoot.localPosition = new Vector3(0f, centerY, p.distance);
            subs.Layout(video.ScreenWidth, video.ScreenHeight);

            browser.Canvas.transform.localPosition = new Vector3(0f, headHeight + 0.02f, 1.3f);
            browser.Canvas.transform.localRotation = Quaternion.identity;
            bar.Canvas.transform.localPosition = new Vector3(0f, headHeight - 0.5f, 0.85f);
            bar.Canvas.transform.localRotation = Quaternion.Euler(32f, 0f, 0f);
        }

        void CycleScreen()
        {
            presetIndex = (presetIndex + 1) % Presets.Length;
            PlayerPrefs.SetInt(PrefPreset, presetIndex);
            bar.SetScreenLabel(Presets[presetIndex].name);
            ApplyLayout();
        }

        void RefreshUiVisibility()
        {
            if (!built) return;
            bool showLibrary = !uiHidden && (libraryOpen || mode == Mode.Idle);
            bool showBar = !uiHidden && mode != Mode.Idle;
            browser.Canvas.gameObject.SetActive(showLibrary);
            bar.Canvas.gameObject.SetActive(showBar);
        }

        void OnToggleUi(InputAction.CallbackContext ctx)
        {
            if (!built) return;
            uiHidden = !uiHidden;
            if (!uiHidden && mode == Mode.Idle) libraryOpen = true;
            RefreshUiVisibility();
        }

        void OnRecenter(InputAction.CallbackContext ctx) => Recenter();

        // ------------------------------------------------------------------ loop

        void Update()
        {
            if (!built) return;
            if (!centered && Time.unscaledTime > 0.75f)
            {
                centered = true;
                Recenter();
            }

            if (mode == Mode.Video)
            {
                double len = video.Length > 0 ? video.Length : (currentDetails != null ? currentDetails.duration : 0);
                if (video.HasVideo)
                {
                    lastVideoTime = video.Time;
                    subs.Tick(video.Time);
                    resumeSaveTimer += Time.unscaledDeltaTime;
                    if (resumeSaveTimer > 5f)
                    {
                        resumeSaveTimer = 0f;
                        ResumeStore.SetPosition(currentVideo.id, video.Time, len);
                    }
                }
                bar.SetTime(lastVideoTime, len);
                bar.SetPlaying(video.IsPlaying);
            }
            else if (mode == Mode.Music)
            {
                bar.SetTime(music.Time, music.Length);
                bar.SetPlaying(!music.IsPaused);
            }
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) SaveVideoPosition();
        }

        void OnApplicationQuit() => SaveVideoPosition();

        void SaveVideoPosition()
        {
            if (mode == Mode.Video && currentVideo != null && video != null && video.HasVideo)
            {
                ResumeStore.SetPosition(currentVideo.id, video.Time, video.Length);
            }
            ResumeStore.Save();
        }

        // ------------------------------------------------------------------ server / library

        IEnumerator HealthLoop()
        {
            while (true)
            {
                HealthInfo h = null;
                yield return client.GetJson<HealthInfo>("/api/health", x => h = x, _ => { }, 3);
                bool ok = h != null && h.ok;
                if (ok)
                {
                    string msg = $"Laptop connected · {h.videos} videos · {h.tracks} tracks";
                    if (!h.ffmpeg) msg += " · <color=#ffb060>ffmpeg missing</color>";
                    browser.SetStatus(msg, true);
                    if (!libraryLoaded || h.videos != lastVideoCount || h.tracks != lastTrackCount) LoadLibrary(false);
                    lastVideoCount = h.videos;
                    lastTrackCount = h.tracks;
                }
                else
                {
                    browser.SetStatus("Laptop not found: plug in USB and run start-media-center.bat", false);
                }
                yield return new WaitForSecondsRealtime(ok ? 5f : 2f);
            }
        }

        void LoadLibrary(bool refresh)
        {
            if (refresh) browser.SetStatus("Rescanning folders on the laptop…", true);
            client.Get<LibraryResponse>(
                refresh ? "/api/library?refresh=1" : "/api/library",
                lib =>
                {
                    libraryLoaded = true;
                    lastVideoCount = lib.videos != null ? lib.videos.Length : 0;
                    lastTrackCount = lib.tracks != null ? lib.tracks.Length : 0;
                    browser.SetLibrary(lib);
                    if (refresh) browser.SetStatus($"Laptop connected · {lastVideoCount} videos · {lastTrackCount} tracks", true);
                },
                err => browser.SetStatus("Couldn't load library: " + err, false),
                180);
        }

        // ------------------------------------------------------------------ common controls

        void StopAll()
        {
            SaveVideoPosition();
            videoToken++;
            subToken++;
            video.Stop();
            music.Stop();
            viz.SetActive(false);
            subs.Clear();
            subs.SetInfo("");
            currentVideo = null;
            currentDetails = null;
            currentSubIndex = -1;
            lastVideoTime = 0;
            mode = Mode.Idle;
        }

        void PlayPause()
        {
            if (mode == Mode.Video)
            {
                video.TogglePause();
                if (!video.IsPlaying) SaveVideoPosition();
            }
            else if (mode == Mode.Music)
            {
                music.TogglePause();
            }
        }

        void Skip(float seconds)
        {
            if (mode == Mode.Video) video.Seek(video.Time + seconds);
            else if (mode == Mode.Music) music.Seek(music.Time + seconds);
        }

        void SeekNormalized(float t)
        {
            if (mode == Mode.Video)
            {
                double len = video.Length > 0 ? video.Length : (currentDetails != null ? currentDetails.duration : 0);
                if (len > 0) video.Seek(t * len);
            }
            else if (mode == Mode.Music && music.Length > 0)
            {
                music.Seek(t * music.Length);
            }
        }

        void SetVolume(float v)
        {
            volume = v;
            video.SetVolume(v);
            music.SetVolume(v);
            PlayerPrefs.SetFloat(PrefVolume, v);
        }

        // ------------------------------------------------------------------ video

        void PlayVideo(MediaItem item)
        {
            StopAll();
            mode = Mode.Video;
            currentVideo = item;
            forceLevel = 0;
            libraryOpen = false;
            uiHidden = false;
            bar.SetMusicMode(false);
            bar.SetTitle(UIFactory.Escape(item.title));
            bar.SetSubtitleLabel("…");
            video.SetScreenVisible(true);
            subs.Offset = ResumeStore.GetSync(item.id);
            bar.SetSync(subs.Offset);
            subs.SetInfo("Opening…");
            RefreshUiVisibility();
            StartCoroutine(VideoFlow(item, ++videoToken));
        }

        IEnumerator VideoFlow(MediaItem item, int token)
        {
            VideoDetails details = null;
            string error = null;
            yield return client.GetJson<VideoDetails>($"/api/video/{item.id}", d => details = d, e => error = e, 30);
            if (token != videoToken) yield break;
            if (details == null)
            {
                ShowVideoError(error);
                yield break;
            }
            currentDetails = details;

            int choice = ResumeStore.GetSubtitleChoice(item.id);
            if (choice == -2) choice = details.defaultSubtitle;
            SelectSubtitle(choice, false);

            yield return PrepareAndPlay(item, token, ResumeStore.GetPosition(item.id));
        }

        IEnumerator PrepareAndPlay(MediaItem item, int token, double startAt)
        {
            PrepareStatus ready = null;
            while (true)
            {
                PrepareStatus st = null;
                string error = null;
                yield return client.GetJson<PrepareStatus>($"/api/video/{item.id}/prepare?force={forceLevel}", s => st = s, e => error = e, 30);
                if (token != videoToken) yield break;
                if (st == null)
                {
                    ShowVideoError(error);
                    yield break;
                }
                if (st.state == "ready")
                {
                    ready = st;
                    break;
                }
                if (st.state == "error")
                {
                    ShowVideoError(st.error);
                    yield break;
                }
                subs.SetInfo(PrepareMessage(st));
                yield return new WaitForSecondsRealtime(0.75f);
                if (token != videoToken) yield break;
            }

            currentPlaybackMode = ready.mode;
            subs.SetInfo(startAt > 1 ? $"Resuming at {UIFactory.FormatTime(startAt)}…" : "Loading…");
            video.PlayUrl(client.Url(ready.url), startAt);
        }

        string PrepareMessage(PrepareStatus st)
        {
            string ext = currentVideo != null ? currentVideo.ext.ToUpperInvariant() : "video";
            string pct = st.progress > 0 ? $" {st.progress * 100f:0}%" : "";
            string reason = UIFactory.Escape(st.reason ?? "");
            if (st.state == "queued")
                return "Waiting for another conversion to finish…\n<size=55%>Only one runs at a time on the laptop.</size>";
            if (st.mode == "transcode")
                return $"Re-encoding video for the Quest…{pct}\n<size=55%>{reason}</size>\n<size=45%>This takes a while, but it's cached afterwards. Tip: run \"npm run prepare-all\" overnight.</size>";
            return $"Getting this {ext} ready for the Quest…{pct}\n<size=55%>{reason}: video copied untouched, audio converted</size>\n<size=45%>One-time only, it's cached on the laptop.</size>";
        }

        void OnVideoPrepared(double length)
        {
            subs.SetInfo("");
            ApplyLayout(); // aspect ratio is known now
            bar.SetPlaying(true);
        }

        void OnVideoFailed(string message)
        {
            if (mode != Mode.Video || currentVideo == null) return;
            // Escalate: direct -> remux (fix container/audio) -> transcode (fix video codec) -> give up.
            int next = currentPlaybackMode == "direct" ? 1 : currentPlaybackMode == "remux" ? 2 : 3;
            if (next > 2)
            {
                ShowVideoError(message);
                return;
            }
            forceLevel = next;
            Debug.LogWarning($"[MediaCenter] Playback failed ({currentPlaybackMode}): {message}. Retrying with force={forceLevel}.");
            subs.SetInfo(next == 1 ? "Quest couldn't open it directly, converting on the laptop…" : "Still no luck, re-encoding the video on the laptop…");
            StartCoroutine(PrepareAndPlay(currentVideo, ++videoToken, lastVideoTime));
        }

        void OnVideoFinished()
        {
            if (currentVideo != null) ResumeStore.ClearPosition(currentVideo.id);
            uiHidden = false;
            libraryOpen = true;
            RefreshUiVisibility();
        }

        void ShowVideoError(string message)
        {
            subs.SetInfo($"<color=#ff7a70>Can't play this video</color>\n<size=55%>{UIFactory.Escape(message ?? "unknown error")}</size>");
            uiHidden = false;
            libraryOpen = true;
            RefreshUiVisibility();
        }

        // ------------------------------------------------------------------ subtitles

        void CycleSubtitle()
        {
            if (mode != Mode.Video || currentDetails == null) return;
            var list = currentDetails.subtitles;
            if (list == null || list.Length == 0)
            {
                bar.SetSubtitleLabel("none found");
                return;
            }
            int idx = currentSubIndex;
            for (int step = 0; step <= list.Length; step++)
            {
                idx++;
                if (idx >= list.Length) { idx = -1; break; }
                if (list[idx].supported) break;
            }
            SelectSubtitle(idx, true);
        }

        void SelectSubtitle(int index, bool save)
        {
            subToken++;
            subs.Clear();
            var list = currentDetails != null ? currentDetails.subtitles : null;
            int count = list != null ? list.Length : 0;
            if (index < 0 || index >= count || !list[index].supported) index = -1;
            currentSubIndex = index;
            if (save && currentVideo != null) ResumeStore.SetSubtitleChoice(currentVideo.id, index);

            if (index < 0)
            {
                bar.SetSubtitleLabel(count == 0 ? "none found" : "Off");
                return;
            }
            bar.SetSubtitleLabel(UIFactory.Escape(list[index].label) + " (loading)");
            StartCoroutine(LoadSubtitles(currentVideo.id, list[index], subToken));
        }

        IEnumerator LoadSubtitles(string videoId, SubtitleTrackInfo track, int token)
        {
            while (true)
            {
                SubtitleResponse r = null;
                string error = null;
                yield return client.GetJson<SubtitleResponse>($"/api/video/{videoId}/subtitles/{track.index}", x => r = x, e => error = e, 120);
                if (token != subToken) yield break;
                if (r == null || r.state == "error")
                {
                    bar.SetSubtitleLabel(UIFactory.Escape(track.label) + " (failed)");
                    Debug.LogWarning("[MediaCenter] Subtitle load failed: " + (error ?? r?.error));
                    yield break;
                }
                if (r.state == "ready")
                {
                    subs.SetCues(r.cues);
                    bar.SetSubtitleLabel(UIFactory.Escape(track.label));
                    yield break;
                }
                bar.SetSubtitleLabel(UIFactory.Escape(track.label) + " (extracting…)");
                yield return new WaitForSecondsRealtime(0.5f);
                if (token != subToken) yield break;
            }
        }

        void NudgeSync(float delta)
        {
            if (mode != Mode.Video || currentVideo == null) return;
            subs.Offset = Mathf.Round((subs.Offset + delta) * 100f) / 100f;
            ResumeStore.SetSync(currentVideo.id, subs.Offset);
            bar.SetSync(subs.Offset);
        }

        // ------------------------------------------------------------------ music

        void PlayTracks(List<MediaItem> tracks, int start, bool shuffle)
        {
            if (tracks == null || tracks.Count == 0) return;
            StopAll();
            mode = Mode.Music;
            uiHidden = false;
            bar.SetMusicMode(true);
            bar.SetShuffle(shuffle);
            video.SetScreenVisible(false);
            viz.SetActive(true);
            music.PlayQueue(tracks, start, shuffle);
            RefreshUiVisibility();
        }

        void OnTrackStarted(MediaItem item, int pos, int count)
        {
            musicStatus = "";
            UpdateMusicTitle();
            string[] parts = (item.dir ?? "").Split('/');
            string where = parts.Length >= 2 ? parts[parts.Length - 2] + " · " + parts[parts.Length - 1] : item.dir;
            subs.SetInfo($"<b>{UIFactory.Escape(item.title)}</b>\n<size=55%><color=#9aa3b5>{UIFactory.Escape(where)}</color></size>\n<size=40%><color=#6f7890>{pos + 1} / {count}</color></size>");
        }

        void OnMusicStatus(string status)
        {
            musicStatus = status ?? "";
            UpdateMusicTitle();
        }

        void UpdateMusicTitle()
        {
            if (mode != Mode.Music || music.Current == null) return;
            string t = UIFactory.Escape(music.Current.title);
            if (!string.IsNullOrEmpty(musicStatus)) t += $"  <color=#9aa3b5><size=80%>{UIFactory.Escape(musicStatus)}</size></color>";
            bar.SetTitle(t);
        }

        void OnQueueEnded()
        {
            mode = Mode.Idle;
            viz.SetActive(false);
            subs.SetInfo("");
            libraryOpen = true;
            RefreshUiVisibility();
        }
    }
}

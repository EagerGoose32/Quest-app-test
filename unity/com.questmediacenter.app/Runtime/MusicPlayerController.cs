using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace QuestMediaCenter
{
    /// <summary>
    /// Plays a queue of tracks. MP3 / Ogg Vorbis / WAV are fetched as-is; FLAC, M4A (AAC/ALAC), Opus etc.
    /// are converted on the laptop to lossless 16-bit WAV first (cached there, so it's one-time per track).
    /// Tracks are fully downloaded before playing (fast over USB) so seeking is instant.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class MusicPlayerController : MonoBehaviour
    {
        public event Action<MediaItem, int, int> TrackStarted; // item, position in queue, queue length
        public event Action<string> Status;                    // loading / error text (empty = clear)
        public event Action QueueEnded;

        public AudioSource Source { get; private set; }
        public MediaItem Current { get; private set; }
        public bool IsActive => queue.Count > 0;
        public bool IsPaused { get; private set; }
        public bool IsPlaying => Source != null && Source.isPlaying;
        public bool Shuffle { get; private set; }
        public double Time => Source != null && Source.clip != null ? Source.time : 0;
        public double Length => Source != null && Source.clip != null ? Source.clip.length : 0;

        MediaServerClient client;
        readonly List<MediaItem> queue = new List<MediaItem>();
        readonly List<int> order = new List<int>();
        int orderPos;
        int loadToken;
        bool loading;
        bool startedPlaying;
        int consecutiveFailures;

        public void Init(MediaServerClient serverClient)
        {
            client = serverClient;
            Source = GetComponent<AudioSource>();
            Source.playOnAwake = false;
            Source.loop = false;
            Source.spatialBlend = 0f;
        }

        public void PlayQueue(IList<MediaItem> tracks, int startIndex, bool shuffle)
        {
            queue.Clear();
            queue.AddRange(tracks);
            Shuffle = shuffle;
            BuildOrder(Mathf.Clamp(startIndex, 0, Mathf.Max(0, queue.Count - 1)));
            consecutiveFailures = 0;
            PlayAt(0);
        }

        public void ToggleShuffle()
        {
            if (queue.Count == 0) return;
            Shuffle = !Shuffle;
            int currentIndex = order.Count > 0 ? order[orderPos] : 0;
            BuildOrder(currentIndex);
            orderPos = 0;
        }

        public void Next()
        {
            if (queue.Count == 0) return;
            if (orderPos + 1 >= order.Count)
            {
                Stop();
                QueueEnded?.Invoke();
                return;
            }
            PlayAt(orderPos + 1);
        }

        public void Prev()
        {
            if (queue.Count == 0) return;
            if (Time > 3 || orderPos == 0)
            {
                Seek(0);
                return;
            }
            PlayAt(orderPos - 1);
        }

        public void TogglePause()
        {
            if (Source.clip == null) return;
            if (IsPaused)
            {
                Source.UnPause();
                IsPaused = false;
            }
            else
            {
                Source.Pause();
                IsPaused = true;
            }
        }

        public void Seek(double seconds)
        {
            if (Source.clip == null) return;
            Source.time = Mathf.Clamp((float)seconds, 0f, Mathf.Max(0f, Source.clip.length - 0.05f));
        }

        public void SetVolume(float v) => Source.volume = Mathf.Clamp01(v);

        public void Stop()
        {
            loadToken++;
            loading = false;
            startedPlaying = false;
            IsPaused = false;
            if (Source != null)
            {
                Source.Stop();
                var old = Source.clip;
                Source.clip = null;
                if (old != null) Destroy(old);
            }
            queue.Clear();
            order.Clear();
            Current = null;
            Status?.Invoke("");
        }

        void BuildOrder(int first)
        {
            order.Clear();
            for (int i = 0; i < queue.Count; i++) order.Add(i);
            if (Shuffle)
            {
                for (int i = order.Count - 1; i > 0; i--)
                {
                    int j = UnityEngine.Random.Range(0, i + 1);
                    int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
                }
                int at = order.IndexOf(first);
                if (at > 0) { order[at] = order[0]; order[0] = first; }
            }
            else
            {
                order.RemoveRange(0, first); // continue from the chosen track to the end of the folder
            }
            orderPos = 0;
        }

        void PlayAt(int pos)
        {
            if (pos < 0 || pos >= order.Count) return;
            orderPos = pos;
            var item = queue[order[pos]];
            StartCoroutine(LoadAndPlay(item, ++loadToken));
        }

        IEnumerator LoadAndPlay(MediaItem item, int token)
        {
            loading = true;
            startedPlaying = false;
            IsPaused = false;
            Current = item;
            Source.Stop();
            TrackStarted?.Invoke(item, orderPos, order.Count);
            Status?.Invoke("Loading…");

            // 1) Ask the laptop to get the track ready (instant for MP3/OGG/WAV, converts FLAC/M4A).
            PrepareStatus prep = null;
            string error = null;
            while (true)
            {
                PrepareStatus st = null;
                string err = null;
                yield return client.GetJson<PrepareStatus>($"/api/track/{item.id}/prepare", s => st = s, e => err = e);
                if (token != loadToken) yield break;
                if (err != null) { error = err; break; }
                if (st.state == "ready") { prep = st; break; }
                if (st.state == "error") { error = st.error; break; }
                Status?.Invoke(st.progress > 0 ? $"Converting {item.ext.ToUpperInvariant()} on laptop… {st.progress * 100f:0}%" : $"Converting {item.ext.ToUpperInvariant()} on laptop…");
                yield return new WaitForSecondsRealtime(0.4f);
                if (token != loadToken) yield break;
            }

            if (prep == null)
            {
                yield return Fail(item, error, token);
                yield break;
            }

            // 2) Download + decode.
            AudioType type = ParseAudioType(prep.audioType);
            using (var req = UnityWebRequestMultimedia.GetAudioClip(client.Url(prep.url), type))
            {
                var dh = (DownloadHandlerAudioClip)req.downloadHandler;
                dh.streamAudio = false;
                dh.compressed = type != AudioType.WAV; // keep MP3/Vorbis compressed in memory
                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    if (token != loadToken) { req.Abort(); yield break; }
                    Status?.Invoke($"Loading… {req.downloadProgress * 100f:0}%");
                    yield return null;
                }
                if (token != loadToken) yield break;
                if (req.result != UnityWebRequest.Result.Success)
                {
                    yield return Fail(item, req.error, token);
                    yield break;
                }

                AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null || clip.length <= 0)
                {
                    yield return Fail(item, "couldn't decode audio", token);
                    yield break;
                }
                clip.name = item.title;

                var old = Source.clip;
                Source.clip = clip;
                if (old != null && old != clip) Destroy(old);
            }

            loading = false;
            consecutiveFailures = 0;
            Source.Play();
            startedPlaying = true;
            Status?.Invoke("");
        }

        IEnumerator Fail(MediaItem item, string error, int token)
        {
            loading = false;
            consecutiveFailures++;
            Status?.Invoke($"Can't play {item.title}: {error}");
            yield return new WaitForSecondsRealtime(2f);
            if (token != loadToken) yield break;
            if (consecutiveFailures < queue.Count) Next();
        }

        static AudioType ParseAudioType(string t)
        {
            switch (t)
            {
                case "MPEG": return AudioType.MPEG;
                case "OGGVORBIS": return AudioType.OGGVORBIS;
                default: return AudioType.WAV;
            }
        }

        void Update()
        {
            // Auto-advance when a track ends (but not when the app is merely backgrounded).
            if (!startedPlaying || loading || IsPaused || Source.clip == null || !Application.isFocused) return;
            if (!Source.isPlaying && (Source.timeSamples == 0 || Source.timeSamples >= Source.clip.samples - 1))
            {
                startedPlaying = false;
                Next();
            }
        }
    }
}

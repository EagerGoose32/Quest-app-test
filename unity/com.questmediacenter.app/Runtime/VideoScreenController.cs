using System;
using UnityEngine;
using UnityEngine.Video;

namespace QuestMediaCenter
{
    /// <summary>
    /// Plays a URL from the laptop on the big screen. Uses Unity's VideoPlayer, which on Quest hands the
    /// stream to Android's hardware decoders — that's what lets MKV/MP4/WebM with H.264/HEVC/VP9 play natively.
    /// </summary>
    public class VideoScreenController : MonoBehaviour
    {
        public event Action<double> Prepared;   // arg = length in seconds
        public event Action<string> Failed;
        public event Action Finished;

        public VideoPlayer Player { get; private set; }
        public bool HasVideo { get; private set; }
        public bool IsPlaying => Player != null && Player.isPlaying;
        public double Time => Player != null ? Player.time : 0;
        public double Length => Player != null ? Player.length : 0;
        public float Aspect { get; private set; } = 16f / 9f;
        public float ScreenWidth { get; private set; } = 8f;
        public float ScreenHeight => ScreenWidth / Aspect;

        Transform quad;
        Renderer quadRenderer;
        Material material;
        RenderTexture renderTexture;
        double pendingStart;
        float prepareDeadline;
        bool preparing;
        float volume = 1f;

        public void Init(Transform screenQuad, Material screenMaterial)
        {
            quad = screenQuad;
            quadRenderer = screenQuad.GetComponent<Renderer>();
            material = screenMaterial;
            ShowBlack();

            Player = gameObject.AddComponent<VideoPlayer>();
            Player.playOnAwake = false;
            Player.source = VideoSource.Url;
            Player.renderMode = VideoRenderMode.RenderTexture;
            Player.audioOutputMode = VideoAudioOutputMode.Direct;
            Player.waitForFirstFrame = true;
            Player.skipOnDrop = true;
            Player.isLooping = false;
            Player.prepareCompleted += OnPrepared;
            Player.errorReceived += OnError;
            Player.loopPointReached += OnLoopPoint;
            SetWidth(ScreenWidth);
        }

        public void PlayUrl(string url, double startAt)
        {
            Stop();
            pendingStart = startAt;
            preparing = true;
            prepareDeadline = UnityEngine.Time.unscaledTime + 30f;
            Player.url = url;
            Player.Prepare();
        }

        public void Stop()
        {
            preparing = false;
            HasVideo = false;
            if (Player != null)
            {
                Player.Stop();
                Player.targetTexture = null;
            }
            if (renderTexture != null)
            {
                renderTexture.Release();
                Destroy(renderTexture);
                renderTexture = null;
            }
            ShowBlack();
        }

        public void TogglePause()
        {
            if (!HasVideo) return;
            if (Player.isPlaying) Player.Pause();
            else Player.Play();
        }

        public void Pause()
        {
            if (HasVideo && Player.isPlaying) Player.Pause();
        }

        public void Seek(double seconds)
        {
            if (!HasVideo || !Player.canSetTime) return;
            double len = Player.length;
            Player.time = Math.Max(0, len > 0 ? Math.Min(seconds, len - 0.5) : seconds);
        }

        public void SetVolume(float v)
        {
            volume = Mathf.Clamp01(v);
            if (Player == null) return;
            for (ushort i = 0; i < Player.audioTrackCount; i++) Player.SetDirectAudioVolume(i, volume);
        }

        public void SetWidth(float width)
        {
            ScreenWidth = width;
            if (quad != null) quad.localScale = new Vector3(ScreenWidth, ScreenHeight, 1f);
        }

        public void SetScreenVisible(bool visible)
        {
            if (quadRenderer != null) quadRenderer.enabled = visible;
        }

        void Update()
        {
            if (preparing && UnityEngine.Time.unscaledTime > prepareDeadline)
            {
                preparing = false;
                Player.Stop();
                Failed?.Invoke("timed out opening the video stream");
            }
        }

        void OnPrepared(VideoPlayer vp)
        {
            if (!preparing) return;
            preparing = false;

            int w = (int)vp.width;
            int h = (int)vp.height;
            if (w <= 0 || h <= 0)
            {
                w = 1920;
                h = 1080;
            }
            float par = vp.pixelAspectRatioDenominator > 0
                ? (float)vp.pixelAspectRatioNumerator / vp.pixelAspectRatioDenominator
                : 1f;
            if (par <= 0.01f) par = 1f;
            Aspect = w * par / h;
            SetWidth(ScreenWidth);

            renderTexture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            renderTexture.name = "VideoRT";
            renderTexture.Create();
            vp.targetTexture = renderTexture;
            material.mainTexture = renderTexture;

            // The server guarantees the wanted audio language is track 0 (it remuxes otherwise).
            for (ushort i = 0; i < vp.audioTrackCount; i++) vp.SetDirectAudioVolume(i, volume);

            if (pendingStart > 1 && vp.canSetTime) vp.time = pendingStart;
            HasVideo = true;
            vp.Play();
            Prepared?.Invoke(vp.length);
        }

        void OnError(VideoPlayer vp, string message)
        {
            bool wasActive = preparing || HasVideo;
            preparing = false;
            HasVideo = false;
            if (wasActive) Failed?.Invoke(message);
        }

        void OnLoopPoint(VideoPlayer vp)
        {
            if (HasVideo) Finished?.Invoke();
        }

        void ShowBlack()
        {
            if (material != null) material.mainTexture = Texture2D.blackTexture;
        }

        void OnDestroy()
        {
            if (renderTexture != null)
            {
                renderTexture.Release();
                Destroy(renderTexture);
            }
        }
    }
}

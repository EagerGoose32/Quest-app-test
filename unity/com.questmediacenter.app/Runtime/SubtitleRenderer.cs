using System.Text;
using TMPro;
using UnityEngine;

namespace QuestMediaCenter
{
    /// <summary>
    /// Draws subtitle cues on the lower part of the cinema screen, synced to the video clock.
    /// Cues arrive pre-parsed from the laptop (SRT/VTT/ASS/embedded all become the same list).
    /// </summary>
    public class SubtitleRenderer : MonoBehaviour
    {
        const float CanvasWidth = 1920f;
        const float BaseFontSize = 50f;

        public static readonly float[] SizeSteps = { 0.8f, 1f, 1.25f, 1.55f };
        public static readonly string[] SizeNames = { "S", "M", "L", "XL" };

        /// <summary>Seconds added to the video clock before lookup. Positive = subtitles appear later.</summary>
        public float Offset { get; set; }
        public int SizeStep { get; private set; } = 1;
        public bool HasCues => cues != null && cues.Length > 0;

        SubtitleCue[] cues;
        TextMeshProUGUI text;
        TextMeshProUGUI infoText;
        RectTransform canvasRt;
        int lastSignature = int.MinValue;
        readonly StringBuilder sb = new StringBuilder(256);

        public void Init(Transform screenRoot, Camera cam)
        {
            var canvas = UIFactory.WorldCanvas("Screen Overlay", screenRoot, new Vector2(CanvasWidth, 1080), 0.001f, cam, false);
            canvas.sortingOrder = 5;
            canvasRt = (RectTransform)canvas.transform;
            canvasRt.localPosition = new Vector3(0, 0, -0.02f);

            text = UIFactory.Label(canvasRt, "", BaseFontSize, TextAlignmentOptions.Bottom);
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            text.outlineWidth = 0.22f;
            text.outlineColor = new Color32(0, 0, 0, 255);
            text.rectTransform.anchorMin = new Vector2(0.08f, 0.05f);
            text.rectTransform.anchorMax = new Vector2(0.92f, 0.45f);
            text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;

            infoText = UIFactory.Label(canvasRt, "", 64, TextAlignmentOptions.Center);
            infoText.textWrappingMode = TextWrappingModes.Normal;
            infoText.overflowMode = TextOverflowModes.Overflow;
            UIFactory.Stretch(infoText.rectTransform, 120, 120, 120, 120);
        }

        /// <summary>Matches the overlay to the screen size (world meters).</summary>
        public void Layout(float screenWidth, float screenHeight)
        {
            if (canvasRt == null || screenWidth <= 0) return;
            float scale = screenWidth / CanvasWidth;
            canvasRt.localScale = Vector3.one * scale;
            canvasRt.sizeDelta = new Vector2(CanvasWidth, CanvasWidth * screenHeight / screenWidth);
        }

        public void SetCues(SubtitleCue[] newCues)
        {
            cues = newCues;
            lastSignature = int.MinValue;
            if (text != null) text.text = "";
        }

        public void Clear() => SetCues(null);

        public void CycleSize()
        {
            SizeStep = (SizeStep + 1) % SizeSteps.Length;
            if (text != null) text.fontSize = BaseFontSize * SizeSteps[SizeStep];
        }

        public void SetSizeStep(int step)
        {
            SizeStep = Mathf.Clamp(step, 0, SizeSteps.Length - 1);
            if (text != null) text.fontSize = BaseFontSize * SizeSteps[SizeStep];
        }

        /// <summary>Big centred message on the screen (loading progress, errors, now-playing for music).</summary>
        public void SetInfo(string message)
        {
            if (infoText != null) infoText.text = message ?? "";
        }

        public void Tick(double videoTime)
        {
            if (text == null) return;
            if (cues == null || cues.Length == 0)
            {
                if (lastSignature != 0) { text.text = ""; lastSignature = 0; }
                return;
            }

            double t = videoTime - Offset;

            // Last cue starting at or before t (cues are sorted by start time).
            int lo = 0, hi = cues.Length - 1, last = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (cues[mid].s <= t) { last = mid; lo = mid + 1; }
                else hi = mid - 1;
            }

            // Overlapping cues: walk back a little to collect every active one.
            int signature = 17;
            int activeCount = 0;
            for (int i = last; i >= 0 && i > last - 24; i--)
            {
                if (cues[i].e > t)
                {
                    signature = signature * 31 + i;
                    activeCount++;
                }
            }
            if (activeCount == 0) signature = 0;
            if (signature == lastSignature) return;
            lastSignature = signature;

            if (activeCount == 0)
            {
                text.text = "";
                return;
            }

            sb.Clear();
            for (int i = Mathf.Max(0, last - 23); i <= last; i++)
            {
                if (cues[i].e <= t) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(cues[i].t);
            }
            text.text = sb.ToString();
        }
    }
}

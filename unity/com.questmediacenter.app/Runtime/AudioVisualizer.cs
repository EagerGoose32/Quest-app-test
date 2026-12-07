using UnityEngine;

namespace QuestMediaCenter
{
    /// <summary>A ring of glowing bars around the listener that reacts to the music's spectrum.</summary>
    public class AudioVisualizer : MonoBehaviour
    {
        public int barCount = 72;
        public float radius = 4.5f;
        public float maxHeight = 2.6f;
        public float barWidth = 0.16f;
        public float rotateSpeed = 3f; // degrees per second

        AudioSource source;
        Transform ring;
        Transform[] bars;
        float[] heights;
        readonly float[] spectrum = new float[1024];
        int[] binStart;
        int[] binEnd;
        bool active;
        float fade;

        public void Init(AudioSource audioSource, Material barMaterial, Transform parent)
        {
            source = audioSource;
            ring = new GameObject("Visualizer Ring").transform;
            ring.SetParent(parent, false);
            bars = new Transform[barCount];
            heights = new float[barCount];
            binStart = new int[barCount];
            binEnd = new int[barCount];

            // Logarithmic frequency bands (~40 Hz .. 16 kHz) so bass and treble both get room.
            float nyquist = AudioSettings.outputSampleRate * 0.5f;
            float fMin = 40f, fMax = Mathf.Min(16000f, nyquist * 0.95f);
            int half = barCount / 2;
            for (int i = 0; i < half; i++)
            {
                float f0 = fMin * Mathf.Pow(fMax / fMin, i / (float)half);
                float f1 = fMin * Mathf.Pow(fMax / fMin, (i + 1) / (float)half);
                int b0 = Mathf.Clamp(Mathf.FloorToInt(f0 / nyquist * spectrum.Length), 1, spectrum.Length - 1);
                int b1 = Mathf.Clamp(Mathf.CeilToInt(f1 / nyquist * spectrum.Length), b0 + 1, spectrum.Length);
                // Mirror: both halves of the ring show the same bands, bass at the front and back.
                binStart[i] = binStart[barCount - 1 - i] = b0;
                binEnd[i] = binEnd[barCount - 1 - i] = b1;
            }

            var mpb = new MaterialPropertyBlock();
            for (int i = 0; i < barCount; i++)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = "Bar " + i;
                Destroy(bar.GetComponent<Collider>());
                var r = bar.GetComponent<Renderer>();
                r.sharedMaterial = barMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                Color c = Color.HSVToRGB((i / (float)barCount + 0.55f) % 1f, 0.65f, 1f);
                mpb.SetColor("_BaseColor", c);
                mpb.SetColor("_Color", c);
                r.SetPropertyBlock(mpb);

                float angle = i / (float)barCount * Mathf.PI * 2f;
                bar.transform.SetParent(ring, false);
                bar.transform.localPosition = new Vector3(Mathf.Sin(angle) * radius, 0, Mathf.Cos(angle) * radius);
                bar.transform.localRotation = Quaternion.Euler(0, angle * Mathf.Rad2Deg, 0);
                bar.transform.localScale = new Vector3(barWidth, 0.001f, barWidth);
                bars[i] = bar.transform;
            }
            ring.gameObject.SetActive(false);
        }

        public void SetActive(bool on)
        {
            active = on;
            if (on && ring != null) ring.gameObject.SetActive(true);
        }

        void Update()
        {
            if (ring == null) return;
            fade = Mathf.MoveTowards(fade, active ? 1f : 0f, UnityEngine.Time.deltaTime * 1.5f);
            if (fade <= 0f)
            {
                if (ring.gameObject.activeSelf) ring.gameObject.SetActive(false);
                return;
            }

            bool hasSignal = active && source != null && source.isPlaying;
            if (hasSignal) source.GetSpectrumData(spectrum, 0, FFTWindow.BlackmanHarris);

            float dt = UnityEngine.Time.deltaTime;
            for (int i = 0; i < barCount; i++)
            {
                float target = 0f;
                if (hasSignal)
                {
                    float sum = 0f;
                    for (int b = binStart[i]; b < binEnd[i]; b++) sum += spectrum[b];
                    // Treble bands carry less energy: tilt so the ring doesn't look bass-only.
                    float tilt = 1f + 4f * (i < barCount / 2 ? i : barCount - 1 - i) / (barCount * 0.5f);
                    target = Mathf.Clamp01(Mathf.Sqrt(sum * tilt) * 2.2f);
                }
                float rate = target > heights[i] ? 18f : 4f; // fast attack, slow release
                heights[i] = Mathf.Lerp(heights[i], target, 1f - Mathf.Exp(-rate * dt));
                float h = Mathf.Max(0.005f, heights[i] * maxHeight * fade);
                var t = bars[i];
                t.localScale = new Vector3(barWidth, h, barWidth);
                var p = t.localPosition;
                p.y = h * 0.5f;
                t.localPosition = p;
            }
            ring.Rotate(0f, rotateSpeed * dt, 0f, Space.Self);
        }
    }
}

using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuestMediaCenter
{
    /// <summary>
    /// Playback controls panel (sits low in front of you, tilted like a tablet on your lap).
    /// Pure UI: raises events, MediaCenterApp decides what they do.
    /// </summary>
    public class TransportBar : MonoBehaviour
    {
        public event Action LibraryPressed, PlayPausePressed, PrevPressed, NextPressed;
        public event Action<float> SkipPressed;          // seconds (+/-)
        public event Action<float> SeekCommitted;        // 0..1
        public event Action SubtitlesPressed, SubtitleSizePressed, ScreenPressed, RecenterPressed, ShufflePressed;
        public event Action<float> SyncNudged;           // seconds (+/-)
        public event Action<float> VolumeChanged;        // 0..1

        public Canvas Canvas { get; private set; }

        TextMeshProUGUI titleText, timeText, lengthText, playLabel, subsLabel, syncLabel, sizeLabel, screenLabel, shuffleLabel;
        Slider seek, volume;
        PointerHoldTracker seekHold;
        Button prevButton, nextButton;
        GameObject subtitleGroup, shuffleGroup;

        public void Build(Transform parent, Camera cam)
        {
            Canvas = UIFactory.WorldCanvas("Transport Bar", parent, new Vector2(1400, 350), 0.0008f, cam, true);
            var bg = UIFactory.Panel(Canvas.transform, "Background", UIFactory.PanelBg);
            UIFactory.VerticalLayout(bg.gameObject, 24, 10);

            // Row 1: main buttons + title
            var r1 = UIFactory.Row(bg.transform, "Main", 70, 10);
            UIFactory.Size(UIFactory.Button(r1, "Library", 30, () => LibraryPressed?.Invoke()), 150);
            prevButton = UIFactory.Button(r1, "|<", 34, () => PrevPressed?.Invoke());
            UIFactory.Size(prevButton, 90);
            var play = UIFactory.Button(r1, "Pause", 32, () => PlayPausePressed?.Invoke(), out playLabel);
            UIFactory.Size(play, 150);
            nextButton = UIFactory.Button(r1, ">|", 34, () => NextPressed?.Invoke());
            UIFactory.Size(nextButton, 90);
            UIFactory.Size(UIFactory.Button(r1, "-10s", 30, () => SkipPressed?.Invoke(-10f)), 110);
            UIFactory.Size(UIFactory.Button(r1, "+30s", 30, () => SkipPressed?.Invoke(30f)), 110);
            titleText = UIFactory.Label(r1, "", 32, TextAlignmentOptions.MidlineLeft);
            UIFactory.Size(titleText, -1, 1);

            // Row 2: seek bar
            var r2 = UIFactory.Row(bg.transform, "Seek", 56, 14);
            timeText = UIFactory.Label(r2, "0:00", 28, TextAlignmentOptions.MidlineRight, UIFactory.DimText);
            UIFactory.Size(timeText, 130);
            seek = UIFactory.Slider(r2, "Seek Slider");
            UIFactory.Size(seek, -1, 1);
            seekHold = seek.gameObject.AddComponent<PointerHoldTracker>();
            seekHold.Released += () => SeekCommitted?.Invoke(seek.normalizedValue);
            lengthText = UIFactory.Label(r2, "0:00", 28, TextAlignmentOptions.MidlineLeft, UIFactory.DimText);
            UIFactory.Size(lengthText, 130);

            // Row 3 (video): subtitles   |   (music): shuffle
            var r3 = UIFactory.Row(bg.transform, "Row3", 64, 10);
            subtitleGroup = UIFactory.Row(r3, "Subtitle Controls", 64, 10).gameObject;
            UIFactory.Size(subtitleGroup.GetComponent<RectTransform>(), -1, 1);
            var subs = UIFactory.Button(subtitleGroup.transform, "Subs: Off", 28, () => SubtitlesPressed?.Invoke(), out subsLabel);
            UIFactory.Size(subs, -1, 1);
            UIFactory.Size(UIFactory.Button(subtitleGroup.transform, "Sync -", 28, () => SyncNudged?.Invoke(-0.25f)), 120);
            syncLabel = UIFactory.Label(subtitleGroup.transform, "0.00s", 28, TextAlignmentOptions.Center, UIFactory.DimText);
            UIFactory.Size(syncLabel, 120);
            UIFactory.Size(UIFactory.Button(subtitleGroup.transform, "Sync +", 28, () => SyncNudged?.Invoke(0.25f)), 120);
            var size = UIFactory.Button(subtitleGroup.transform, "Text: M", 28, () => SubtitleSizePressed?.Invoke(), out sizeLabel);
            UIFactory.Size(size, 150);

            shuffleGroup = UIFactory.Row(r3, "Music Controls", 64, 10).gameObject;
            UIFactory.Size(shuffleGroup.GetComponent<RectTransform>(), -1, 1);
            var shuffle = UIFactory.Button(shuffleGroup.transform, "Shuffle: Off", 28, () => ShufflePressed?.Invoke(), out shuffleLabel);
            UIFactory.Size(shuffle, 260);

            // Row 4: screen, volume, recenter
            var r4 = UIFactory.Row(bg.transform, "Row4", 64, 10);
            var screen = UIFactory.Button(r4, "Screen: Cinema", 28, () => ScreenPressed?.Invoke(), out screenLabel);
            UIFactory.Size(screen, 280);
            var volLabel = UIFactory.Label(r4, "Volume", 28, TextAlignmentOptions.MidlineRight, UIFactory.DimText);
            UIFactory.Size(volLabel, 130);
            volume = UIFactory.Slider(r4, "Volume Slider", 0, 1, 1);
            UIFactory.Size(volume, -1, 1);
            volume.onValueChanged.AddListener(v => VolumeChanged?.Invoke(v));
            UIFactory.Size(UIFactory.Button(r4, "Recenter", 28, () => RecenterPressed?.Invoke()), 180);

            SetMusicMode(false);
        }

        public void SetMusicMode(bool music)
        {
            subtitleGroup.SetActive(!music);
            shuffleGroup.SetActive(music);
            prevButton.gameObject.SetActive(music);
            nextButton.gameObject.SetActive(music);
        }

        public void SetTitle(string t) => titleText.text = t ?? "";

        public void SetPlaying(bool playing) => playLabel.text = playing ? "Pause" : "Play";

        public void SetTime(double position, double length)
        {
            timeText.text = UIFactory.FormatTime(position);
            lengthText.text = length > 0 ? UIFactory.FormatTime(length) : "--:--";
            if (!seekHold.IsHeld)
            {
                seek.SetValueWithoutNotify(length > 0 ? Mathf.Clamp01((float)(position / length)) : 0f);
            }
            else if (length > 0)
            {
                // While dragging, show where you'd land.
                timeText.text = UIFactory.FormatTime(seek.normalizedValue * length);
            }
        }

        public void SetSubtitleLabel(string s) => subsLabel.text = "Subs: " + s;
        public void SetSync(float seconds) => syncLabel.text = (seconds >= 0 ? "+" : "") + seconds.ToString("0.00") + "s";
        public void SetSubtitleSize(string s) => sizeLabel.text = "Text: " + s;
        public void SetScreenLabel(string s) => screenLabel.text = "Screen: " + s;
        public void SetShuffle(bool on) => shuffleLabel.text = on ? "Shuffle: On" : "Shuffle: Off";
        public void SetVolume(float v) => volume.SetValueWithoutNotify(v);
    }
}

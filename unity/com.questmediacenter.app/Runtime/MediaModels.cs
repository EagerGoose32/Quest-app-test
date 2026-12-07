using System;

namespace QuestMediaCenter
{
    // Plain data classes matching the laptop server's JSON (parsed with JsonUtility).

    [Serializable]
    public class HealthInfo
    {
        public bool ok;
        public string version;
        public bool ffmpeg;
        public bool ffprobe;
        public int videos;
        public int tracks;
    }

    [Serializable]
    public class MediaItem
    {
        public string id;
        public string title;
        public string dir;   // "RootFolder/Sub/Folder" — used for folder browsing
        public string ext;   // "mkv", "flac", ...
        public long size;
    }

    [Serializable]
    public class LibraryResponse
    {
        public double scannedAt;
        public MediaItem[] videos;
        public MediaItem[] tracks;
    }

    [Serializable]
    public class SubtitleTrackInfo
    {
        public int index;
        public string label;
        public string lang;
        public string format;
        public string source;   // "external" | "embedded"
        public bool supported;  // false for image-based (PGS/VobSub)
        public bool forced;
    }

    [Serializable]
    public class VideoDetails
    {
        public string id;
        public string title;
        public string ext;
        public double duration;
        public int width;
        public int height;
        public string mode;     // "direct" | "remux" | "transcode" | "unavailable"
        public string reason;
        public SubtitleTrackInfo[] subtitles;
        public int defaultSubtitle = -1;
    }

    [Serializable]
    public class PrepareStatus
    {
        public string state;    // "ready" | "queued" | "working" | "error"
        public string mode;
        public string reason;
        public string error;
        public string url;
        public string audioType; // music only: "MPEG" | "OGGVORBIS" | "WAV"
        public float progress;
    }

    [Serializable]
    public class SubtitleCue
    {
        public double s;  // start (seconds)
        public double e;  // end (seconds)
        public string t;  // TextMeshPro rich text
    }

    [Serializable]
    public class SubtitleResponse
    {
        public string state;
        public string error;
        public SubtitleCue[] cues;
    }

    [Serializable]
    public class ApiError
    {
        public string error;
        public string state;
    }
}

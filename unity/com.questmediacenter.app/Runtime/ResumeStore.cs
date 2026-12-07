using UnityEngine;

namespace QuestMediaCenter
{
    /// <summary>Per-video memory: resume position, chosen subtitle track and subtitle sync offset.</summary>
    public static class ResumeStore
    {
        const string PosKey = "qmc.pos.";
        const string SubKey = "qmc.sub.";
        const string SyncKey = "qmc.sync.";

        public static float GetPosition(string id) => PlayerPrefs.GetFloat(PosKey + id, 0f);

        public static void SetPosition(string id, double seconds, double length)
        {
            if (string.IsNullOrEmpty(id)) return;
            // Near the start or the end: nothing worth resuming.
            if (seconds < 15 || (length > 0 && seconds > length - 90)) PlayerPrefs.DeleteKey(PosKey + id);
            else PlayerPrefs.SetFloat(PosKey + id, (float)seconds);
        }

        public static void ClearPosition(string id) => PlayerPrefs.DeleteKey(PosKey + id);

        /// <summary>-2 = never chosen (use server default), -1 = off, >=0 = track index.</summary>
        public static int GetSubtitleChoice(string id) => PlayerPrefs.GetInt(SubKey + id, -2);

        public static void SetSubtitleChoice(string id, int index) => PlayerPrefs.SetInt(SubKey + id, index);

        public static float GetSync(string id) => PlayerPrefs.GetFloat(SyncKey + id, 0f);

        public static void SetSync(string id, float seconds)
        {
            if (Mathf.Abs(seconds) < 0.001f) PlayerPrefs.DeleteKey(SyncKey + id);
            else PlayerPrefs.SetFloat(SyncKey + id, seconds);
        }

        public static void Save() => PlayerPrefs.Save();
    }
}

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace QuestMediaCenter
{
    /// <summary>
    /// Talks to the laptop server. With the Quest on USB and "adb reverse tcp:8080 tcp:8080" running,
    /// http://localhost:8080 on the headset is the laptop. For Wi-Fi instead, set the laptop's IP here
    /// (and set "host": "0.0.0.0" in server/config.json).
    /// </summary>
    public class MediaServerClient : MonoBehaviour
    {
        [Tooltip("Laptop server address as seen from the headset.")]
        public string baseUrl = "http://localhost:8080";

        public string Url(string path)
        {
            if (string.IsNullOrEmpty(path)) return baseUrl;
            if (path.StartsWith("http://") || path.StartsWith("https://")) return path;
            return baseUrl.TrimEnd('/') + (path.StartsWith("/") ? path : "/" + path);
        }

        public Coroutine Get<T>(string path, Action<T> onOk, Action<string> onFail, int timeoutSeconds = 15)
        {
            return StartCoroutine(GetJson(path, onOk, onFail, timeoutSeconds));
        }

        public IEnumerator GetJson<T>(string path, Action<T> onOk, Action<string> onFail, int timeoutSeconds = 15)
        {
            using (var req = UnityWebRequest.Get(Url(path)))
            {
                req.timeout = timeoutSeconds;
                yield return req.SendWebRequest();

                string body = req.downloadHandler != null ? req.downloadHandler.text : null;

                if (req.result == UnityWebRequest.Result.ConnectionError ||
                    req.result == UnityWebRequest.Result.DataProcessingError)
                {
                    onFail?.Invoke(string.IsNullOrEmpty(req.error) ? "can't reach the laptop" : req.error);
                    yield break;
                }

                if (req.result == UnityWebRequest.Result.ProtocolError)
                {
                    string message = req.error;
                    if (!string.IsNullOrEmpty(body))
                    {
                        try
                        {
                            var err = JsonUtility.FromJson<ApiError>(body);
                            if (err != null && !string.IsNullOrEmpty(err.error)) message = err.error;
                        }
                        catch (Exception)
                        {
                            // not JSON: keep the HTTP error text
                        }
                    }
                    onFail?.Invoke(message);
                    yield break;
                }

                if (string.IsNullOrEmpty(body))
                {
                    onFail?.Invoke("empty response from laptop");
                    yield break;
                }

                T result;
                try
                {
                    result = JsonUtility.FromJson<T>(body);
                }
                catch (Exception e)
                {
                    onFail?.Invoke("bad response: " + e.Message);
                    yield break;
                }
                onOk?.Invoke(result);
            }
        }
    }
}

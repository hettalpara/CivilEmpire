using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace CivilEmpire.Network
{
    public readonly struct BackendConnectionChangedEvent : IGameEvent
    {
        public readonly bool IsOnline;
        public readonly string StatusText;
        public BackendConnectionChangedEvent(bool online, string text)
        {
            IsOnline = online;
            StatusText = text;
        }
    }

    [Serializable]
    public sealed class AuthLoginRequest
    {
        public string provider; // "guest" | "firebase"
        public string idToken;
        public string username;
        public string deviceId;
    }

    [Serializable]
    public sealed class AuthLoginResponse
    {
        public string accessToken;
        public string playerId;
        public string username;
        public double cashBalance;
        public int creditScore;
        public int xp;
        public int unlockedWorkerSlots;
    }

    [Serializable]
    public sealed class AutosavePayload
    {
        public string playerId;
        public string gameMode;
        public string role;
        public double clientCashEstimate;
        public int completedBuildings;
        public string clientTimestampUtc;
    }

    /// <summary>
    /// Secure REST client for the NestJS authoritative backend with JWT/Firebase Auth,
    /// idempotency keys, offline queue, and automatic reconnection.
    /// </summary>
    public sealed class BackendApiClient : MonoBehaviour
    {
        [SerializeField] private string baseUrl = "http://127.0.0.1:4000/api/v1";
        [SerializeField] private float requestTimeoutSeconds = 8f;
        [SerializeField] private float reconnectProbeSeconds = 20f;

        private string _jwtToken;
        private string _playerId = "local-player";
        private readonly Queue<(string path, string method, string json, Action<bool, string> cb)> _pendingQueue = new();
        private float _probeTimer;

        public string BaseUrl => baseUrl;
        public string PlayerId => _playerId;
        public bool IsOnline { get; private set; }
        public bool HasAuthToken => !string.IsNullOrEmpty(_jwtToken);

        public void SetBaseUrl(string url)
        {
            if (!string.IsNullOrWhiteSpace(url)) baseUrl = url.TrimEnd('/');
        }

        public void AuthenticateGuestOrFirebase(string username, string firebaseIdToken, Action<bool, AuthLoginResponse> onComplete = null)
        {
            var req = new AuthLoginRequest
            {
                provider = string.IsNullOrEmpty(firebaseIdToken) ? "guest" : "firebase",
                idToken = firebaseIdToken ?? string.Empty,
                username = string.IsNullOrWhiteSpace(username) ? "CivilBuilder" : username,
                deviceId = SystemInfo.deviceUniqueIdentifier
            };

            StartCoroutine(SendRequestCoroutine("/auth/login", "POST", JsonUtility.ToJson(req), (ok, body) =>
            {
                if (ok)
                {
                    var resp = JsonUtility.FromJson<AuthLoginResponse>(body);
                    if (resp != null && !string.IsNullOrEmpty(resp.accessToken))
                    {
                        _jwtToken = resp.accessToken;
                        _playerId = resp.playerId;
                        SetOnline(true, "Backend Connected");
                        FlushPendingQueue();
                        onComplete?.Invoke(true, resp);
                        return;
                    }
                }

                SetOnline(false, "Offline Mode (Local Save)");
                onComplete?.Invoke(false, null);
            }));
        }

        public void PostAction(string endpoint, object payload, Action<bool, string> callback = null, bool enqueueIfOffline = true)
        {
            string json = payload is string s ? s : JsonUtility.ToJson(payload);
            if (!IsOnline && enqueueIfOffline)
            {
                _pendingQueue.Enqueue((endpoint, "POST", json, callback));
                return;
            }
            StartCoroutine(SendRequestCoroutine(endpoint, "POST", json, callback));
        }

        public void GetJson(string endpoint, Action<bool, string> callback)
        {
            StartCoroutine(SendRequestCoroutine(endpoint, "GET", null, callback));
        }

        private void Update()
        {
            if (!IsOnline)
            {
                _probeTimer += Time.deltaTime;
                if (_probeTimer >= reconnectProbeSeconds)
                {
                    _probeTimer = 0f;
                    ProbeHealth();
                }
            }
        }

        public void ProbeHealth()
        {
            StartCoroutine(SendRequestCoroutine("/health", "GET", null, (ok, _) =>
            {
                if (ok)
                {
                    SetOnline(true, "Backend Connected");
                    FlushPendingQueue();
                }
            }));
        }

        private void FlushPendingQueue()
        {
            while (_pendingQueue.Count > 0 && IsOnline)
            {
                var item = _pendingQueue.Dequeue();
                StartCoroutine(SendRequestCoroutine(item.path, item.method, item.json, item.cb));
            }
        }

        private void SetOnline(bool online, string text)
        {
            if (IsOnline == online) return;
            IsOnline = online;
            EventBus.Publish(new BackendConnectionChangedEvent(online, text));
        }

        private IEnumerator SendRequestCoroutine(string path, string method, string jsonBody, Action<bool, string> callback)
        {
            string fullUrl = baseUrl + (path.StartsWith("/") ? path : "/" + path);
            using var req = new UnityWebRequest(fullUrl, method);
            req.timeout = Mathf.CeilToInt(requestTimeoutSeconds);

            if (!string.IsNullOrEmpty(jsonBody))
            {
                byte[] raw = Encoding.UTF8.GetBytes(jsonBody);
                req.uploadHandler = new UploadHandlerRaw(raw);
                req.SetRequestHeader("Content-Type", "application/json");
            }

            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("X-Idempotency-Key", Guid.NewGuid().ToString("N"));
            if (!string.IsNullOrEmpty(_jwtToken))
            {
                req.SetRequestHeader("Authorization", $"Bearer {_jwtToken}");
            }

            yield return req.SendWebRequest();

            bool success = req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300;
            if (!success && req.result == UnityWebRequest.Result.ConnectionError)
            {
                SetOnline(false, "Offline Mode (Reconnecting...)");
            }
            callback?.Invoke(success, req.downloadHandler != null ? req.downloadHandler.text : string.Empty);
        }
    }
}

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
        public string provider; // "guest" | "registered" | "firebase"
        public string idToken;
        public string username;
        public string deviceId;
        public string email;
        public string password;
    }

    [Serializable]
    public sealed class AuthRegisterRequest
    {
        public string email;
        public string password;
        public string username;
        public string profession;
    }

    [Serializable]
    public sealed class AuthLoginResponse
    {
        public string accessToken;
        public string sessionId;
        public string provider;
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
    /// REST transport client for the NestJS authoritative backend with JWT/session lifecycle,
    /// idempotency keys, offline queue, and automatic reconnection probing.
    /// </summary>
    public sealed class BackendApiClient : MonoBehaviour
    {
        public const string DevDefaultApiUrl = "http://127.0.0.1:4000/api/v1";
        public const string ProdPlaceholderApiUrl = "https://api.civilempire.game/api/v1";

        public static string GetBuildDefaultApiUrl()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return DevDefaultApiUrl;
#else
            return ProdPlaceholderApiUrl;
#endif
        }

        [SerializeField] private string baseUrl =
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DevDefaultApiUrl;
#else
            ProdPlaceholderApiUrl;
#endif
        [SerializeField] private float requestTimeoutSeconds = 8f;
        [SerializeField] private float reconnectProbeSeconds = 15f;
        [SerializeField] private int maxAutoReconnectProbes = 8;

        private string _jwtToken;
        private string _sessionId = string.Empty;
        private string _playerId = "local-player";
        private readonly Queue<(string path, string method, string json, string idemKey, Action<bool, string> cb)> _pendingQueue = new();
        private float _probeTimer;
        private float _currentProbeInterval = 15f;
        private int _probeFailures;

        private void Awake()
        {
            if (string.IsNullOrWhiteSpace(baseUrl) || (!Application.isEditor && !Debug.isDebugBuild && baseUrl.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase)))
            {
                baseUrl = GetBuildDefaultApiUrl();
            }
        }

        public string BaseUrl => baseUrl;
        public string PlayerId => _playerId;
        public string SessionId => _sessionId;
        public bool IsOnline { get; private set; }
        public bool HasAuthToken => !string.IsNullOrEmpty(_jwtToken);

        public string GetWebSocketOriginUrl()
        {
            if (string.IsNullOrWhiteSpace(baseUrl)) return "ws://127.0.0.1:4000";
            try
            {
                var uri = new Uri(baseUrl);
                string scheme = uri.Scheme == "https" ? "wss" : "ws";
                return $"{scheme}://{uri.Authority}";
            }
            catch
            {
                return "ws://127.0.0.1:4000";
            }
        }

        internal string GetJwtTokenForTransport() => _jwtToken ?? string.Empty;

        public void SetBaseUrl(string url)
        {
            if (!string.IsNullOrWhiteSpace(url)) baseUrl = url.TrimEnd('/');
        }

        public void RegisterAccount(string email, string password, string username, string profession, Action<bool, AuthLoginResponse, string> onComplete = null)
        {
            var req = new AuthRegisterRequest
            {
                email = email ?? string.Empty,
                password = password ?? string.Empty,
                username = string.IsNullOrWhiteSpace(username) ? "CivilBuilder" : username,
                profession = string.IsNullOrWhiteSpace(profession) ? "CivilEngineer" : profession
            };

            StartCoroutine(SendRequestCoroutine("/auth/register", "POST", JsonUtility.ToJson(req), null, (ok, body) =>
            {
                HandleAuthResponse(ok, body, onComplete);
            }));
        }

        public void LoginWithEmailPassword(string email, string password, Action<bool, AuthLoginResponse, string> onComplete = null)
        {
            var req = new AuthLoginRequest
            {
                provider = "registered",
                email = email ?? string.Empty,
                password = password ?? string.Empty,
                idToken = string.Empty,
                username = string.Empty,
                deviceId = SystemInfo.deviceUniqueIdentifier
            };

            StartCoroutine(SendRequestCoroutine("/auth/login", "POST", JsonUtility.ToJson(req), null, (ok, body) =>
            {
                HandleAuthResponse(ok, body, onComplete);
            }));
        }

        public void AuthenticateGuestOrFirebase(string username, string firebaseIdToken, Action<bool, AuthLoginResponse> onComplete = null)
        {
            var req = new AuthLoginRequest
            {
                provider = string.IsNullOrEmpty(firebaseIdToken) ? "guest" : "firebase",
                idToken = firebaseIdToken ?? string.Empty,
                username = string.IsNullOrWhiteSpace(username) ? "CivilBuilder" : username,
                deviceId = SystemInfo.deviceUniqueIdentifier,
                email = string.Empty,
                password = string.Empty
            };

            StartCoroutine(SendRequestCoroutine("/auth/login", "POST", JsonUtility.ToJson(req), null, (ok, body) =>
            {
                HandleAuthResponse(ok, body, (success, resp, _) => onComplete?.Invoke(success, resp));
            }));
        }

        public void LogoutSession(Action<bool> onComplete = null)
        {
            if (string.IsNullOrEmpty(_jwtToken))
            {
                ClearAuthState();
                onComplete?.Invoke(true);
                return;
            }

            StartCoroutine(SendRequestCoroutine("/auth/logout", "POST", "{}", null, (ok, _) =>
            {
                ClearAuthState();
                onComplete?.Invoke(ok);
            }));
        }

        public void ClearAuthState()
        {
            _jwtToken = string.Empty;
            _sessionId = string.Empty;
            _pendingQueue.Clear();
            SetOnline(false, "Signed Out (Offline)");
        }

        public void PostAction(string endpoint, object payload, Action<bool, string> callback = null, bool enqueueIfOffline = true)
        {
            string json = payload is string s ? s : JsonUtility.ToJson(payload);
            string idem = Guid.NewGuid().ToString("N");
            if (!IsOnline && enqueueIfOffline)
            {
                _pendingQueue.Enqueue((endpoint, "POST", json, idem, callback));
                return;
            }
            if (!isActiveAndEnabled) return;
            StartCoroutine(SendRequestCoroutine(endpoint, "POST", json, idem, callback));
        }

        public void PostActionWithIdempotency(string endpoint, object payload, string idempotencyKey, Action<bool, string> callback = null)
        {
            if (!isActiveAndEnabled) return;
            string json = payload is string s ? s : JsonUtility.ToJson(payload);
            string idem = string.IsNullOrEmpty(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey;
            StartCoroutine(SendRequestCoroutine(endpoint, "POST", json, idem, callback));
        }

        public void PatchJson(string endpoint, object payload, Action<bool, string> callback = null)
        {
            if (!isActiveAndEnabled) return;
            string json = payload is string s ? s : JsonUtility.ToJson(payload);
            StartCoroutine(SendRequestCoroutine(endpoint, "PATCH", json, null, callback));
        }

        public void GetJson(string endpoint, Action<bool, string> callback)
        {
            if (!isActiveAndEnabled) return;
            StartCoroutine(SendRequestCoroutine(endpoint, "GET", null, null, callback));
        }

        private void HandleAuthResponse(bool ok, string body, Action<bool, AuthLoginResponse, string> onComplete)
        {
            if (ok && !string.IsNullOrEmpty(body))
            {
                var resp = JsonUtility.FromJson<AuthLoginResponse>(body);
                if (resp != null && !string.IsNullOrEmpty(resp.accessToken))
                {
                    _jwtToken = resp.accessToken;
                    _sessionId = resp.sessionId ?? string.Empty;
                    _playerId = resp.playerId;
                    _probeFailures = 0;
                    _currentProbeInterval = reconnectProbeSeconds;
                    SetOnline(true, "Backend Connected");
                    FlushPendingQueue();
                    onComplete?.Invoke(true, resp, "Authenticated");
                    return;
                }
            }

            SetOnline(false, "Offline Mode (Local Save)");
            onComplete?.Invoke(false, null, string.IsNullOrEmpty(body) ? "Backend unreachable or credentials rejected." : body);
        }

        public void ClearAuthAndQueue()
        {
            _jwtToken = string.Empty;
            _sessionId = string.Empty;
            _playerId = "local-player";
            _pendingQueue.Clear();
            _probeFailures = 0;
            _currentProbeInterval = reconnectProbeSeconds;
            SetOnline(false, "Offline (Single-Player / Simulated)");
        }

        private void Update()
        {
            if (!IsOnline && HasAuthToken && _probeFailures < maxAutoReconnectProbes)
            {
                _probeTimer += Time.deltaTime;
                if (_probeTimer >= _currentProbeInterval)
                {
                    _probeTimer = 0f;
                    ProbeHealth();
                }
            }
        }

        public void ProbeHealth(Action<bool> onComplete = null)
        {
            StartCoroutine(SendRequestCoroutine("/health", "GET", null, null, (ok, _) =>
            {
                if (ok)
                {
                    _probeFailures = 0;
                    _currentProbeInterval = reconnectProbeSeconds;
                    SetOnline(true, "Backend Connected");
                    if (HasAuthToken) FlushPendingQueue();
                }
                else
                {
                    _probeFailures++;
                    _currentProbeInterval = Mathf.Min(90f, reconnectProbeSeconds * Mathf.Pow(1.8f, Mathf.Min(_probeFailures, 4)));
                }
                onComplete?.Invoke(ok);
            }));
        }

        private void FlushPendingQueue()
        {
            while (_pendingQueue.Count > 0 && IsOnline && HasAuthToken)
            {
                var item = _pendingQueue.Dequeue();
                StartCoroutine(SendRequestCoroutine(item.path, item.method, item.json, item.idemKey, item.cb));
            }
        }

        private void SetOnline(bool online, string text)
        {
            if (IsOnline == online) return;
            IsOnline = online;
            EventBus.Publish(new BackendConnectionChangedEvent(online, text));
        }

        private IEnumerator SendRequestCoroutine(string path, string method, string jsonBody, string idempotencyKey, Action<bool, string> callback)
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
            req.SetRequestHeader("X-Idempotency-Key", string.IsNullOrEmpty(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey);
            if (!string.IsNullOrEmpty(_jwtToken))
            {
                req.SetRequestHeader("Authorization", $"Bearer {_jwtToken}");
            }

            yield return req.SendWebRequest();

            bool success = req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300;
            if (!success)
            {
                if (req.responseCode == 401 && !string.IsNullOrEmpty(_jwtToken))
                {
                    _jwtToken = string.Empty;
                    SetOnline(false, "Session Expired (Re-login required)");
                }
                else if (req.result == UnityWebRequest.Result.ConnectionError)
                {
                    SetOnline(false, "Offline Mode (Reconnecting...)");
                }
            }
            callback?.Invoke(success, req.downloadHandler != null ? req.downloadHandler.text : string.Empty);
        }
    }
}

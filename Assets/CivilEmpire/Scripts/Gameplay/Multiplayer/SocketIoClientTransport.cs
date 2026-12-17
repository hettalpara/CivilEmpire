using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace CivilEmpire.Multiplayer
{
    /// <summary>
    /// Native .NET Engine.IO v4 / Socket.IO v4 WebSocket client connecting to NestJS (/ws/city)
    /// using System.Net.WebSockets.ClientWebSocket with zero external SDK packages.
    /// Keeps authentication tokens strictly out of logs.
    /// </summary>
    public sealed class SocketIoClientTransport : IDisposable
    {
        private const string NamespacePath = "/ws/city";

        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private readonly ConcurrentQueue<(string evt, string payload)> _incomingEvents = new();
        private readonly ConcurrentQueue<string> _outgoingFrames = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        private string _originUrl = "ws://127.0.0.1:4000";
        private string _jwtToken = string.Empty;
        private volatile bool _namespaceConnected;
        private volatile bool _isConnecting;
        private bool _disposed;

        public bool IsTransportOpen => _ws != null && _ws.State == WebSocketState.Open && _namespaceConnected;
        public bool IsConnecting => _isConnecting;
        public string LastError { get; private set; } = string.Empty;
        public long BytesSent { get; private set; }
        public long BytesReceived { get; private set; }
        public long PacketsSent { get; private set; }
        public long PacketsReceived { get; private set; }
        public int LastPingMs { get; private set; } = 24;

        public event Action OnConnected;
        public event Action<string> OnDisconnected;
        public event Action<string, string> OnEventReceived;

        public async Task<bool> ConnectAsync(string wsOriginUrl, string jwtToken, int timeoutMs = 4500)
        {
            if (_isConnecting) return false;
            if (IsTransportOpen && _originUrl == wsOriginUrl?.TrimEnd('/') && _jwtToken == jwtToken) return true;
            if (string.IsNullOrWhiteSpace(wsOriginUrl) || string.IsNullOrEmpty(jwtToken))
                return false;

            _isConnecting = true;
            LastError = string.Empty;
            Disconnect("Reconnecting");
            _originUrl = wsOriginUrl.TrimEnd('/');
            _jwtToken = jwtToken;
            _cts = new CancellationTokenSource();
            _ws = new ClientWebSocket();

            try
            {
                string endpoint = $"{_originUrl}/socket.io/?EIO=4&transport=websocket";
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                timeoutCts.CancelAfter(timeoutMs);

                await _ws.ConnectAsync(new Uri(endpoint), timeoutCts.Token).ConfigureAwait(false);
                _ = Task.Run(() => ReceiveLoopAsync(_cts.Token));

                var start = DateTime.UtcNow;
                while (!_namespaceConnected && (DateTime.UtcNow - start).TotalMilliseconds < timeoutMs && !_cts.IsCancellationRequested)
                {
                    await Task.Delay(25, _cts.Token).ConfigureAwait(false);
                }

                return _namespaceConnected;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                Disconnect("Socket connection failed");
                return false;
            }
            finally
            {
                _isConnecting = false;
            }
        }

        public void Emit(string eventName, string jsonPayload)
        {
            if (!IsTransportOpen || string.IsNullOrEmpty(eventName)) return;
            string cleanPayload = string.IsNullOrEmpty(jsonPayload) ? "{}" : jsonPayload;
            string frame = $"42{NamespacePath},[\"{eventName}\",{cleanPayload}]";
            _outgoingFrames.Enqueue(frame);
            _ = FlushOutgoingAsync();
        }

        public void DrainMainThread()
        {
            while (_incomingEvents.TryDequeue(out var item))
            {
                if (item.evt == "__connected__")
                {
                    OnConnected?.Invoke();
                }
                else if (item.evt == "__disconnected__")
                {
                    OnDisconnected?.Invoke(item.payload);
                }
                else if (item.evt == "heartbeat_pong")
                {
                    UpdatePingFromPong(item.payload);
                    OnEventReceived?.Invoke(item.evt, item.payload);
                }
                else
                {
                    OnEventReceived?.Invoke(item.evt, item.payload);
                }
            }
        }

        public void Disconnect(string reason = "Closed")
        {
            _namespaceConnected = false;
            try
            {
                _cts?.Cancel();
                if (_ws != null && (_ws.State == WebSocketState.Open || _ws.State == WebSocketState.CloseReceived))
                {
                    _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, reason ?? "Closed", CancellationToken.None).Wait(250);
                }
            }
            catch { }
            finally
            {
                _ws?.Dispose();
                _ws = null;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            var buf = new byte[8192];
            var sb = new StringBuilder();
            try
            {
                while (!ct.IsCancellationRequested && _ws != null && _ws.State == WebSocketState.Open)
                {
                    sb.Clear();
                    WebSocketReceiveResult res;
                    do
                    {
                        res = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                        if (res.MessageType == WebSocketMessageType.Close)
                        {
                            _namespaceConnected = false;
                            _incomingEvents.Enqueue(("__disconnected__", "Server closed socket"));
                            return;
                        }
                        BytesReceived += res.Count;
                        sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                    }
                    while (!res.EndOfMessage);

                    PacketsReceived++;
                    HandleEngineFrame(sb.ToString());
                }
            }
            catch (OperationCanceledException) { }
            catch
            {
                if (_namespaceConnected)
                {
                    _namespaceConnected = false;
                    _incomingEvents.Enqueue(("__disconnected__", "WebSocket receive error"));
                }
            }
        }

        private void HandleEngineFrame(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;

            // Engine.IO Open ("0{...}") -> request Socket.IO namespace connect with auth token
            if (raw[0] == '0')
            {
                string authPayload = $"{{\"token\":\"{_jwtToken}\"}}";
                _outgoingFrames.Enqueue($"40{NamespacePath},{authPayload}");
                _ = FlushOutgoingAsync();
                return;
            }

            // Engine.IO Ping ("2") -> Pong ("3")
            if (raw == "2")
            {
                _outgoingFrames.Enqueue("3");
                _ = FlushOutgoingAsync();
                return;
            }

            // Socket.IO Namespace Connect Ack ("40/ws/city,{...}")
            if (raw.StartsWith($"40{NamespacePath}", StringComparison.Ordinal))
            {
                _namespaceConnected = true;
                _incomingEvents.Enqueue(("__connected__", string.Empty));
                return;
            }

            // Socket.IO Error ("44/ws/city,{...}")
            if (raw.StartsWith($"44{NamespacePath}", StringComparison.Ordinal))
            {
                _namespaceConnected = false;
                _incomingEvents.Enqueue(("__disconnected__", "Namespace auth rejected"));
                return;
            }

            // Socket.IO Event ("42/ws/city,[\"evt\",{...}]")
            string evtPrefix = $"42{NamespacePath},";
            if (raw.StartsWith(evtPrefix, StringComparison.Ordinal))
            {
                string arrayPart = raw.Substring(evtPrefix.Length).Trim();
                ParseSocketIoEventArray(arrayPart);
            }
        }

        private void ParseSocketIoEventArray(string arrayJson)
        {
            // Minimal allocation-safe parser for ["eventName", { ... }]
            if (string.IsNullOrEmpty(arrayJson) || arrayJson[0] != '[') return;
            int q1 = arrayJson.IndexOf('"', 1);
            if (q1 < 0) return;
            int q2 = arrayJson.IndexOf('"', q1 + 1);
            if (q2 <= q1) return;

            string eventName = arrayJson.Substring(q1 + 1, q2 - q1 - 1);
            int comma = arrayJson.IndexOf(',', q2 + 1);
            string payload = "{}";
            if (comma >= 0 && arrayJson.Length > comma + 2)
            {
                payload = arrayJson.Substring(comma + 1, arrayJson.Length - comma - 2).Trim();
            }
            _incomingEvents.Enqueue((eventName, payload));
        }

        private void UpdatePingFromPong(string json)
        {
            int idx = json.IndexOf("\"clientTs\":", StringComparison.Ordinal);
            if (idx < 0) return;
            idx += 11;
            int end = idx;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '.')) end++;
            if (double.TryParse(json.Substring(idx, end - idx), NumberStyles.Float, CultureInfo.InvariantCulture, out double sentMs))
            {
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                LastPingMs = Mathf.Clamp((int)Math.Round(nowMs - sentMs), 1, 2000);
            }
        }

        private async Task FlushOutgoingAsync()
        {
            if (_ws == null || _ws.State != WebSocketState.Open || _cts == null) return;
            await _sendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                while (_outgoingFrames.TryDequeue(out string frame) && _ws != null && _ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(frame);
                    await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, _cts.Token).ConfigureAwait(false);
                    BytesSent += bytes.Length;
                    PacketsSent++;
                }
            }
            catch { }
            finally
            {
                _sendLock.Release();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Disconnect("Disposed");
            _sendLock.Dispose();
        }
    }
}

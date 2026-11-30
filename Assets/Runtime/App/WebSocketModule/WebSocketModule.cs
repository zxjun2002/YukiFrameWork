using System;
using Cysharp.Threading.Tasks;
using MIKUFramework.IOC;
using UnityWebSocket;

namespace Yuki
{
    [Component]
    public sealed class WebSocketModule : IWebSocketModule
    {
        private IWebSocket _socket;
        private UniTaskCompletionSource _connectCompletion;
        private bool _disconnectRequested;

        public bool IsConnected => !_disconnectRequested && _socket?.ReadyState == WebSocketState.Open;
        public event Action<string> MessageReceived;

        public UniTask ConnectAsync(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss") ||
                string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("请输入有效的 ws:// 或 wss:// 地址。", nameof(url));
            if (_socket != null)
                throw new InvalidOperationException("WebSocket 连接正在建立、使用中或关闭中。");

            var socket = new WebSocket(uri.AbsoluteUri);
            var completion = new UniTaskCompletionSource();
            _socket = socket;
            _connectCompletion = completion;
            socket.OnOpen += OnOpen;
            socket.OnClose += OnClose;
            socket.OnError += OnError;
            socket.OnMessage += OnMessage;

            try
            {
                socket.ConnectAsync();
            }
            catch
            {
                Detach(socket);
                throw;
            }

            return completion.Task;
        }

        public void Send(string message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            if (!IsConnected) throw new InvalidOperationException("WebSocket 未连接。");

            _socket.SendAsync(message);
        }

        public void Disconnect()
        {
            if (_socket == null || _disconnectRequested) return;

            _disconnectRequested = true;
            var completion = _connectCompletion;
            _connectCompletion = null;
            // UnityWebSocket 的原生实现只能关闭已打开的连接。握手中的连接由 OnOpen 关闭。
            if (_socket.ReadyState == WebSocketState.Open) _socket.CloseAsync();
            completion?.TrySetCanceled();
        }

        public void Dispose() => Disconnect();

        private void OnOpen(object sender, OpenEventArgs args)
        {
            if (_disconnectRequested)
            {
                _socket.CloseAsync();
                return;
            }

            var completion = _connectCompletion;
            _connectCompletion = null;
            completion?.TrySetResult();
        }

        private void OnClose(object sender, CloseEventArgs args)
        {
            var completion = _connectCompletion;
            Detach((IWebSocket)sender);
            string message = $"[WebSocket] 连接已关闭 ({args.Code}) {args.Reason}";
            GameLogger.Log(message);
            completion?.TrySetException(new InvalidOperationException(message));
        }

        private void OnError(object sender, ErrorEventArgs args)
        {
            GameLogger.LogWarning($"[WebSocket] {args.Message}");
        }

        private void OnMessage(object sender, MessageEventArgs args)
        {
            if (_disconnectRequested) return;

            if (args.IsText)
                MessageReceived?.Invoke(args.Data);
            else
                GameLogger.LogWarning("[WebSocket] 收到非文本消息，当前业务协议使用 JSON 文本。");
        }

        private void Detach(IWebSocket socket)
        {
            socket.OnOpen -= OnOpen;
            socket.OnClose -= OnClose;
            socket.OnError -= OnError;
            socket.OnMessage -= OnMessage;
            _socket = null;
            _connectCompletion = null;
            _disconnectRequested = false;
        }
    }
}

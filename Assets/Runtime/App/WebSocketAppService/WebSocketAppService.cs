using System;
using Cysharp.Threading.Tasks;
using Google.Protobuf;
using MIKUFramework.IOC;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Yuki
{
    [Component]
    public sealed class WebSocketAppService : IDisposable
    {
        private readonly IWebSocketModule _webSocket;
        private readonly GameResponseDispatcher _responseDispatcher;
        private readonly JsonFormatter _jsonFormatter = new(new JsonFormatter.Settings(true));

        public WebSocketAppService(IWebSocketModule webSocket, GameResponseDispatcher responseDispatcher)
        {
            _webSocket = webSocket;
            _responseDispatcher = responseDispatcher;
            _webSocket.MessageReceived += OnMessage;
        }

        public bool IsConnected => _webSocket.IsConnected;

        public UniTask ConnectAsync(string url) => _webSocket.ConnectAsync(url);

        public void Disconnect() => _webSocket.Disconnect();

        public void SendWebSocketReq(IWebSocketRequestHandler handler)
        {
            var request = new JObject
            {
                ["api_id"] = (int)handler.ReqType,
                ["data"] = new JRaw(_jsonFormatter.Format(handler.RequestData)),
            };
            _webSocket.Send(request.ToString(Formatting.None));
        }

        public void Dispose() => _webSocket.MessageReceived -= OnMessage;

        private void OnMessage(string message)
        {
            JToken response;
            try
            {
                response = JToken.Parse(message);
            }
            catch (JsonException exception)
            {
                GameLogger.LogWarning($"[WebSocket][Rsp] JSON 解析失败。{exception.Message}");
                return;
            }

            if (response is JArray responses)
            {
                foreach (var item in responses) DispatchResponse(item);
                return;
            }

            DispatchResponse(response);
        }

        private void DispatchResponse(JToken response)
        {
            try
            {
                _responseDispatcher.Dispatch(response.ToObject<GameBase_Rsp>());
            }
            catch (Exception exception)
            {
                GameLogger.LogError($"[WebSocket][Rsp] 处理响应失败。{exception}");
            }
        }
    }
}

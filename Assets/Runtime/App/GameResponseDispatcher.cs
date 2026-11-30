using System.Collections.Generic;
using Google.Protobuf;
using MIKUFramework.IOC;

namespace Yuki
{
    [Component]
    public sealed class GameResponseDispatcher
    {
        private Dictionary<GameRspType, IResponseHandler<GameBase_Rsp>> _handlers;

        public JsonParser JsonParser { get; } = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

        public void Dispatch(GameBase_Rsp response, GameReqType? requestType = null)
        {
            if (response == null)
            {
                GameLogger.LogWarning("[Net][Rsp] 收到空消息");
                return;
            }

            // Handler 可能依赖 IoC，等容器就绪并收到第一条响应后再创建。
            _handlers ??= new Dictionary<GameRspType, IResponseHandler<GameBase_Rsp>>
            {
                { GameRspType.Login, new Login_ResponseHandler() },
            };

            if (_handlers.TryGetValue((GameRspType)response.api_id, out var handler))
            {
                handler.HandleResponse(response, JsonParser);
                return;
            }

            if (!requestType.HasValue)
            {
                GameLogger.LogWarning($"[Net][Rsp] 接口 {response.api_id} 缺少响应 Handler");
                return;
            }

            if ((int)requestType.Value == response.api_id)
                GameLogger.LogWithColor($"[HttpAppService][Rsp]接口{response.api_id} => 接收成功数据：{response.data}", "#00F3FF");
            else
                GameLogger.LogWarning($"[HttpAppService][Rsp]{response.api_id}: 收到未解析数据：{response.data},请求接口是：{requestType.Value}");
        }
    }
}

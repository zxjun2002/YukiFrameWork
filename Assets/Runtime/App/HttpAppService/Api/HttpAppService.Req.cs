using Cysharp.Threading.Tasks;

namespace Yuki
{
    public partial class HttpAppService
    {
        public async UniTask SendHttpReq(IHttpRequestHandler handler)
        {
            var reqType = handler.ReqType;
            var responses = await handler.HandleRequest(httpModule, _jsonFormatter);
            if (responses == null)
            {
                GameLogger.LogWarning($"请求失败: {reqType}，未返回有效数据");
                return;
            }

            if (responses.Count == 0)
            {
                GameLogger.LogError($"请求 {reqType} 返回空数据");
                return;
            }

            foreach (var response in responses)
                responseDispatcher.Dispatch(response, reqType);
        }
    }   
}
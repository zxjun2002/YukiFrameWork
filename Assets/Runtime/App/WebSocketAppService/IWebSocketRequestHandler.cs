using Google.Protobuf;

namespace Yuki
{
    public interface IWebSocketRequestHandler
    {
        GameReqType ReqType { get; }
        IMessage RequestData { get; }
    }
}

# HTTP 网络通信框架

HTTP 通信模块基于 `UnityWebRequest` + `UniTask` 封装，传输层 `IHttpModule` / `HttpModule` 位于 `Main`（AOT 主包），业务应用层 `HttpAppService`、请求/响应 Handler 与分发器 `GameResponseDispatcher` 位于 `Runtime`（支持代码热更），并与 WebSocket 模块共用响应 Handler。

## 一、初始化

启动时通过 IoC 注入并初始化：

```csharp
[Autowired] private IHttpModule httpModule;
[Autowired] private HttpAppService httpAppService;

httpAppService.Init();
httpModule.Init(HttpConfig.GameUrl);
```

## 二、编写请求 Handler 与响应 Handler

1. **定义请求 Handler**（实现 `IHttpRequestHandler`，位于 `Assets/Runtime/App/HttpAppService/Req/`）：

```csharp
public class Login_RequestHandler : IHttpRequestHandler, IWebSocketRequestHandler
{
    public GameReqType ReqType => GameReqType.LoginPlayer;
    public readonly AccountPb.LoginReq dataReq;
    public IMessage RequestData => dataReq;

    public Login_RequestHandler(long pid, string name)
    {
        dataReq = new AccountPb.LoginReq { Pid = pid, Name = name };
    }

    public async UniTask<List<GameBase_Rsp>> HandleRequest(IHttpModule httpModule, JsonFormatter jsonFormatter)
    {
        return await httpModule.Request_Put<List<GameBase_Rsp>>((int)ReqType, jsonFormatter.Format(dataReq));
    }
}
```

2. **定义响应 Handler**（实现 `IResponseHandler<GameBase_Rsp>`，位于 `Assets/Runtime/App/HttpAppService/Rsp/`）：

```csharp
public class Login_ResponseHandler : IResponseHandler<GameBase_Rsp>
{
    public Login_ResponseHandler() => IoCHelper.Instance.Inject(this);

    public void HandleResponse(GameBase_Rsp responseData, JsonParser jsonParser)
    {
        var rsp = jsonParser.Parse<AccountPb.LoginRsp>(responseData.data.ToString());
        // 处理业务数据
    }
}
```

3. **注册分发映射**：在 `GameResponseDispatcher` 的 `_handlers` 字典中将 `GameRspType` 映射到对应的响应 Handler。

## 三、业务发起请求

```csharp
await httpAppService.SendHttpReq(new Login_RequestHandler(114514, "Yuki"));
```

返回的消息列表会按 `api_id` 自动交给 `GameResponseDispatcher` 分发到对应 `IResponseHandler`。

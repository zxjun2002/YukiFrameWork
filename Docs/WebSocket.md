# WebSocket 长连接

在 IoC 初始化后，从 Unity 主线程按需连接。`url` 由调用方传入，格式为 `ws://` 或 `wss://`。

```csharp
var socket = IoCHelper.Instance.GetBean<WebSocketAppService>();
await socket.ConnectAsync(url);
socket.SendWebSocketReq(new Login_RequestHandler(1, "Yuki"));
```

`SendWebSocketReq` 将消息交给连接发送。响应和服务端推送到达时，按 `api_id` 分发给 HTTP 共用的 `IResponseHandler<GameBase_Rsp>`。连接用完后调用 `socket.Disconnect()`。

当前使用暂定的 JSON 文本协议。请求格式为 `{"api_id":1000,"data":{"pid":"1","name":"Yuki"}}`，其中 `data` 由现有 Protobuf JSON 格式化器生成。接收格式沿用 `GameBase_Rsp` 的 `api_id`、`typ` 和 `data`，支持单个对象或对象数组。服务端协议确定后，可在 `WebSocketAppService` 调整报文格式。

传输层位于 `Main`，首次启用需要构建新主包。响应分发和业务 Handler 位于 `Runtime`，可以走代码热更。

# YukiFrameWork

#### 介绍
个人的一些 UI 测试还有一些工具类。  
1. UGUI 快速引用绑定生成器
2. 自动读表生成工具（支持 excel、csv、多 sheet）【懒加载和预加载方案】
3. 事件中心
4. UI 管理器
5. 刘海屏适配
6. 无限滚动列表解决方案
7. 对话系统
8. 红点系统
9. HybridCLR + Addressables 热更与一键打包工具（AutoBuild）：主/热更程序集分离、代码与资源双热更、多环境 CDN 配置、GitHub Pages 自动增量发布、按版本自动归档基线与选版本打补丁、热更范围审计及线上包拆包检视（[接入和发布说明](Docs/HotUpdate.md)）
10. 基于 UnityWebRequest 的 Http 网络通信框架
11. Proto 序列化器
12. 基于 Lean Localization 的多语言解决方案
13. 基于 UnityWebSocket 的长连接通信模块，与 HTTP 共用响应 Handler（[使用方式](#websocket-长连接)）
14. 行为树 AI 自编写架构
15. 基于 EnhancedScroller 的混合列表解决方案
16. 基于Behavior Designer的节点式可配置新手引导方案（进行中）
17. 文件夹注释工具（来自 [FolderCommentTool](https://github.com/fenglyu1314/FolderCommentTool)）
18. SQLCipher 单文件加密存档系统：自动建表、对象存取、条件查询、多表事务和密码保护（[使用说明](Docs/SaveSystem.md)）
19. NUnit + Unity TestFrameWork 单元测试框架：Domain 仓储与框架模块分层 EditMode 单测、IoC/临时目录隔离夹具（[使用说明](Docs/UnitTesting.md)）


#### 软件架构
随心所欲,想到什么做什么

#### WebSocket 长连接

在 IoC 初始化后，从 Unity 主线程按需连接。`url` 由调用方传入，格式为 `ws://` 或 `wss://`。

```csharp
var socket = IoCHelper.Instance.GetBean<WebSocketAppService>();
await socket.ConnectAsync(url);
socket.SendWebSocketReq(new Login_RequestHandler(1, "Yuki"));
```

`SendWebSocketReq` 将消息交给连接发送。响应和服务端推送到达时，按 `api_id` 分发给 HTTP 共用的 `IResponseHandler<GameBase_Rsp>`。连接用完后调用 `socket.Disconnect()`。

当前使用暂定的 JSON 文本协议。请求格式为 `{"api_id":1000,"data":{"pid":"1","name":"Yuki"}}`，其中 `data` 由现有 Protobuf JSON 格式化器生成。接收格式沿用 `GameBase_Rsp` 的 `api_id`、`typ` 和 `data`，支持单个对象或对象数组。服务端协议确定后，可在 `WebSocketAppService` 调整报文格式。

传输层位于 `Main`，首次启用需要构建新主包。响应分发和业务 Handler 位于 `Runtime`，可以走代码热更。

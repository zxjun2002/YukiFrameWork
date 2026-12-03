# Protobuf 序列化器与代码导出

网络协议消息基于 **Google.Protobuf** 定义，目录位于项目根路径下的 `Protobuf/`：
- `Protobuf/ProtobufFile/`：`.proto` 协议源文件（支持按子目录组织，如 `game/game.proto`）
- `Protobuf/Protoc/protoc.exe`：Protobuf 编译器
- `Protobuf/Tool/ProtobufTool.bat`：一键批量导出 C# 脚本工具
- `Assets/Runtime/App/Protobuf/`：生成的 C# 协议类输出目录（位于 `Runtime` 热更程序集）

## 一、编写与导出 `.proto`

1. 在 `Protobuf/ProtobufFile/` 下新增或修改 `.proto` 文件。
2. 首次在本机使用前，检查 `Protobuf/Tool/ProtobufTool.bat` 中的 `protoFile`、`protocsFileName`、`protocEXE` 三个路径是否与当前工程路径一致。
3. 双击运行 `Protobuf/Tool/ProtobufTool.bat`，脚本会递归扫描所有 `.proto` 文件并将生成的 `.cs` 导出到 `Assets/Runtime/App/Protobuf/` 对应子目录。

## 二、运行时序列化与反序列化

项目内置的 `HttpAppService` 与 `GameResponseDispatcher` 统一提供了 `JsonFormatter`（输出默认字段）与 `JsonParser`（忽略未知字段，兼容服务端加字段）：

```csharp
using Google.Protobuf;

// 序列化为 JSON 文本
string json = httpAppService.JsonFormatter.Format(new AccountPb.LoginReq
{
    Pid = 114514,
    Name = "Yuki"
});

// 从 JSON 文本反序列化
var rsp = httpAppService.JsonParser.Parse<AccountPb.LoginRsp>(json);

// 二进制序列化 / 反序列化（原生 Protobuf API）
byte[] bytes = rsp.ToByteArray();
var parsed = AccountPb.LoginRsp.Parser.ParseFrom(bytes);
```

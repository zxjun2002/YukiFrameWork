# 事件中心（EventCenter）

`EventCenter`（接口 `IEventCenter`）通过 IoC 容器统一管理，支持**无参事件**与**有参事件（`BaseEventData`）**，按 `Enum` 分发并自带重复监听防呆检查。

## 一、定义事件枚举与事件数据

在 `Assets/Runtime/App/GameSetting/CustomEventType.cs` 定义事件枚举；如需传参，继承 `BaseEventData`（内置 `StringEventData`、`IntEventData`）：

```csharp
public sealed class ScoreEventData : BaseEventData
{
    public int Score { get; }
    public ScoreEventData(Enum eventType, int score) : base(eventType) => Score = score;
}
```

## 二、注册、触发与注销

```csharp
[Autowired] private IEventCenter eventCenter;

// 1. 注册监听
eventCenter.AddEventListener(CustomEventType.TestEventWithoutParam, OnWithoutParam);
eventCenter.AddEventListener(CustomEventType.TestEventWithParam, OnWithParam);

// 2. 触发事件
eventCenter.EventTrigger(CustomEventType.TestEventWithoutParam);
eventCenter.EventTrigger(new StringEventData(CustomEventType.TestEventWithParam, "Hello"));

// 3. 移除监听（界面关闭或对象销毁时务必成对移除）
eventCenter.RemoveEventListener(CustomEventType.TestEventWithoutParam, OnWithoutParam);
eventCenter.RemoveEventListener(CustomEventType.TestEventWithParam, OnWithParam);

void OnWithoutParam() { /* ... */ }
void OnWithParam(BaseEventData data)
{
    if (data is StringEventData strData)
        GameLogger.LogGreen(strData.Message);
}
```

## 三、注意事项

- 同一个 `Enum` 事件只能统一使用无参或有参签名，混用会抛出 `InvalidOperationException`。
- 同一回调重复注册会被自动忽略并打印警告。
- 切换大场景或重启容器时可调用 `eventCenter.Clear()` 清空所有监听。

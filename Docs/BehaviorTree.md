# 自编写轻量行为树架构（BehaviorTree）

位于 `Assets/Runtime/App/BehaviorTree/`（归属 `Main` 程序集），提供零外部插件依赖的纯 C# 链式流式构造器 `BehaviorTreeBuilder`，适合轻量 AI 逻辑、状态编排和定时任务序列。

> 注：可视化节点式新手引导使用的是第三方 **Behavior Designer**，见 [新手引导说明](Guide.md)；本文为项目自编写的纯代码轻量行为树。

## 一、内置节点一览

- **组合节点（Composite）**：`Sequence`（顺序）、`Seletctor`（选择）、`Filter`（前置条件过滤）、`Parallel`（并行）、`Monitor`（条件监控）、`ActiveSelector`（高优先级抢占选择）
- **装饰节点（Decorator）**：`Repeat(limit)`（重复次数）、`Inverter()`（结果取反）
- **叶子行为节点（Behavior）**：`DebugNode(msg)`、`TimerNode(seconds)`

## 二、链式构造与驱动

使用 `BehaviorTreeBuilder` 搭建树结构：组合/装饰节点会入栈，写完子节点后调用 `.Back()` 出栈返回上一层，叶子动作节点不入栈无需 `Back()`，最后调用 `.End()` 结束构造：

```csharp
var builder = new BehaviorTreeBuilder();
builder.Repeat(3)
    .Sequence()
        .DebugNode("Ok,")
        .DebugNode("It's ")
        .DebugNode("My time")
        .TimerNode(1f)
    .Back()
    .End();

// 每帧驱动（repeated = false 表示执行完成后停止，true 表示循环重跑）
builder.TreeTick(repeated: false);
```

## 三、扩展自定义节点

1. 新建类继承 `Behavior`，重写 `OnInitialize()`、`OnUpdate()`（返回 `EStatus.Running` / `Success` / `Failure`）与 `OnTerminate(EStatus)`。
2. 新建 `partial class BehaviorTreeBuilder` 扩展对应的链式包装方法（内部调用 `AddBehavior(node)`）即可在流式语法中直接使用。

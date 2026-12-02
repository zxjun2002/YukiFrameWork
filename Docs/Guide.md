# Behavior Designer 引导

## 配置引导

1. 在 Behavior Designer 打开或创建一棵 **External Behavior Tree**。自定义节点位于 **Yuki → Guide**。
2. **Guide Click** 填目标按钮的键和提示文案。强引导等待原按钮的 `onClick`，遮罩使用 `UI/BeginnerGuidance/Rect` 从全屏平滑渐缩到目标按钮并随按钮移动更新高亮，目标位于屏幕顶部时提示自动避让到底部。弱引导只显示单步提示，玩家点击目标、点击别处或执行其他输入都会以 `PlayerInterrupted` 结束这次引导。
3. 强引导可在点击后加 **Play Guide Dialogue**，指定 Visual Dialogue Editor 的 `DialogueGraph`。多句对话可连续推进，有选项时按玩家选择分支。若需要跨图，`Additional Graphs` 从 `Switch(1)` 开始编号。图中的 Event 和 Check 使用 `GuideContext.DialogueBindings` 绑定场景对象。弱引导里的对话节点显示其 `Weak Hint` 文案。
4. 用 **Create → Yuki → Guide** 建立 `GuideDefinition`，填写外部树与 `Forced` / `Weak`。强引导卡住多少秒允许跳过由 `TutorialManager` 的「卡住可跳过时长 (秒)」统一管理（计时使用真实时间，点击目标或推进对话会重新计时，配置为 0 可立即跳过）。
5. 自定义条件只需编写 `[Serializable]` 普通 C# 类并实现 `ICondition`（`Desc` 与 `CanRun(GuideContext context)`），无需创建独立的 ScriptableObject 资源文件。在 `GuideDefinition` 或 `TutorialManager` Inspector 的「执行条件」「运行时条件」标题栏点 **+** 即可内联添加、切换类型、拖拽排序并直接编辑参数。内置条件：`CheckKeyCondition`、`CheckSceneCondition`、`CheckTutorialCompletedCondition`。

执行条件在启动引导前检查一次。运行时条件在进入行为树前检查一次，随后每帧复查。列表内的条件需要全部通过，空列表直接通过。

## 业务入口

`SampleScene` 的 Hierarchy 已挂载 `TutorialManager`。在编辑模式选中它，可统一配置跳过时长，或通过「配置教程」直接编辑指定引导的执行/运行时条件。进入 Play 后，管理器移到 `DontDestroyOnLoad`，Inspector 显示当前教程、面板状态、等待队列与已完成数。查看节点状态时，展开管理器，选中以教程命名的子对象，在 **Behavior Tree** 组件上点「打开」，即可在 BD 画布中调试。

UI 模块初始化时打开常驻引导面板 `await uiManager.OpenPanelAsync<PnlTutorial>()`，`PnlTutorial` 显示后会自动绑定到 `TutorialManager`（若场景未挂载管理器会自动创建），空闲时关闭自身 `Canvas` 渲染且不拦截输入，`TutorialManager` 无需依赖 `IUIManager`。业务就绪时可直接播放或加入队列等待条件满足自动触发：

```csharp
var context = new GuideContext()
    .BindTarget("inventory.open", () => inventoryButton)
    .BindCondition("inventory.unseen", () => !tutorialCompleted)
    .BindCondition("inventory.sceneReady", () => sceneReady);

// 方式 1：直接启动并等待结果
GuideResult result = await TutorialManager.Instance.PlayAsync("Guide/Inventory", context, cancellationToken);

// 方式 2：加入队列（空闲且执行条件 + 运行时条件全部满足时自动触发）
TutorialManager.Instance.Enqueue("Guide/Inventory", context, requeueOnConditionLost: true);
```

- 管理器内置完成记录（`IsCompleted` / `MarkCompleted` / `LoadCompleted` / `IsTutorialRunningOrCompleted`）与生命周期事件（`OnTutorialStarted` / `OnTutorialFinished`），引导以 `Completed` 结束时自动记录完成态，配合 `CheckTutorialCompletedCondition` 可配置前置引导依赖。
- 目标通过回调解析，可以对应异步加载的面板或动态生成的按钮。条件键未绑定时判定为失败。
- 同时运行一条引导，`PlayAsync` 重复启动返回 `Busy`。切换活动场景、取消令牌触发或调用 `Cancel()` 都会清理引导遮罩并结束本次流程。
- `PnlTutorial` 负责矩形渐缩挖孔遮罩、高亮框、提示、对话和跳过按钮。字体、遮罩 Shader（`UI/BeginnerGuidance/Rect`）和渐缩时间（`shrinkTime`）可在预制体 Inspector 中设置。
- 强引导拦截 UGUI 的非目标点击并暂停 EventSystem 导航。直接读取输入的业务逻辑可查询 `BlocksGameplayInput`。程序化输入、手势识别器或自定义业务操作可通过 `NotifyPlayerAction()` 中断弱引导。

## 热更新

把 `GuideDefinition` 放入 `Assets/HotUpdateAssets/Guide`。构建新主包或在打包窗口的 **Preview → 一键修复** 注册内容时，打包工具会把定义加入 `HotUpdateContent`，加上 `content` 标签，并按相对路径生成地址，如 `Guide/Inventory`。行为树和对话图随定义进入资源包。`PnlTutorial` 的地址为 `Panel/PnlTutorial`。

引导运行器和自定义节点编入热更程序集 `Runtime`。BD、Visual Dialogue Editor 及其运行时依赖由 IL2CPP 主包提供，首次发布引导需要构建新主包。后续可按现有流程更新引导脚本和内容，前提是通过目标主包的 AOT 兼容检查。对话图反射调用的 AOT 字段或方法需通过 `[Preserve]` 或 `link.xml` 保留。

对话插件取自 `0598252b661e65e9a11094deeb585afe92d6b449`。本项目为它添加了 Unity 程序集定义，并限制连续自动跳转次数，以免循环的事件或条件节点卡住主线程。[Visual Dialogue Editor 源码](https://github.com/zxjun2002/Visual-Dialogue-Editor/tree/0598252b661e65e9a11094deeb585afe92d6b449)

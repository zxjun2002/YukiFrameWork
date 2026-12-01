# Behavior Designer 引导

## 配置引导

1. 在 Behavior Designer 打开或创建一棵 **External Behavior Tree**。自定义节点位于 **Yuki → Guide**。
2. **Guide Click** 填目标按钮的键和提示文案。强引导等待原按钮的 `onClick`，并随按钮移动更新高亮。弱引导只显示提示，玩家点击目标、点击别处或执行其他输入都会结束这次引导。
3. 强引导可在点击后加 **Play Guide Dialogue**，指定 Visual Dialogue Editor 的 `DialogueGraph`。多句对话可连续推进，有选项时按玩家选择分支。若需要跨图，`Additional Graphs` 从 `Switch(1)` 开始编号。图中的 Event 和 Check 使用 `GuideContext.DialogueBindings` 绑定场景对象。弱引导里的对话节点显示其 `Weak Hint` 文案。
4. 用 **Create → Yuki → Guide** 建立 `GuideDefinition`，填写外部树、`Forced` 或 `Weak`，以及无进展多久可跳过。计时使用真实时间，点击目标或推进对话会重新计时。配置为 0 可立即跳过。
5. 让自定义条件继承 `ScriptableObject` 并实现 `ICondition.CanRun(GuideContext context)`。创建条件资源后，在「运行前条件」或「运行时条件」列表点「＋ 添加条件」即可选它。也可用 **Create → Yuki → Tutorial Condition** 创建条件键资源，通过 `GuideContext.BindCondition` 绑定业务逻辑。

运行前列表在打开面板前检查一次。运行时列表在进入行为树前检查一次，随后每帧复查。列表内的条件需要全部通过，空列表直接通过。

## 业务入口

`SampleScene` 的 Hierarchy 已挂载 `TutorialManager`。在编辑模式选中它，通过「配置教程」查看和编辑两组条件。进入 Play 后，管理器移到 `DontDestroyOnLoad`，Inspector 显示当前执行的教程。查看节点状态时，展开管理器，选中以教程命名的子对象，在 **Behavior Tree** 组件上点「打开」，即可在 BD 画布中调试。

`GameSettingMgr` 初始化 `IUIManager` 后会使用场景里的管理器。其他业务场景可以在独立根对象上添加 **Yuki → Tutorial Manager**。未配置的场景会在初始化时自动创建管理器。业务就绪时，用教程地址启动对应流程。

```csharp
var context = new GuideContext()
    .BindTarget("inventory.open", () => inventoryButton)
    .BindCondition("inventory.unseen", () => !tutorialCompleted)
    .BindCondition("inventory.sceneReady", () => sceneReady);

GuideResult result = await TutorialManager.Instance.PlayAsync("Guide/Inventory", context, cancellationToken);
```

- 目标通过回调解析，可以对应异步加载的面板或动态生成的按钮。条件键未绑定时判定为失败。
- 同时运行一条引导，重复启动返回 `Busy`。切换活动场景、取消令牌触发或调用 `Cancel()` 都会关闭引导面板并清理本次流程。Manager 留在场景之间，业务可根据返回值决定进度写入时机。
- `PnlTutorial` 通过 `IUIManager.OpenPanelAsync<PnlTutorial>()` 打开，负责挖孔、高亮、提示、对话和跳过按钮。面板字体可在预制体 Inspector 中设置。
- 强引导拦截 UGUI 的非目标点击并暂停 EventSystem 导航。直接读取输入的业务逻辑可查询 `BlocksGameplayInput`。程序化输入、手势识别器或自定义业务操作可通过 `NotifyPlayerAction()` 中断弱引导。

## 热更新

把 `GuideDefinition` 放入 `Assets/HotUpdateAssets/Guide`。构建新主包或在打包窗口的 **Preview → 一键修复** 注册内容时，打包工具会把定义加入 `HotUpdateContent`，加上 `content` 标签，并按相对路径生成地址，如 `Guide/Inventory`。行为树、条件资源和对话图随定义进入资源包。`PnlTutorial` 的地址为 `Panel/PnlTutorial`。

引导运行器和自定义节点编入热更程序集 `Runtime`。BD、Visual Dialogue Editor 及其运行时依赖由 IL2CPP 主包提供，首次发布引导需要构建新主包。后续可按现有流程更新引导脚本和内容，前提是通过目标主包的 AOT 兼容检查。对话图反射调用的 AOT 字段或方法需通过 `[Preserve]` 或 `link.xml` 保留。

对话插件取自 `0598252b661e65e9a11094deeb585afe92d6b449`。本项目为它添加了 Unity 程序集定义，并限制连续自动跳转次数，以免循环的事件或条件节点卡住主线程。[Visual Dialogue Editor 源码](https://github.com/zxjun2002/Visual-Dialogue-Editor/tree/0598252b661e65e9a11094deeb585afe92d6b449)

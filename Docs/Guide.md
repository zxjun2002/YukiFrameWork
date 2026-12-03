# 引导系统与对话系统

引导（`Yuki.Guide`）与对话（`Yuki.Dialogue`）已拆分为两个独立模块：
- **引导模块**基于 **Behavior Designer + Odin Inspector**，只负责流程控制、矩形渐缩挖孔遮罩、高亮框、轻量提示气泡与跳过按钮；
- **对话模块**基于 **`NodeBasedDialogueSystem`**（Unity 原生 GraphView，零 xNode 依赖），独立提供 `DialogueManager` + `DialoguePanel`，既可被业务剧情/NPC 直接调用，也可由引导行为树里的桥接节点按需唤起。

---

## 一、配置引导

1. 在 Behavior Designer 打开或创建 **External Behavior Tree**，自定义节点位于 **Yuki → Guide**：
   - **Guide Click**：填目标按钮键和提示文案。强引导使用 `UI/BeginnerGuidance/Rect` 从全屏平滑渐缩到目标按钮并等待原按钮的 `onClick`，目标靠顶时提示自动避让到底部；弱引导只显示单步提示，任意新输入均以 `PlayerInterrupted` 结束。
   - **Guide Tip**：轻量引导说明框（说话人、立绘、正文 + 点击继续），在 `TutorialPanel` 内直接显示。
   - **Play Guide Dialogue**：薄桥接节点，指定 `DialogueContainer`（或 Addressables 地址 `dialogueAddress`），播放期间自动隐去引导遮罩，委托独立 `DialogueManager` 播完后恢复并继续后续步骤。
2. 用 **Create → Yuki → Guide** 建立 `GuideDefinition`（Odin Inspector 绘制）：
   - 填写外部行为树与 `Forced` / `Weak`；
   - 在 **执行条件**、**运行时条件** 中点 **＋** 直接内联添加 `ICondition` 实现（无需建单独的 ScriptableObject 资源），内置条件：`CheckKeyCondition`、`CheckSceneCondition`、`CheckTutorialCompletedCondition`；
   - 自定义条件只需写 `[Serializable]` 普通 C# 类并实现 `ICondition`（`Desc` 与 `CanRun(GuideContext)`）。
3. **跳过时长**由 `TutorialManager` 的「卡住可跳过时长 (秒)」统一管理（真实时间计时，点击目标/完成提示/完成对话会重置计时，仅强引导可跳过，配 0 可立即跳过）。

---

## 二、引导业务入口

`SampleScene` 的 Hierarchy 已挂载 `TutorialManager`。编辑模式选中它可统一配置跳过时长，也可在「配置教程」中用 Odin 内联编辑任意 `GuideDefinition`。

UI 模块初始化时打开常驻引导面板 `await uiManager.OpenPanelAsync<TutorialPanel>()`（`TutorialPanel` 自动绑定 `TutorialManager`，空闲时关闭自身 `Canvas` 渲染且不拦截输入，`TutorialManager` 不依赖 `IUIManager`）。

```csharp
var context = new GuideContext()
    .BindTarget("inventory.open", () => inventoryButton)
    .BindCondition("inventory.unseen", () => !tutorialCompleted)
    .BindCondition("inventory.sceneReady", () => sceneReady)
    .BindVariable("PlayerName", "Yuki");

// 方式 1：直接启动并等待结果
GuideResult result = await TutorialManager.Instance.PlayAsync("Guide/Inventory", context, cancellationToken);

// 方式 2：加入队列（空闲且执行条件 + 运行时条件满足时自动触发）
TutorialManager.Instance.Enqueue("Guide/Inventory", context, requeueOnConditionLost: true);
```

- 完成态与事件：`IsCompleted` / `MarkCompleted` / `LoadCompleted` / `IsTutorialRunningOrCompleted`、`OnTutorialStarted` / `OnTutorialFinished`。
- `TutorialPanel.prefab` Inspector 可配置遮罩 Shader（`UI/BeginnerGuidance/Rect`）与渐缩时间（`shrinkTime`）；字体直接在 Prefab 的 `Text` 组件上配置。

---

## 三、独立对话系统（`NodeBasedDialogueSystem`）

1. 在菜单打开 **Graph → Narrative Graph**（或直接双击任意 `DialogueContainer` 资源）编辑对话图：
   - 每个对话节点支持配置 `Speaker`、`Portrait`、`Text`、`Event Key` 和多个分支选项（`Add Choice`）；无选项的末节点运行时自动显示「继续」按钮并结束对话；
   - Blackboard 暴露变量支持在文本/选项中用 `[变量名]` 占位，运行时自动替换；
   - 文本、说话人和选项均优先尝试通过 `LeanLocalization` 翻译，未配置翻译键时直接显示原文；
   - 默认保存到 `Assets/HotUpdateAssets/Dialogue/<文件名>.asset`。
2. UI 模块初始化时打开常驻对话面板 `await uiManager.OpenPanelAsync<DialoguePanel>()`，业务直接调用：

```csharp
var vars = new Dictionary<string, string> { ["PlayerName"] = "Yuki" };
DialogueResult result = await DialogueManager.Instance.PlayAsync(
    "Dialogue/DemoDialogue",
    variables: vars,
    onEvent: eventKey => Debug.Log($"触发对话事件: {eventKey}"));
```

---

## 四、热更新

- `Assets/HotUpdateAssets/Guide` 下的 `GuideDefinition` 自动注册为 `Guide/<相对路径>`；
- `Assets/HotUpdateAssets/Dialogue` 下的 `DialogueContainer` 自动注册为 `Dialogue/<相对路径>`；
- `TutorialPanel` 与 `DialoguePanel` 地址分别为 `Panel/TutorialPanel`、`Panel/DialoguePanel`，均归属 `HotUpdateContent`（`content` 标签）。
- Behavior Designer、Odin 3.2.1.0、NodeBasedDialogueSystem 均位于 AOT 主包，首次接入后需重新构建一次新主包基线。

# UGUI 引用与事件生成器（独立 Binder + 显式接口契约）

本项目所有受 `UIManager` 管理的 UI 面板统一采用 **独立 Binder 组件 + 显式接口契约** 架构，将控件序列化引用、事件监听绑定、回调入口与主业务逻辑彻底隔离。

---

## 一、核心规范

- **统一命名 `XXXPanel`**：所有受 `UIManager` 管理的面板必须继承 `BasePanel<XXXPanelBinder>`（有强类型打开参数时继承 `BasePanel<XXXPanelBinder, XXXPanelArg>`），类名、主脚本文件名、Prefab 名、根节点名均以 `Panel` 结尾（如 `AUIPanel`、`TutorialPanel`、`DialoguePanel`）。禁止使用 `PnlXXX` 等混用前缀。
- **统一目录与 Addressables**：
  - 脚本目录：`Assets/Runtime/App/UIModule/Panel/XXXPanel/`
  - Prefab 路径：`Assets/HotUpdateAssets/Prefabs/Panel/XXXPanel.prefab`
  - Addressables 地址：`Panel/XXXPanel`
- **四文件职责边界**：
  - **`{PanelName}Binder.cs`**（全自动生成，每次覆写，禁止手改）：继承 `UIBinderBase`，挂载在面板 Prefab 根节点上。承载全部 `[SerializeField]` 控件引用、只读属性、事件契约接口 `I{PanelName}Events` 与 `OnBind`/`OnUnbind` 监听转发。
  - **`{PanelName}.Events.cs`**（回调隔离层）：声明 `public partial class {PanelName} : I{PanelName}Events`，所有静态控件事件回调通过**显式接口实现**（`void I{PanelName}Events.xxx()`）集中写在此文件。主逻辑中无法直接调用回调入口，签名不匹配或遗留死回调会在编译期立刻报错。
  - **`{PanelName}.cs`**（纯业务逻辑）：继承 `BasePanel<{PanelName}Binder>`，直接通过基类 `Binder` 属性访问控件。**严禁手写 `BindUIEvents()`/`UnbindUIEvents()`**（`UIManager` 与 `BasePanel` 会在打开/关闭/销毁时自动驱动 `UIBinderBase`），严禁对静态绑定按钮手写 `onClick.AddListener`。
  - **`Editor/{PanelName}.UIBindings.asset`**（编辑器专用配置）：仅保存稳定 GUID、字段名、组件类型、事件映射与相对路径快照 `lastHierarchyPath`（不写入临时 `InstanceId`/`SessionId` 或场景实例 `GlobalObjectId`，减少 Git 脏 diff）。GUID 只存于配置中，绝不写入 C# 源码，也不使用 `[FormerlySerializedAs]`。

---

## 二、两个使用入口（职责零重叠）

编辑器交互精简为两个入口，日常开发无需切来切去：

1. **日常高频：Inspector 就地编辑（推荐）**
   - **选中子控件**（如 `CheckBtn`、`NameText`）：Inspector 顶部 **“UI 引用”** 区域只操作**当前控件**（添加引用、改名、勾选 UnityEvent 监听、移除、点击“更新生成代码”）。已绑定节点在 Hierarchy 右侧会显示蓝色 `UI` 标记，悬停可查看属性与监听。
   - **选中面板根节点**：
     - 已挂载 `XXXPanelBinder` 时，直接通过组件区的 **`UI Binder（面板总控）`** Inspector 管理整张面板（查看全部引用、缺失红框与一键自动重连、改名、勾事件、恢复/清理历史移除记录、更新生成代码）。
     - 尚未挂载 `Binder`（新建或老面板首次接入）时，顶部卡片提供 **`从原 BasePanel 导入已有 UI 字段`** 与 **`生成 Binder`** 入口。
   - 选中 `.UIBindings.asset` 文件时为只读概览，可一键定位面板对象。
2. **新建 / 批量添加：`Tool → UGUI Script Generator` 窗口**
   - 也可在面板根节点 Inspector 中点击 **“打开批量窗口”** 直接带入当前面板。
   - 适合新建面板或一次性把十几个控件批量拖入窗口，自动识别组件类型并生成脚本。

---

## 三、标准使用流程

### 场景 1：新建一个 UI 面板（例如 `ShopPanel`）
1. 在场景或 Prefab 中新建根节点 `ShopPanel`（必须以 `Panel` 结尾），下面搭好 `Canvas` 及 UI 控件。
2. 打开 `Tool → UGUI Script Generator`（或逐个选中子控件在顶部添加），拖入需要代码访问或监听的控件，勾选按钮/滑条等的监听事件。
3. 确认脚本输出路径为 `Assets/Runtime/App/UIModule/Panel/`，点击 **“生成 / 更新 Binder 与事件契约”**。
4. 编译完成后，生成器自动在 `ShopPanel` 根节点挂载 `ShopPanel` 和 `ShopPanelBinder` 并赋好全部引用。
5. 在 `ShopPanel.cs` 中直接通过 `Binder.xxx` 写业务逻辑，在 `ShopPanel.Events.cs` 中实现 `void IShopPanelEvents.xxx()` 按钮响应。
6. 如该面板需要强类型打开参数，可将 `ShopPanel.cs` 基类改为 `BasePanel<ShopPanelBinder, ShopPanelArg>`，并重写 `protected override void OnShow(ShopPanelArg arg)`。

### 场景 2：正常老面板迁移（已有 Prefab + 手写 `[SerializeField]`）
适用于已经拼好 Prefab、但在老脚本里手写了 `[SerializeField]`/`public` UI 引用与 `AddListener` 的普通老面板，**全程不丢 Prefab 引用、支持渐进迁移**：
1. **对齐命名与目录**（若已符合可跳过）：
   - 在 Unity Project 窗口将旧脚本与旧 Prefab 重命名为 `XXXPanel`（Unity 自动保留 `.meta` GUID），脚本移至 `Assets/Runtime/App/UIModule/Panel/XXXPanel/`，Addressables 地址改为 `Panel/XXXPanel`。
2. **一键导入老字段并生成 Binder**：
   - 打开 `XXXPanel.prefab` 选中根节点；
   - 在顶部卡片点击 **`从原 BasePanel 导入已有 UI 字段 (N)`**（自动扫描老脚本上已赋值的 `public`/`[SerializeField]` UI 引用并导入配置）；
   - 给需要监听的交互控件勾选事件（如 `onClick`）；
   - 点击 **`生成 Binder`**。
   - 生成器会自动完成：给 `XXXPanel.cs` 类头补上 `partial` 并把 `: BasePanel` 升级为 `: BasePanel<XXXPanelBinder>`（不动业务代码），生成 `XXXPanelBinder.cs` 与 `XXXPanel.Events.cs`，编译后自动挂上 `XXXPanelBinder` 并把那 N 个引用赋好。
3. **渐进切业务代码与清理旧字段**：
   - 把老脚本里访问旧字段的地方改为 `Binder.xxx`；
   - 删除老脚本里手写的 `onClick.AddListener(...)` / `BindUIEvents()`，把事件响应迁到 `XXXPanel.Events.cs`；
   - 删掉老脚本里已废弃的旧 `[SerializeField]` 字段。

> **旧版生成器面板（带旧 `.View.cs` / `.Bind.cs`）迁移**：打开 Prefab 选中根节点时，`.UIBindings.asset` 会自动从 v1 升级到 v2 并读回原有引用；直接点击 **`生成 Binder`** 挂载并赋全引用后，切到 `Binder.xxx` 并删除旧 `.View.cs` / `.Bind.cs` 即可。

### 场景 3：纯代码动态拼 UI 的老面板迁移
适用于像早期引导/对话面板那样用 `new GameObject` 拼静态 UI 的界面（参考已迁移的 `TutorialPanel`、`DialoguePanel`）：
- 将静态节点与动态列表项模板（如 `ChoiceTemplate`）搬到 Prefab 中，交给 `Binder` 绑定；业务代码只保留数据刷新、动画与模板克隆逻辑。

---

## 四、常见维护操作

- **修改 GameObject 名称**：GUID 锁定配置与属性名，改节点名不会影响已有字段或回调，Prefab 引用零丢失。
- **安全重命名字段/属性**：在 `Binder` Inspector 或子控件顶部点 **`改名`** → 输入新名确定 → 点击 **`更新生成代码`**。编译前会捕获当前节点，编译后由 `PendingApplier` 自动重新赋给新字段并写回 Prefab，无需 `[FormerlySerializedAs]`。
- **删除节点 / 引用丢失修复**：
  - **运行时**：未重新生成前直接运行不会抛 `NullReferenceException`（`OnBind`/`OnUnbind` 均有判空保护）。
  - **误删或美术重建**：选中根节点在 `Binder` Inspector 中会标红提示原相对路径，点 **`自动重连`**（或手动拖入新节点）即可无缝接回原 GUID、字段和事件。
  - **确认废弃**：点击 **`移除引用`** 后点 **`更新生成代码`**，`Binder` 与 `IXXXEvents` 会移除该成员，编译器立即标红所有残留的死代码与死回调提醒清理。
- **恢复或清理历史记录**：移除的引用会先软删除保存在配置中；在 `Binder` Inspector 底部的 **`历史已移除记录`** 折叠区中，可随时点 **`恢复`** 或 **`彻底删除`** / **`清空全部历史记录`**。

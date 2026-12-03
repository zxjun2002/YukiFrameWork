# 项目 AI 开发规范（AGENTS.md）

本项目为 Unity + HybridCLR 热更新架构工程。所有在此仓库中开发或修改 UI 面板的 AI 智能体与开发者**必须严格遵守**以下规范。

## 1. UI 面板命名规范（强制）

- 所有受 `UIManager` 管理的界面必须继承自 `BasePanel<{PanelName}Binder>`（有强类型打开参数时继承 `BasePanel<{PanelName}Binder, {ArgType}>`，基类位于 `Main` 程序集），并声明为 `partial class`。
- **类名、主脚本文件名、Prefab 文件名、Prefab 根节点名统一采用 `XXXPanel` 命名**（以 `Panel` 结尾），脚本目录统一放在 `Assets/Runtime/App/UIModule/Panel/XXXPanel/`，Prefab 统一放在 `Assets/HotUpdateAssets/Prefabs/Panel/XXXPanel.prefab`，Addressables 地址固定为 `Panel/XXXPanel`：
  - 正确示例：`TutorialPanel`、`DialoguePanel`、`ShopPanel`、`AUIPanel`
  - 禁止命名：`PnlTutorial`、`PnlDialogue`、`ShopUI` 等前缀 `Pnl` 或非 `Panel` 结尾的混用命名。

## 2. UI 引用与事件绑定规范（严格遵守 UGUI 引用生成器架构）

开发任何 UI 面板前，必须先阅读 `Assets/Editor/UI/Generator/README.md`，并严格采用**独立 Binder + 显式接口契约**结构：

1. **四文件职责边界（严禁越界）**：
   - **`{PanelName}Binder.cs`**（全自动生成，头部带 `UGUI_BINDER_GENERATED` 标记）：
     - 继承 `UIBinderBase`，挂载在面板 Prefab 根节点上。
     - 承载全部 `[SerializeField]` 控件引用（私有字段 `_FieldName` + 公开只读属性 `FieldName`）、事件契约接口 `I{PanelName}Events` 以及所有 `AddListener`/`RemoveListener` 与转发方法。
     - **严禁在 `Binder.cs` 中手写业务逻辑**；增删 UI 引用或事件时应同步维护 `Editor/{PanelName}.UIBindings.asset` 与生成结果保持一致。
     - **严禁将 GUID 写入 C# 变量名或方法名，严禁使用 `[FormerlySerializedAs]`**；GUID 仅保存在 `.UIBindings.asset` 中用于编辑器追踪稳定身份。
   - **`{PanelName}.Events.cs`**（回调隔离层）：
     - 声明 `public partial class {PanelName} : I{PanelName}Events`。
     - **所有静态控件事件回调必须通过显式接口实现（`void I{PanelName}Events.xxx()`）集中写在此文件中**，禁止把 UI 回调塞进主逻辑 `{PanelName}.cs`，避免主逻辑误改签名或直接调用回调方法。
   - **`{PanelName}.cs`**（纯业务逻辑）：
     - 必须为 `partial class`，继承 `BasePanel<{PanelName}Binder>`（或 `BasePanel<{PanelName}Binder, TArg>`），直接通过基类提供的 `Binder` 属性访问只读控件，无需重复手写 `GetBinder<T>()`。
     - **严禁在主逻辑中手写 `BindUIEvents()` / `UnbindUIEvents()`**（`UIManager` 与 `BasePanel` 会在 `OpenPanel` / `ClosePanel` / `OnDestroy` 自动驱动 `UIBinderBase` 绑定与解绑）。
     - **严禁在主逻辑或子视图中用 `new GameObject` 拼静态 UI 节点**（静态结构应放到 Prefab 中交由 `Binder` 绑定；仅动态列表项/多选项模板允许克隆 Prefab 中的 Template）。
     - **严禁在主逻辑中对静态绑定按钮直接调用 `onClick.AddListener`**，静态控件监听统一交由 `Binder` + `I{PanelName}Events` 处理。
   - **`Editor/{PanelName}.UIBindings.asset`**（编辑器专用配置）：
     - 保存 GUID `key`、字段名、组件类型、事件映射与相对路径快照 `lastHierarchyPath`，与 `.meta` 一起提交版本库。
     - 禁止将 `InstanceId`、`SessionId`、场景实例 `GlobalObjectId` 等机器临时态写入配置。

## 3. 程序集与 HybridCLR 边界

- `Main` 为 AOT 主包程序集（含 `BasePanel`、`UIBinderBase`、`UIManager`），**禁止引用 `Runtime` 或 `Config`**。
- 业务 UI 面板与 `XXXPanelBinder` 位于 `Runtime` 热更程序集，遵循 `UIBinderBase` 基类虚方法重写，避免引入运行时反射或 AOT 泛型问题。

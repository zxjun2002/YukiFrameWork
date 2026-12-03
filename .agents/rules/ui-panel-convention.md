---
trigger: always_on
description: 强制所有 UI 面板遵守 XXXPanel 命名规范与独立 Binder + 显式接口契约生成器架构
---

# UI 面板开发强约束规则

当创建、修改或迁移任何由 `UIManager` 管理的 UI 面板时，必须严格遵守以下规则（完整说明见 `AGENTS.md` 与 `Assets/Editor/UI/Generator/README.md`）：

1. **统一命名与目录 `XXXPanel`**：所有继承 `BasePanel` 的面板类、脚本文件、Prefab 及 Addressables 地址（`Panel/XXXPanel`）必须以 `Panel` 结尾，脚本统一放在 `Assets/Runtime/App/UIModule/Panel/XXXPanel/`，Prefab 放在 `Assets/HotUpdateAssets/Prefabs/Panel/XXXPanel.prefab`，禁止使用 `PnlXXX` 等不统一前缀。
2. **必须使用独立 Binder 架构**：
   - UI 控件序列化引用与静态事件监听统一放在自动生成的 `{PanelName}Binder.cs`（继承 `UIBinderBase`），搭配同级 `Editor/{PanelName}.UIBindings.asset`。
   - 静态 UI 回调必须通过显式接口实现 `void I{PanelName}Events.xxx()` 隔离写在 `{PanelName}.Events.cs` 中，严禁写进主逻辑 `{PanelName}.cs`。
   - 主逻辑 `{PanelName}.cs` 必须为 `partial class`，继承 `BasePanel<{PanelName}Binder>`（有强类型参数时继承 `BasePanel<{PanelName}Binder, TArg>`），直接通过基类 `Binder` 属性访问控件，禁止手写 `BindUIEvents`/`UnbindUIEvents`、禁止对静态按钮手写 `AddListener`、禁止用代码动态拼装静态 UI 节点。
3. **代码整洁与安全改名**：GUID 仅保存在 `.UIBindings.asset` 中维护身份，禁止写入 C# 标识符，禁止添加 `[FormerlySerializedAs]`。

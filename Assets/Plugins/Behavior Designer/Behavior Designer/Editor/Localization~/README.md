# Behavior Designer 1.7.12 简体中文

在 Unity 中打开 **Tools → Behavior Designer → 行为树编辑器**。汉化覆盖主菜单、编辑器标签页、常用右键菜单、偏好设置、错误列表、常用节点和 Yuki 引导节点及其字段。已汉化的任务可用中英文名称搜索。插件自带的其他任务名称与说明继续显示其原始文案。

译文位于 `zh-CN.json`。汉化补丁应用于编辑器 DLL，行为树仍使用原来的任务类型、字段名和配置数据。画布上的中文标题由编辑器显示，旧树按原格式保存和读取。

需要重新生成时，从原始插件包取出 `BehaviorDesigner.Editor.dll`，用 PowerShell 运行 `PatchEditor.ps1`，传入 `OriginalDll`、`OutputDll` 和 `CecilDll` 三个路径。Unity 的 `Editor/Data/Managed/Unity.Cecil.dll` 可作为 `CecilDll`。脚本会校验输入 DLL 的 SHA-256。使用生成的 DLL 替换插件编辑器目录里的 DLL，并保留原有 `.meta`。

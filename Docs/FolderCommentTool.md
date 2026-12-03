# 文件夹注释工具（FolderCommentTool）

集成自 [FolderCommentTool](https://github.com/fenglyu1314/FolderCommentTool)（位于 `Assets/Plugins/FolderCommentTool/`），可在 Unity Project 窗口中为任意文件夹添加中文/彩色标签注释，方便团队快速识别目录职责。

## 一、使用方法

1. 在 Unity **Project** 窗口选中任意文件夹。
2. 在 **Inspector** 面板中直接输入该文件夹的注释内容并选择文字颜色，保存后即会实时显示在 Project 窗口目录右侧（如 `运行时文件夹`、`UI存放文件夹`）。
3. 可通过 Inspector 或工具设置调整显示样式、字体颜色及启用开关。

## 二、团队协作与数据存储

- 所有目录注释统一以 JSON 形式保存在 `ProjectSettings/FolderComments.json` 中（纯文本，不污染任何资产 `.meta` 文件）。
- 将 `ProjectSettings/FolderComments.json` 提交至 Git 版本库后，团队成员拉取工程即可自动看到一致的目录注释。

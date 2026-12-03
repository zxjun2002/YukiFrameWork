# 多语言解决方案（Lean Localization）

本项目集成 `Lean Localization`（位于 `Assets/Plugins/CW/LeanLocalization/`）实现文本、字体及对话内容的多语言切换。

## 一、配置语言与词条

1. 在常驻场景中放置 `LeanLocalization` 组件，添加支持的语言（例如 `English`、`Chinese` 等）并配置翻译源（`LeanLanguageCSV` 或面板内直接添加 `LeanPhrase` 词条）。
2. 为每个文本定义统一的翻译键（如 `"Title"`），并录入各语言译文。

## 二、UI 组件自动本地化

- **UGUI `Text`**：挂载 `LeanLocalizedText`，填入 `TranslationName`（词条 Key）。
- **TextMeshPro `TextMeshProUGUI`**：挂载 `LeanLocalizedTextMeshProUGUI`（及可选 `LeanLocalizedTextMeshProUGUIFont` 切换不同语种字体）。

切换语言时，场景中所有挂载了本地化组件的文本会自动刷新。

## 三、代码中切换语言与读取翻译

```csharp
using Lean.Localization;

// 切换当前语言
LeanLocalization.SetCurrentLanguageAll("English");

// 代码获取词条译文（找不到 Key 时返回第二个参数作为兜底文本）
string title = LeanLocalization.GetTranslationText("Title", "默认标题");
```

- 独立对话系统（`DialogueManager`）中的说话人、正文和选项文案均已默认接入 `LeanLocalization.GetTranslationText`，填词条 Key 自动翻译，未配置时直接显示原文。

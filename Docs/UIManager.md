# UI 管理器（UIManager）

`UIManager`（接口 `IUIManager`）位于 `Main` 程序集，负责通过 Addressables 加载、实例化、层级排序（`sortingOrder`）、缓存复用以及打开/关闭所有继承自 `BasePanel` 的 UI 面板。

## 一、面板规范

- **命名与地址**：面板类、脚本名、Prefab 名统一以 `Panel` 结尾（`XXXPanel`），脚本放在 `Assets/Runtime/App/UIModule/Panel/XXXPanel/`，Prefab 放在 `Assets/HotUpdateAssets/Prefabs/Panel/XXXPanel.prefab`，Addressables 地址固定为 `Panel/XXXPanel`。
- **继承基类**：
  - 常规面板继承 `BasePanel<XXXPanelBinder>`，基类直接提供 `Binder` 属性；
  - 需要强类型打开参数的面板继承 `BasePanel<XXXPanelBinder, XXXPanelArg>`（`XXXPanelArg` 需为引用类型 `class` 并实现 `BasePanelArg`），直接重写 `protected override void OnShow(XXXPanelArg arg)`。
- **自动绑定 UI 事件**：`UIManager` 在打开面板时自动调用 `UIBinderBase.Bind`，关闭或销毁时自动调用 `Unbind`，业务面板无需手写 `BindUIEvents` / `UnbindUIEvents`。具体面板与 Binder 生成流程见 [UGUI 引用与事件生成器说明](../Assets/Editor/UI/Generator/README.md)。

## 二、初始化与开关界面

```csharp
[Autowired] private IUIManager uiManager;

// 1. 业务场景启动时初始化 UI 相机（仅一次）
uiManager.Init(uiCamera);

// 2. 异步加载并打开界面（首次自动从 Addressables 加载 "Panel/AUIPanel" 并缓存）
var panel = await uiManager.OpenPanelAsync<AUIPanel>();

// 带强类型参数打开
await uiManager.OpenPanelAsync<ShopPanel>(new ShopPanelArg { TabId = 1 });

// 已加载过缓存的界面也可同步打开
uiManager.OpenPanel<AUIPanel>();

// 3. 关闭界面（隐藏并触发 OnClose + 自动解绑 UI 事件，保留缓存复用）
uiManager.ClosePanel<AUIPanel>();
```

## 三、生命周期顺序

1. **首次加载**：`Instantiate` → `Init(uiCamera)`（IoC 注入、绑定 `Canvas` 相机）
2. **每次打开**：`BindUIBinder()` → `OnShow(arg)` → `SetPanelOrder(sortingLayer)` → `gameObject.SetActive(true)`
3. **每次关闭**：`OnClose()` → `UnbindUIBinder()` → `gameObject.SetActive(false)`
4. **容器释放（`Dispose`）**：依次关闭已打开面板、销毁缓存实例并释放所有 Addressables 句柄。

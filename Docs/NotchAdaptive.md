# 刘海屏与安全区适配（UINotchAdaptive）

刘海屏适配模块位于 `Assets/Runtime/App/UIModule/Adaptive/`，通过 `DeviceAppService` 统一采集屏幕安全区数据（`Screen.safeArea`），在任意需要避让刘海或底部手势条的 UI 节点上挂载 `UINotchAdaptive` 即可生效。

## 一、初始化

业务入口（如 `GameSettingMgr`）启动时初始化一次 `DeviceAppService`：

```csharp
[Autowired] private DeviceAppService deviceAppService;

deviceAppService.Init();
```

## 二、组件配置

在目标 UI 节点的 `RectTransform` 上挂载 `UINotchAdaptive`，在 Inspector 中选择 `AdaptiveMode`：

| 模式 | 效果说明 | 典型场景 |
| --- | --- | --- |
| `None` | 不做偏移，保持原布局 | 默认关闭 |
| `MoveDown` | 整体下移顶部非安全区高度 | 顶部状态栏、返回按钮 |
| `MoveUp` | 整体上移底部非安全区高度 | 底部导航栏、操作按钮 |
| `DownStretch` | 下边缘向下拉伸以覆盖顶部非安全区 | 顶部全宽背景条 |
| `UpStretch` | 上边缘向上拉伸以覆盖底部非安全区 | 底部全宽背景条 |
| `DownShorten` | 上边缘向下收缩，让出顶部非安全区 | 全屏内容区避让刘海 |
| `UpShorten` | 下边缘向上收缩，让出底部非安全区 | 全屏内容区避让底部 Home 条 |
| `UpDownToInsideShorten` | 上下同时向内收缩 | 全屏滚动列表容器 |
| `UpDownToOutsideStretch` | 上下同时向外拉伸 | 全屏背景底图 |

## 三、编辑器预览

`UINotchAdaptiveEditor` 提供了自定义 Inspector，可在编辑阶段配合 Unity **Device Simulator** 切换不同机型实时检查 `HasNotch` 及上下避让高度效果。

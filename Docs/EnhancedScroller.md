# 混合列表解决方案（EnhancedScroller）

基于 `EnhancedScroller` 封装的通用多类型混合列表控制器 `EnhancedScrollerController`（位于 `Assets/Runtime/App/UIModule/EnhancedScroller/`），支持同一列表中混排多种不同高度/样式的 Cell（如分组标题 + 网格内容），并支持无抖动保位刷新与循环抽奖补间滚动。

## 一、数据与视图命名约定

控制器通过类名自动将数据类型映射到对应视图 Prefab：
- 数据类继承 `BaseCellData`，命名为 **`XXXCellData`**（例如 `HeaderCellData`、`ContentCellData`）
- 视图类继承 `EnhancedScrollerCellView`，命名为 **`XXXCellView`**（例如 `HeaderCellView`、`ContentCellView`）

```csharp
public class HeaderCellData : BaseCellData
{
    public string title;
}

public class HeaderCellView : EnhancedScrollerCellView
{
    public TextMeshProUGUI titleText;

    public override void SetData(BaseCellData data)
    {
        if (data is HeaderCellData headerData)
            titleText.text = headerData.title;
    }
}
```

- 视图生命周期：`OnInit`（首次创建仅执行一次）→ `OnShow`（每次出池）→ `SetData` → `OnHide`（每次回收，由 `cellViewWillRecycle` 自动触发）。
- 动态高度优先级：`BaseCellData.CalculateSize()` → `CellView.CalculateSize(data)` → Prefab 自身 `RectTransform` 尺寸。

## 二、面板配置与调用

1. 在挂载了 `EnhancedScroller` 的节点上添加 `EnhancedScrollerController`，将所有会用到的 `XXXCellView` Prefab 拖入 `ScrollerCellViews` 列表。
2. 在面板中传入混合数据列表（示例见 [AUIPanel.cs](../Assets/Runtime/App/UIModule/Panel/AUIPanel/AUIPanel.cs)）：

```csharp
var data = new List<BaseCellData>
{
    new HeaderCellData { title = "列表1" },
    new ContentCellData { dataIndexList = Enumerable.Range(0, 10).ToList() },
    new HeaderCellData { title = "列表2" },
    new ContentCellData { dataIndexList = Enumerable.Range(0, 20).ToList() },
};

Binder.Scroller_EnhancedScrollerController.SetData(data);

// 刷新数据并保持当前滚动位置
Binder.Scroller_EnhancedScrollerController.RefreshDataPreservePosition();

// 循环转盘/抽奖平滑滚动并精准停在目标下标
await Binder.Scroller_EnhancedScrollerController.SpinToIndexAsync(targetIndex: 3, loops: 4, totalTime: 2.5f);
```

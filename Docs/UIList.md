# 无限滚动列表（UIList / UIListMulti）

基于 `LoopScrollRect` 封装的对象池复用无限滚动列表，提供单样式 `UIList` 与多样式 `UIListMulti` 两种组件，位于 `Assets/Runtime/App/UIModule/UIList/`。

## 一、定义列表项数据与视图

数据继承 `UIListItemData`，视图继承 `UIListItem`（支持 `[Autowired]` IoC 自动注入）：

```csharp
public class MyItemData : UIListItemData
{
    public int num;
}

public class MyItem : UIListItem
{
    [SerializeField] private TextMeshProUGUI numText;

    protected override void OnShow() { /* 每次出池显示时触发，可用于注册事件 */ }

    protected override void ShowData(UIListItemData baseData)
    {
        if (baseData is MyItemData data)
            numText.text = data.num.ToString();
    }

    protected override void OnHide() { /* 每次回池隐藏时触发，务必在此解绑事件 */ }
}
```

- 生命周期顺序：`Init`（仅首次创建）→ `OnShow`（每次出池）→ `ShowData` → `OnHide`（回池）。

## 二、单样式列表（UIList）

1. 在带有 `LoopScrollRect` 的节点上挂载 `UIList`，将 `MyItem` Prefab 拖入 `item` 槽位。
2. 业务面板中绑定数据委托并设置数量：

```csharp
private readonly List<UIListItemData> _items = new();

Binder.TestUIList_UIList.SetIndexData = idx => _items[idx];
Binder.TestUIList_UIList.SetCount(_items.Count);

// 刷新当前可见项 / 平滑滚动到指定下标
Binder.TestUIList_UIList.UpdateContent();
await Binder.TestUIList_UIList.ScrollToCellWithinTimeAsync(10, 0.5f);
```

## 三、多样式混合列表（UIListMulti）

1. 在带有 `LoopScrollRectMulti` 的节点上挂载 `UIListMulti`，勾选 `isUseMultiPrefabs`，将多种 `UIListItem` Prefab 拖入 `multiPrefabs`。
2. **命名映射约定**：数据类命名为 `XXXData`，对应的 Item 组件类名必须为 `XXX`（代码按 `data.GetType().Name.Replace("Data", "")` 匹配预制体，例如 `Test_UIListItemData` ↔ `Test_UIListItem`）。
3. 业务调用方式与 `UIList` 完全一致（`SetIndexData` + `SetCount`）。

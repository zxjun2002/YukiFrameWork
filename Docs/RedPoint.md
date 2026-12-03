# 红点系统（RedPoint）

红点系统采用 **前缀树（Trie）路径聚合** 设计（`Domain.RedPointAgg` + `RedPointRepository`），子节点红点数变化会自动向上汇总到所有父节点直至 `Root`，且**监听器与树节点解耦**（节点剪枝或清零后重新出现仍会自动通知监听者）。

## 一、定义红点路径键

在 `RedPointKey` 中以 `|` 分隔层级路径：

```csharp
public class RedPointKey
{
    public const string Root = "Root";
    public const string Play = "Play";
    public const string Play_LEVEL1 = "Play|Level1";
    public const string Play_LEVEL1_HOME = "Play|Level1|HOME";
    public const string Play_LEVEL1_SHOP = "Play|Level1|SHOP";
}
```

## 二、增删红点与 UI 监听

通过 IoC 注入 `RedPointRepository`（启动时调用一次 `redPointRepository.Init()`）：

```csharp
[Autowired] private RedPointRepository redPointRepository;

// 1. 绑定 UI 回调（注册后会立刻回调一次当前红点数量，方便初始化显示）
redPointRepository.Agg.SetCallback(RedPointKey.Play_LEVEL1, OnRedDotChanged);

// 2. 增加红点（isUnique = true 时同一完整路径最多计 1 次，防重复叠加）
redPointRepository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
redPointRepository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP, isUnique: true);

// 3. 减少单个红点 / 清空整条分支（自动同步扣减所有祖先节点计数）
redPointRepository.Agg.DeleteNode(RedPointKey.Play_LEVEL1_HOME);
redPointRepository.Agg.ClearRedNode(RedPointKey.Play_LEVEL1);

// 4. 主动查询数量
int count = redPointRepository.Agg.GetRedPointNum(RedPointKey.Play);

// 5. 面板关闭时注销回调
redPointRepository.Agg.DeleteCallback(RedPointKey.Play_LEVEL1, OnRedDotChanged);

void OnRedDotChanged(int num)
{
    redDotGo.SetActive(num > 0);
}
```

# 自动读表生成工具与配置表加载

配置表系统由 **编辑器生成工具（`Tool → 配置表`）** 与 **运行时加载模块（`IConfigTable` / `ConfigTable`）** 组成，支持 `.xlsx`（多 Sheet）与 `.csv`，底层通过 `MemoryPack` 序列化为单一二进制文件 `ConfData.bytes` 供 Addressables 热更加载。

## 一、目录与配置约定

配置在 `ProjectSettings/YukiConfGenSettings.json`：
- **源表目录**：`Configs/`（按模块分目录存放 `.xlsx` / `.csv` 及对应 `.schema.json`）
- **生成代码目录**：`Assets/ConfigData/`（位于热更程序集 `Config.asmdef`，包含 `ConfData.cs` 与各模块 `RacastSet`）
- **二进制产物**：`Assets/ConfigData/Configs/ConfData.bytes`（Addressables 地址为 `ResEditorConfig.ConfsAddress`，即 `"Config/ConfData"`）

## 二、导表与注册新表

1. 在 `Configs/<模块名>/` 放入或修改 `.xlsx` / `.csv` 表格。
2. 在 Unity 菜单打开 **`Tool → 配置表`** 执行生成，会自动更新 `Assets/ConfigData/` 下的强类型结构与 `ConfData.bytes`。
3. 新增模块表后，在 [ConfigTable.cs](../Assets/Runtime/ConfigTable/ConfigTable.cs) 的 `racastSets` 字典中注册对应的 `XXXRacastSet`：

```csharp
racastSets = new Dictionary<Type, Lazy<IRacastSet>>
{
    { typeof(ItemRacastSet), new Lazy<IRacastSet>(() => new ItemRacastSet(confs)) },
    { typeof(BuffRacastSet), new Lazy<IRacastSet>(() => new BuffRacastSet(confs)) },
};
```

- **懒加载（默认）**：各 `RacastSet` 通过 `Lazy<IRacastSet>` 延迟构建索引，首次 `GetConfig<T>()` 时才初始化并缓存。
- **预加载（预热）**：需要启动时提前构建索引的高频表，将其类型加入 `ConfigTable.EagerLoadTypes` 数组即可。

## 三、运行时读取

```csharp
[Autowired] private IConfigTable configTable;

// 启动初始化（Addressables 异步加载 ConfData.bytes）
await configTable.InitAsync(ResEditorConfig.ConfsAddress);

// 读取强类型配置
var itemCfg = configTable.GetConfig<ItemRacastSet>().ItemCt[1001];
var buffCfg = configTable.GetConfig<BuffRacastSet>().GetBuffCt(101, 1);
```

- 业务查询扩展方法可写在对应 `XXXRacastSet.Logic.cs` 中，避免重新导表时覆盖手写逻辑。
- `Config` 属于热更程序集，改表或新增字段后可直接走热更发布。

# NUnit + Unity Test Framework 单元测试说明

本项目基于 Unity 官方 `com.unity.test-framework`（内置 NUnit 3）搭建分层 EditMode 单元测试体系，可直接在 Unity **Test Runner** 窗口查看全部用例、按模块/分类筛选、一键全跑（Run All）、仅跑选中项（Run Selected）以及只重跑失败项（Rerun Failed）。

## 一、如何打开与运行

1. 在 Unity 菜单栏点击 **`Tool → 单元测试 (Test Runner)`**（或 `Window → General → Test Runner`）。
2. 顶部切换到 **`EditMode`** 标签。
3. 点击 **`Run All`** 运行全部单元测试，绿色 `✓` 表示通过，红色 `✕` 点击后可在底部面板查看断言差异与堆栈；修复代码后可点 **`Rerun Failed`** 只重跑失败用例。

## 二、目录与程序集分层

| 测试程序集 | 路径 | 职责 |
| --- | --- | --- |
| `Yuki.Domain.Tests` | `Assets/Tests/Editor/Domain/` | Domain 数据仓储层（`Pet`、`RedPoint` 等）与通用框架层（`EventCenter`、`SaveSystem` 等）核心单测 |
| `Yuki.HotUpdate.Editor.Tests` | `Assets/Tests/Editor/HotUpdateTests.cs` | 热更新程序集边界、清单校验、IoC 隔离、环境路径、Git 同步与基线归档单测 |

> 所有测试程序集均配置 `"includePlatforms": ["Editor"]` 与 `"optionalUnityReferences": ["TestAssemblies"]`，**不会被打进任何主包或热更 DLL**。

## 三、如何为新的 Repository / 模块编写单测

1. 在 `Assets/Tests/Editor/Domain/<模块名>/` 下新建 `<模块名>RepositoryTests.cs`，命名空间使用 `Yuki.Tests.Domain.<模块名>`（这样在 Test Runner 树状面板里会自动按模块分组折叠）。
2. 继承 `TestFixtureBase`：
   - `CreateDomainIoC()`：创建包含 `Main + Runtime + Config` 的独立测试容器，用例结束后自动 `Dispose`；
   - `CreateTempDirectory()`：创建临时目录用于文件/存档测试，用例结束后自动清理，不污染工程与玩家存档。
3. 推荐采用中文 BDD 命名：`场景_条件_预期结果`，配合 `[Test]`、`[TestCase(...)]` 与 `[Category("Domain/模块名")]`：

```csharp
using NUnit.Framework;

namespace Yuki.Tests.Domain.Example
{
    [TestFixture]
    [Category("Domain/Example")]
    public sealed class ExampleRepositoryTests : TestFixtureBase
    {
        [Test]
        public void 初始化_默认状态_数据为空且不抛异常()
        {
            // Arrange -> Act -> Assert
        }
    }
}
```

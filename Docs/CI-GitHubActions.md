# GitHub Actions 自动化打包与热更流水线（Android & Windows）

本仓库为开源项目，可直接使用 GitHub Actions 免费云端托管环境（无需自建打包机）完成 **Android (`ubuntu-latest`)** 与 **Windows IL2CPP (`windows-latest`)** 的主包构建、基线归档、热更补丁构建及 GitHub Pages CDN 自动发布。

## 流水线与脚本一览

| 文件 | 作用 |
| --- | --- |
| `Assets/Editor/HotUpdate/HotUpdateBuildCLI.cs` | 无头（BatchMode）Unity CLI 入口，拆分主包两步编译并封装补丁构建与环境切换 |
| `.github/workflows/build-base.yml` | **主包流水线**：安装 HybridCLR → 生成 AOT/热更 DLL → 构建 Addressables 与 IL2CPP 安装包 → 归档主包基线 → 推送 CDN / 创建 Release |
| `.github/workflows/build-patch.yml` | **热更补丁流水线**：拉取对应版本主包基线 → 编译并校验补丁 DLL → 增量构建补丁 → 推送 CDN |

## 一、GitHub Secrets 配置

在仓库 `Settings → Secrets and variables → Actions → Repository secrets` 中配置以下密钥：

### 1. Unity 许可证（二选一，推荐方式 A）

- **方式 A（推荐，个人免费版最稳）：配置 `UNITY_LICENSE`**
  - 直接从你本机已激活 Unity Hub 的电脑上复制 `Unity_lic.ulf` 的**全部文本内容**填入 `UNITY_LICENSE`：
    - Windows：`C:\ProgramData\Unity\Unity_lic.ulf`
    - macOS：`/Library/Application Support/Unity/Unity_lic.ulf`
- **方式 B（账号或 Pro 序列号）：**
  - `UNITY_USERNAME`：Unity ID 邮箱
  - `UNITY_PASSWORD`：Unity ID 密码
  - `UNITY_SERIAL`：（仅 Pro/Plus 需要）序列号

### 2. CDN 与基线仓库推送权限（强烈建议配置）

- `CDN_PUSH_TOKEN`：一个对 `zxjun2002/yuki-hotupdate-cdn` 具备 **Contents: Read and write** 权限的 GitHub Fine-grained PAT（或 Classic PAT `repo` 权限）。
  - 用于在打主包后：
    1. 将 `ServerData` 增量推送至 `yuki-hotupdate-cdn` 的 `main` 分支（GitHub Pages CDN）。
    2. 将主包基线（`addressables_content_state.bin`、`manifest.json`、AOT `.bytes` 与 `.meta`、裁剪后 `StrippedAOT` DLL）归档至 `yuki-hotupdate-cdn` 的 `hotupdate-baselines` 分支（不会暴露在 `main` 分支的 GitHub Pages 上）。
  - 若暂不配置，流水线仍会成功构建并将安装包、CDN 产物与基线全部保留在当次运行的 Workflow Artifacts 中供手动下载。

### 3. Android 正式签名（可选）

不配置时自动使用 Unity 默认 Debug Keystore（适合测试验证）。如需正式签名，补充以下 4 项：

- `ANDROID_KEYSTORE_BASE64`：Keystore 文件的 Base64 编码（PowerShell：`[Convert]::ToBase64String([IO.File]::ReadAllBytes("your.keystore"))`）
- `ANDROID_KEYSTORE_PASS`：Keystore 密码
- `ANDROID_KEYALIAS_NAME`：Alias 名称
- `ANDROID_KEYALIAS_PASS`：Alias 密码

## 二、日常使用流程

### 1. 构建新主包

1. 进入 GitHub 仓库 `Actions → Build Base Player (Android & Windows) → Run workflow`。
2. 选择参数：
   - `environment`：`Dev` 或 `Release`
   - `version`：留空自动读取 `ProjectSettings.asset` 的 `bundleVersion`，或手动指定（如 `0.2.0`）
   - `platform`：`all`（同时打 Android + Windows）、`Android` 或 `StandaloneWindows64`
   - `publish_cdn` / `save_baseline`：默认开启，构建后自动汇总单次推送（避免双平台并行 push 冲突）
   - `create_release`：默认开启，构建完成后自动创建/更新 GitHub Release 并挂载 `.apk`/`.aab` 与 Windows `.zip`（`Dev` 环境标记为 Pre-release，`Release` 环境为正式 Release）
3. 完成后可在当次运行的 **Artifacts** 或 **Releases** 下载安装包，CDN 地址与本地打包窗口一致（如 `https://zxjun2002.github.io/yuki-hotupdate-cdn/dev/0.2.0/Android`）。

### 2. 发布热更补丁

1. 修改 `Runtime` / `Config` 代码或 `Assets/HotUpdateAssets` 下的业务资源并推送代码。
2. 进入 `Actions → Build HotUpdate Patch (Android & Windows) → Run workflow`。
3. 选择对应的 `environment`、`version`（必须与已归档的主包版本一致）和 `platform`。
4. 流水线会自动从 `yuki-hotupdate-cdn@hotupdate-baselines` 恢复该主包的基线与 AOT `.meta`（保持静态组 GUID 不变），完成补丁 DLL 的 AOT 兼容性检查、Addressables 增量补丁构建并推送至 CDN。

## 三、注意事项

- **不要把 `HybridCLRData/` 提交进主仓库**：当前 `.gitignore` 已忽略 `HybridCLRData/`；如本地曾误追踪旧文件，请用 `git rm -r --cached HybridCLRData` 清理索引，避免污染 CI 检出环境。
- **HybridCLR 下载源**：CI 中 `HotUpdateBuildCLI` 默认通过 `-hotHybridClrSource github` 临时从 GitHub 镜像拉取 `hybridclr` 与 `il2cpp_plus`（不修改仓库受控的 `ProjectSettings/HybridCLRSettings.asset`），避免海外云端 Runner 访问 Gitee 超时。
- **Android 架构**：CI 默认启用 IL2CPP + `ARM64`（构建更快，适配主流设备）；如需兼容老旧 32 位设备，触发时将 `android_arch` 切换为 `all`（ARMv7 + ARM64）。

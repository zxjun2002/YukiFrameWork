using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using Debug = UnityEngine.Debug;

namespace Yuki.Editor.HotUpdate
{
    public sealed class HotUpdateGitPublishResult
    {
        public bool SkippedNoChanges;
        public int CopiedFileCount;
        public int RemovedFileCount;
        public string RepositoryDirectory;
        public string TargetSubDirectory;
        public string CommitMessage;
        public string LiveUrl;
    }

    public static class HotUpdateGitPublisher
    {
        private const int GitTimeoutMs = 180000;

        public static string GetCacheDirectory(string gitRepoUrl, string gitBranch)
        {
            string normalizedUrl = (gitRepoUrl ?? string.Empty).Trim().ToLowerInvariant();
            string normalizedBranch = (gitBranch ?? "main").Trim().ToLowerInvariant();
            string repoName = ExtractSafeRepoName(normalizedUrl);
            string hash = ComputeShortHash(normalizedUrl + "|" + normalizedBranch);
            return Path.GetFullPath(Path.Combine("Library", "HotUpdateGitCache", $"{repoName}-{hash}"));
        }

        public static string RefreshCache(HotUpdateEnvironment environment)
        {
            HotUpdateEnvironmentConfig.ValidateEnvironment(environment);
            if (environment.publishMode != HotUpdatePublishMode.GitPush)
                throw new BuildFailedException($"环境「{environment.name}」未启用 Git 发布模式。");
            EnsureGitAvailable();
            string repoDir = GetCacheDirectory(environment.gitRepoUrl, environment.gitBranch);
            PrepareRepository(repoDir, environment.gitRepoUrl.Trim(), environment.gitBranch.Trim());
            return repoDir;
        }

        public static HotUpdateGitPublishResult Publish(
            HotUpdateEnvironment environment,
            string sourceDirectory,
            string version,
            BuildTarget target,
            string buildKind)
        {
            HotUpdateEnvironmentConfig.ValidateEnvironment(environment);
            if (environment.publishMode != HotUpdatePublishMode.GitPush)
                throw new BuildFailedException($"环境「{environment.name}」未启用 Git 发布模式。");
            if (environment.isolateByVersion)
                HotUpdateEnvironmentConfig.ValidateVersion(version);

            string fullSource = Path.GetFullPath(sourceDirectory ?? string.Empty);
            if (!Directory.Exists(fullSource) || Directory.GetFiles(fullSource, "*", SearchOption.AllDirectories).Length == 0)
                throw new BuildFailedException($"未找到可发布的远程构建产物：{fullSource}");

            string relativeSubDir = HotUpdateEnvironmentConfig.ResolveRelativeDirectory(environment, version, target);
            string repoDir = GetCacheDirectory(environment.gitRepoUrl, environment.gitBranch);
            string branch = environment.gitBranch.Trim();
            string repoUrl = environment.gitRepoUrl.Trim();

            EnsureGitAvailable();
            PrepareRepository(repoDir, repoUrl, branch);
            EnsureNoJekyllFile(repoDir);

            string targetDir = Path.Combine(repoDir, relativeSubDir.Replace('/', Path.DirectorySeparatorChar));
            var (copiedCount, removedCount) = SyncDirectory(fullSource, targetDir, environment.pruneRemovedFiles);

            RunGit(repoDir, "add -A");
            string status = RunGit(repoDir, "status --porcelain").Trim();
            string liveUrl = HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(environment, version, target);
            if (string.IsNullOrEmpty(status))
            {
                Debug.Log($"[HotUpdate] Git 产物无变化，跳过推送（{environment.name} → {relativeSubDir}）。");
                return new HotUpdateGitPublishResult
                {
                    SkippedNoChanges = true,
                    CopiedFileCount = copiedCount,
                    RemovedFileCount = removedCount,
                    RepositoryDirectory = repoDir,
                    TargetSubDirectory = relativeSubDir,
                    LiveUrl = liveUrl
                };
            }

            string kind = string.IsNullOrWhiteSpace(buildKind) ? "build" : buildKind.Trim();
            string commitMessage = $"hotupdate({environment.name}): {target} v{version} {kind} {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
            RunGit(repoDir, $"commit -m {QuoteArg(commitMessage)}");
            RunGit(repoDir, $"push origin {QuoteArg("HEAD:" + branch)}");

            Debug.Log($"[HotUpdate] 已推送热更产物至 Git 远端：{relativeSubDir}（复制 {copiedCount} 个文件，清理 {removedCount} 个旧文件）。CDN 地址：{liveUrl}");
            return new HotUpdateGitPublishResult
            {
                SkippedNoChanges = false,
                CopiedFileCount = copiedCount,
                RemovedFileCount = removedCount,
                RepositoryDirectory = repoDir,
                TargetSubDirectory = relativeSubDir,
                CommitMessage = commitMessage,
                LiveUrl = liveUrl
            };
        }

        public static (int copiedCount, int removedCount) SyncDirectory(string sourceDirectory, string targetDirectory, bool pruneRemovedFiles)
        {
            if (!Directory.Exists(sourceDirectory))
                throw new DirectoryNotFoundException($"源目录不存在：{sourceDirectory}");

            Directory.CreateDirectory(targetDirectory);
            string normalizedSource = Path.GetFullPath(sourceDirectory);
            string normalizedTarget = Path.GetFullPath(targetDirectory);

            var expectedRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int copied = 0;
            foreach (string sourceFile in Directory.GetFiles(normalizedSource, "*", SearchOption.AllDirectories))
            {
                string relative = GetRelativePathCompat(normalizedSource, sourceFile);
                expectedRelativePaths.Add(relative);
                string destinationFile = Path.Combine(normalizedTarget, relative);
                string destinationDir = Path.GetDirectoryName(destinationFile);
                if (!string.IsNullOrEmpty(destinationDir)) Directory.CreateDirectory(destinationDir);
                File.Copy(sourceFile, destinationFile, true);
                copied++;
            }

            int removed = 0;
            if (pruneRemovedFiles)
            {
                foreach (string existingFile in Directory.GetFiles(normalizedTarget, "*", SearchOption.AllDirectories))
                {
                    string relative = GetRelativePathCompat(normalizedTarget, existingFile);
                    if (expectedRelativePaths.Contains(relative)) continue;
                    File.Delete(existingFile);
                    removed++;
                }

                foreach (string dir in Directory.GetDirectories(normalizedTarget, "*", SearchOption.AllDirectories)
                             .OrderByDescending(path => path.Length))
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
            }

            return (copied, removed);
        }

        private static void EnsureGitAvailable()
        {
            try { RunGit(Directory.GetCurrentDirectory(), "--version"); }
            catch (Exception ex)
            {
                throw new BuildFailedException($"未检测到可用的 git 命令行工具，请先安装 Git 并加入 PATH。\n{ex.Message}");
            }
        }

        private static void PrepareRepository(string repoDir, string repoUrl, string branch)
        {
            string gitMetaDir = Path.Combine(repoDir, ".git");
            if (!Directory.Exists(gitMetaDir))
            {
                if (Directory.Exists(repoDir)) DeleteDirectoryForce(repoDir);
                string parent = Path.GetDirectoryName(repoDir);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                RunGit(parent ?? Directory.GetCurrentDirectory(),
                    $"clone --branch {QuoteArg(branch)} --single-branch --depth 1 {QuoteArg(repoUrl)} {QuoteArg(repoDir)}");
                return;
            }

            RunGit(repoDir, $"remote set-url origin {QuoteArg(repoUrl)}");
            RunGit(repoDir, $"fetch origin {QuoteArg(branch)} --depth 1");
            RunGit(repoDir, $"checkout -B {QuoteArg(branch)} {QuoteArg("origin/" + branch)}");
            RunGit(repoDir, "clean -fd");
        }

        private static void EnsureNoJekyllFile(string repoDir)
        {
            string noJekyll = Path.Combine(repoDir, ".nojekyll");
            if (!File.Exists(noJekyll))
                File.WriteAllText(noJekyll, string.Empty, new UTF8Encoding(false));
        }

        private static string RunGit(string workingDirectory, string arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            var output = new StringBuilder();
            var error = new StringBuilder();
            using (var process = new Process { StartInfo = startInfo })
            {
                process.OutputDataReceived += (_, e) => { if (e.Data != null) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) error.AppendLine(e.Data); };
                if (!process.Start())
                    throw new BuildFailedException($"无法启动 git 命令：git {SanitizeForLog(arguments)}");
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(GitTimeoutMs))
                {
                    try { process.Kill(); } catch { }
                    throw new BuildFailedException($"git 命令执行超时（>{GitTimeoutMs / 1000}s）：git {SanitizeForLog(arguments)}");
                }
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    string detail = error.ToString().Trim();
                    if (string.IsNullOrEmpty(detail)) detail = output.ToString().Trim();
                    throw new BuildFailedException($"git 命令失败（退出码 {process.ExitCode}）：git {SanitizeForLog(arguments)}\n{SanitizeForLog(detail)}");
                }
                return output.ToString();
            }
        }

        private static string ExtractSafeRepoName(string url)
        {
            string trimmed = url.TrimEnd('/');
            if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(0, trimmed.Length - 4);
            int slash = Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf(':'));
            string segment = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
            string safe = new string(segment.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_').ToArray());
            return string.IsNullOrEmpty(safe) ? "cdn-repo" : safe;
        }

        private static string ComputeShortHash(string input)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
                var sb = new StringBuilder(12);
                for (int i = 0; i < 6; i++) sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static string QuoteArg(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";

        private static string SanitizeForLog(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd < 0) return text;
            int at = text.IndexOf('@', schemeEnd + 3);
            int slash = text.IndexOf('/', schemeEnd + 3);
            if (at > schemeEnd + 3 && (slash < 0 || at < slash))
                return text.Substring(0, schemeEnd + 3) + "***@" + text.Substring(at + 1);
            return text;
        }

        private static string GetRelativePathCompat(string rootDirectory, string fullPath)
        {
            string root = rootDirectory.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? rootDirectory
                : rootDirectory + Path.DirectorySeparatorChar;
            var rootUri = new Uri(root);
            var fileUri = new Uri(fullPath);
            return Uri.UnescapeDataString(rootUri.MakeRelativeUri(fileUri).ToString())
                .Replace('/', Path.DirectorySeparatorChar);
        }

        private static void DeleteDirectoryForce(string path)
        {
            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(path, true);
        }
    }
}

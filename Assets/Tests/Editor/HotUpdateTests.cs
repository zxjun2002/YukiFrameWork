using System;
using System.Collections.Generic;
using System.IO;
using MIKUFramework.IOC;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using Yuki.Editor.HotUpdate;
using Yuki.HotUpdate;

public sealed class HotUpdateTests
{
    private static HotUpdateManifest Manifest() => new HotUpdateManifest
    {
        buildTarget = "StandaloneWindows64",
        hotUpdateAssemblies = new[] { "Config.dll", "Runtime.dll" },
        aotAssemblies = new[] { "mscorlib.dll", "Main.dll" }
    };

    [Test]
    public void AcceptsHotAssembliesAndMainMetadata()
    {
        Assert.DoesNotThrow(() => HotUpdateLoader.ValidateManifest(Manifest()));
    }

    [TestCase("Config.dll")]
    [TestCase("config.dll")]
    [TestCase("../Other.dll")]
    [TestCase("Other")]
    public void RejectsDuplicateOrInvalidAssemblyNames(string name)
    {
        var manifest = Manifest();
        manifest.aotAssemblies = new[] { name };
        Assert.Throws<InvalidOperationException>(() => HotUpdateLoader.ValidateManifest(manifest));
    }

    [Test]
    public void RejectsMainAsHotAssembly()
    {
        var manifest = Manifest();
        manifest.hotUpdateAssemblies = new[] { "Main.dll" };
        manifest.aotAssemblies = Array.Empty<string>();
        Assert.Throws<InvalidOperationException>(() => HotUpdateLoader.ValidateManifest(manifest));
    }

    [Test]
    public void RejectsMissingManifest()
    {
        Assert.Throws<InvalidOperationException>(() => HotUpdateLoader.ValidateManifest(null));
    }

    [Test]
    public void FrameworkDoesNotReferenceHotAssemblies()
    {
        Assert.DoesNotThrow(HotUpdateBuild.ValidateAssemblyBoundary);
    }

    [Test]
    public void IocCanBeScopedToMainWithoutHotBusiness()
    {
        using (var container = new MIKUIoC(assemblies: new[] { typeof(IoCHelper).Assembly }))
        {
            Assert.That(container.GetBean<IEventCenter>(), Is.InstanceOf<EventCenter>());
            Assert.Throws<KeyNotFoundException>(() => container.GetBean<IConfigTable>());
        }
    }

    [Test]
    public void IocReportsMissingFrameworkDependenciesInIsolatedBusiness()
    {
        Assert.Throws<Exception>(() => new MIKUIoC(assemblies: new[] { typeof(GameSettingMgr).Assembly }));
    }

    [Test]
    public void HotInitializersRespectPhaseOrderAndSceneBoundary()
    {
        InitializationProbe.Calls.Clear();
        HotfixInitialization.Invoke(new[] { GetType().Assembly }, false);
        CollectionAssert.AreEqual(new[] { "subsystem", "assemblies", "before-early", "before-late" }, InitializationProbe.Calls);
        HotfixInitialization.Invoke(new[] { GetType().Assembly }, true);
        Assert.That(InitializationProbe.Calls[4], Is.EqualTo("after"));
    }

    [Test]
    public void EnvironmentBuildsExpectedTemplatesAndResolvedPaths()
    {
        var env = new HotUpdateEnvironment
        {
            name = "Dev",
            cdnBaseUrl = "https://zxjun2002.github.io/yuki-hotupdate-cdn/",
            remoteBuildRoot = "ServerData/",
            pathPrefix = "/dev/",
            isolateByVersion = true,
            publishMode = HotUpdatePublishMode.GitPush,
            gitRepoUrl = "https://github.com/zxjun2002/yuki-hotupdate-cdn.git",
            gitBranch = "main"
        };

        Assert.DoesNotThrow(() => HotUpdateEnvironmentConfig.ValidateEnvironment(env));
        Assert.That(HotUpdateEnvironmentConfig.GetProfileName(env), Is.EqualTo("Env_Dev"));
        Assert.That(HotUpdateEnvironmentConfig.BuildRemoteBuildPath(env),
            Is.EqualTo("ServerData/dev/[UnityEditor.PlayerSettings.bundleVersion]/[BuildTarget]"));
        Assert.That(HotUpdateEnvironmentConfig.BuildRemoteLoadPath(env),
            Is.EqualTo("https://zxjun2002.github.io/yuki-hotupdate-cdn/dev/[UnityEditor.PlayerSettings.bundleVersion]/[BuildTarget]"));
        Assert.That(HotUpdateEnvironmentConfig.ResolveRemoteBuildDirectory(env, "0.2.0", BuildTarget.StandaloneWindows64),
            Is.EqualTo("ServerData/dev/0.2.0/StandaloneWindows64"));
        Assert.That(HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(env, "0.2.0", BuildTarget.StandaloneWindows64),
            Is.EqualTo("https://zxjun2002.github.io/yuki-hotupdate-cdn/dev/0.2.0/StandaloneWindows64"));
    }

    [TestCase("")]
    [TestCase("1.0/beta")]
    [TestCase("1.0 ..")]
    [TestCase(" 1.0")]
    public void RejectsInvalidBundleVersions(string invalidVersion)
    {
        Assert.Throws<BuildFailedException>(() => HotUpdateEnvironmentConfig.ValidateVersion(invalidVersion));
    }

    [Test]
    public void RejectsInvalidEnvironmentConfig()
    {
        var badUrl = new HotUpdateEnvironment { name = "Dev", cdnBaseUrl = "ftp://example.com" };
        Assert.Throws<BuildFailedException>(() => HotUpdateEnvironmentConfig.ValidateEnvironment(badUrl));

        var missingGit = new HotUpdateEnvironment
        {
            name = "Dev",
            cdnBaseUrl = "https://example.com",
            publishMode = HotUpdatePublishMode.GitPush,
            gitRepoUrl = ""
        };
        Assert.Throws<BuildFailedException>(() => HotUpdateEnvironmentConfig.ValidateEnvironment(missingGit));

        var traversal = new HotUpdateEnvironment
        {
            name = "Dev",
            cdnBaseUrl = "https://example.com",
            pathPrefix = "../escape"
        };
        Assert.Throws<BuildFailedException>(() => HotUpdateEnvironmentConfig.ValidateEnvironment(traversal));
    }

    [Test]
    public void GitSyncPreservesOldBundlesByDefaultAndPrunesWhenRequested()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "YukiGitSyncTest_" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(tempRoot, "src");
        string target = Path.Combine(tempRoot, "dst");
        try
        {
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(source, "catalog.json"), "v2");
            File.WriteAllText(Path.Combine(source, "new.bundle"), "new");
            File.WriteAllText(Path.Combine(target, "old.bundle"), "old");

            var incremental = HotUpdateGitPublisher.SyncDirectory(source, target, pruneRemovedFiles: false);
            Assert.That(incremental.copiedCount, Is.EqualTo(2));
            Assert.That(incremental.removedCount, Is.EqualTo(0));
            Assert.That(File.Exists(Path.Combine(target, "old.bundle")), Is.True);
            Assert.That(File.ReadAllText(Path.Combine(target, "catalog.json")), Is.EqualTo("v2"));

            var pruned = HotUpdateGitPublisher.SyncDirectory(source, target, pruneRemovedFiles: true);
            Assert.That(pruned.copiedCount, Is.EqualTo(2));
            Assert.That(pruned.removedCount, Is.EqualTo(1));
            Assert.That(File.Exists(Path.Combine(target, "old.bundle")), Is.False);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Test]
    public void ProjectScopeInspectorReportsRemoteContentGroup()
    {
        var scope = HotUpdatePackageInspector.InspectProjectScope();
        Assert.That(scope.ContentGroupIsLocal, Is.False);
        Assert.That(scope.RemoteAssets, Has.Some.Matches<ProjectAssetEntryInfo>(a => a.Address == "Scenes/Main"));
        Assert.That(scope.RemoteAssets, Has.Some.Matches<ProjectAssetEntryInfo>(a => a.Address == "Config/ConfData"));
        Assert.That(scope.RemoteAssets, Has.Some.Matches<ProjectAssetEntryInfo>(a => a.Address == "Panel/AUIPanel"));
    }

    [Test]
    public void FormatsByteSizesHumanReadably()
    {
        Assert.That(HotUpdatePackageInspector.FormatBytes(512), Is.EqualTo("512 B"));
        Assert.That(HotUpdatePackageInspector.FormatBytes(2048), Is.EqualTo("2.0 KB"));
        Assert.That(HotUpdatePackageInspector.FormatBytes(2 * 1024 * 1024), Is.EqualTo("2.00 MB"));
    }

    [Test]
    public void BaselineArchiveBuildsVersionedDirectoryAndLabel()
    {
        string dir = HotUpdateBaselineArchive.GetArchiveDirectory("Dev", BuildTarget.StandaloneWindows64, "0.2.0");
        string normalized = dir.Replace('\\', '/');
        Assert.That(normalized, Does.EndWith("HotUpdateBaselines/Releases/Dev/StandaloneWindows64/0.2.0"));

        var record = new HotUpdateBaselineRecord
        {
            environmentName = "Dev",
            version = "0.2.0",
            createdAt = "2026-11-30 15:33",
            isCurrentWorkspaceFallback = false
        };
        Assert.That(record.DisplayLabel, Is.EqualTo("[Dev] v0.2.0（已归档 · 2026-11-30 15:33）"));
    }
}

internal static class InitializationProbe
{
    internal static readonly List<string> Calls = new List<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void After() => Calls.Add("after");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad), HotfixInitOrder(100)]
    private static void BeforeLate() => Calls.Add("before-late");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad), HotfixInitOrder(-10)]
    private static void BeforeEarly() => Calls.Add("before-early");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration), HotfixInitOrder(1000)]
    private static void Subsystem() => Calls.Add("subsystem");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void Assemblies() => Calls.Add("assemblies");
}


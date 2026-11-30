using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Domain;
using MIKUFramework.IOC;
using NUnit.Framework;

namespace Yuki.Tests
{
    /// <summary>
    /// 单元测试基类：统一管理临时目录与 IoC 测试容器的生命周期，确保用例间完全隔离。
    /// </summary>
    public abstract class TestFixtureBase
    {
        private readonly List<IDisposable> _disposables = new List<IDisposable>();
        private readonly List<string> _tempDirectories = new List<string>();

        [TearDown]
        public virtual void BaseTearDown()
        {
            for (int i = _disposables.Count - 1; i >= 0; i--)
            {
                try { _disposables[i]?.Dispose(); }
                catch { }
            }
            _disposables.Clear();

            for (int i = _tempDirectories.Count - 1; i >= 0; i--)
            {
                string dir = _tempDirectories[i];
                try
                {
                    if (Directory.Exists(dir))
                        Directory.Delete(dir, true);
                }
                catch { }
            }
            _tempDirectories.Clear();
        }

        protected T TrackDisposable<T>(T disposable) where T : IDisposable
        {
            if (disposable != null) _disposables.Add(disposable);
            return disposable;
        }

        protected MIKUIoC CreateIoC(params Assembly[] assemblies)
        {
            var container = new MIKUIoC(assemblies: assemblies);
            return TrackDisposable(container);
        }

        protected MIKUIoC CreateDomainIoC()
        {
            return CreateIoC(typeof(IoCHelper).Assembly, typeof(PetRepository).Assembly, typeof(ConfData).Assembly);
        }

        protected string CreateTempDirectory(string prefix = "YukiTest")
        {
            string dir = Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            _tempDirectories.Add(dir);
            return dir;
        }
    }
}

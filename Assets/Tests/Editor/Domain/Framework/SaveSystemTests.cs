using System;
using System.IO;
using System.Text;
using Domain;
using NUnit.Framework;
using Yuki.SaveSystem;

namespace Yuki.Tests.Framework
{
    [TestFixture]
    [Category("Framework/SaveSystem")]
    public sealed class SaveSystemTests : TestFixtureBase
    {
        private string CreateTempDbPath()
        {
            string dir = CreateTempDirectory("YukiSaveTest");
            return Path.Combine(dir, "TestSave.sqlite3");
        }

        [Test]
        public void 加密存档_写入Player与背包后重开_数据完整持久化()
        {
            string dbPath = CreateTempDbPath();

            using (var db = SaveDatabase.OpenFile(dbPath))
            {
                var players = db.Table<Player>();
                var inventory = db.Table<InventoryTable>();

                db.Transaction(_ =>
                {
                    players.Save(new Player { Id = 1, Name = "Yuki", Level = 10, Gold = 2500 });
                    inventory.SaveAll(new[]
                    {
                        new InventoryTable { Id = 1, PlayerId = 1, ItemId = 1001, Name = "生命药水", Count = 5 },
                        new InventoryTable { Id = 2, PlayerId = 1, ItemId = 1002, Name = "铁剑", Count = 1 }
                    });
                });
            }

            using (var reopened = SaveDatabase.OpenFile(dbPath))
            {
                var player = reopened.Table<Player>().Find(1);
                var items = reopened.Table<InventoryTable>().Where(x => x.PlayerId == 1);

                Assert.That(player, Is.Not.Null);
                Assert.That(player.Name, Is.EqualTo("Yuki"));
                Assert.That(player.Level, Is.EqualTo(10));
                Assert.That(player.Gold, Is.EqualTo(2500));
                Assert.That(items.Count, Is.EqualTo(2));
            }
        }

        [Test]
        public void 加密存档_检查落盘字节内容_不包含明文SQLite头与敏感字段()
        {
            string dbPath = CreateTempDbPath();
            const string secretName = "SuperSecretPlayerName_9527";

            using (var db = SaveDatabase.OpenFile(dbPath))
            {
                db.Table<Player>().Save(new Player { Id = 1, Name = secretName, Level = 99, Gold = 999999 });
            }

            byte[] rawBytes = File.ReadAllBytes(dbPath);
            string asciiPreview = Encoding.ASCII.GetString(rawBytes);

            Assert.That(rawBytes.Length, Is.GreaterThan(0));
            Assert.That(asciiPreview, Does.Not.StartWith("SQLite format 3"));
            Assert.That(asciiPreview, Does.Not.Contain(secretName));
        }

        [Test]
        public void 多表事务_中途抛出异常_全部表变更原子回滚()
        {
            string dbPath = CreateTempDbPath();

            using (var db = SaveDatabase.OpenFile(dbPath))
            {
                var players = db.Table<Player>();
                var inventory = db.Table<InventoryTable>();
                players.Save(new Player { Id = 1, Name = "初始玩家", Level = 1, Gold = 100 });

                Assert.Throws<InvalidOperationException>(() =>
                {
                    db.Transaction(_ =>
                    {
                        players.Save(new Player { Id = 1, Name = "修改后玩家", Level = 99, Gold = 9999 });
                        inventory.Save(new InventoryTable { Id = 1, PlayerId = 1, ItemId = 1001, Name = "回滚物品", Count = 3 });
                        throw new InvalidOperationException("模拟事务中断");
                    });
                });

                var afterPlayer = players.Find(1);
                Assert.That(afterPlayer.Name, Is.EqualTo("初始玩家"));
                Assert.That(afterPlayer.Gold, Is.EqualTo(100));
                Assert.That(inventory.Count(), Is.EqualTo(0));
            }
        }

        [Test]
        public void 条件查询与删除_按数量筛选并批量删除_剩余记录准确()
        {
            string dbPath = CreateTempDbPath();

            using (var db = SaveDatabase.OpenFile(dbPath))
            {
                var inventory = db.Table<InventoryTable>();
                inventory.SaveAll(new[]
                {
                    new InventoryTable { Id = 1, PlayerId = 1, ItemId = 1001, Name = "药水A", Count = 1 },
                    new InventoryTable { Id = 2, PlayerId = 1, ItemId = 1002, Name = "药水B", Count = 5 },
                    new InventoryTable { Id = 3, PlayerId = 1, ItemId = 1003, Name = "药水C", Count = 10 }
                });

                Assert.That(inventory.Count(x => x.Count >= 5), Is.EqualTo(2));

                int deleted = inventory.DeleteWhere(x => x.Count < 5);
                Assert.That(deleted, Is.EqualTo(1));
                Assert.That(inventory.Count(), Is.EqualTo(2));
                Assert.That(inventory.Find(1), Is.Null);
            }
        }
    }
}

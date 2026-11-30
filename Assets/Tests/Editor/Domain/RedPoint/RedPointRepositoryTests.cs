using System.Collections.Generic;
using Domain;
using NUnit.Framework;

namespace Yuki.Tests.Domain.RedPoint
{
    [TestFixture]
    [Category("Domain/RedPoint")]
    public sealed class RedPointRepositoryTests : TestFixtureBase
    {
        private RedPointRepository _repository;

        [SetUp]
        public void SetUp()
        {
            _repository = new RedPointRepository();
            _repository.Init();
        }

        [Test]
        public void 仓储初始化_多次调用_保持单例聚合不覆盖已有数据()
        {
            var firstAgg = _repository.Agg;
            firstAgg.AddNode(RedPointKey.Play_LEVEL1_HOME);

            _repository.Init();

            Assert.That(_repository.Agg, Is.SameAs(firstAgg));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_HOME), Is.EqualTo(1));
        }

        [Test]
        public void 仓储清空_清除聚合引用_再次初始化生成全新空树()
        {
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP);

            _repository.Clear();
            Assert.That(_repository.Agg, Is.Null);

            _repository.Init();
            Assert.That(_repository.Agg, Is.Not.Null);
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_SHOP), Is.EqualTo(0));
            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(0));
        }

        [Test]
        public void 添加节点_多级路径累加_根节点与全部祖先计数同步递增()
        {
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL2_HOME);

            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(3));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play), Is.EqualTo(3));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1), Is.EqualTo(2));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL2), Is.EqualTo(1));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_HOME), Is.EqualTo(1));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_SHOP), Is.EqualTo(1));
        }

        [TestCase(true, 1)]
        [TestCase(false, 2)]
        public void 添加节点_唯一开关控制_按预期决定是否重复计数(bool isUnique, int expectedCount)
        {
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME, isUnique);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME, isUnique);

            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_HOME), Is.EqualTo(expectedCount));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1), Is.EqualTo(expectedCount));
            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(expectedCount));
        }

        [Test]
        public void 删除节点_递减至零_自动剪枝移除空叶子并更新祖先计数()
        {
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
            Assert.That(_repository.Agg.FindNode(RedPointKey.Play_LEVEL1_HOME), Is.Not.Null);

            _repository.Agg.DeleteNode(RedPointKey.Play_LEVEL1_HOME);

            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_HOME), Is.EqualTo(0));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1), Is.EqualTo(0));
            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(0));
            Assert.That(_repository.Agg.FindNode(RedPointKey.Play_LEVEL1_HOME), Is.Null);
            Assert.That(_repository.Agg.FindNode(RedPointKey.Play), Is.Null);
        }

        [Test]
        public void 删除节点_存在同级兄弟红点_仅扣减对应分支不误删兄弟节点()
        {
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP);

            _repository.Agg.DeleteNode(RedPointKey.Play_LEVEL1_HOME);

            Assert.That(_repository.Agg.FindNode(RedPointKey.Play_LEVEL1_HOME), Is.Null);
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_SHOP), Is.EqualTo(1));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1), Is.EqualTo(1));
            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(1));
        }

        [Test]
        public void 清空分支节点_清零整个子树_根与祖先按清空总量准确扣减()
        {
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL2_SHOP);

            _repository.Agg.ClearRedNode(RedPointKey.Play_LEVEL1);

            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1), Is.EqualTo(0));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_HOME), Is.EqualTo(0));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_SHOP), Is.EqualTo(0));
            Assert.That(_repository.Agg.FindNode(RedPointKey.Play_LEVEL1), Is.Null);
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL2_SHOP), Is.EqualTo(1));
            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play), Is.EqualTo(1));
            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(1));
        }

        [Test]
        public void 注册回调_节点已有红点_立即同步回调当前数值并在变化时通知()
        {
            var received = new List<int>();
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);

            _repository.Agg.SetCallback(RedPointKey.Play_LEVEL1, value => received.Add(value));
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP);
            _repository.Agg.DeleteNode(RedPointKey.Play_LEVEL1_HOME);

            CollectionAssert.AreEqual(new[] { 1, 2, 1 }, received);
        }

        [Test]
        public void 注册回调_回调内部动态注销自身_快照遍历安全不抛异常()
        {
            int triggerCount = 0;
            RedPointNode.RedPointChangeDelegate selfRemoving = null;
            selfRemoving = value =>
            {
                triggerCount++;
                if (value >= 1) _repository.Agg.DeleteCallback(RedPointKey.Play_LEVEL1, selfRemoving);
            };

            _repository.Agg.SetCallback(RedPointKey.Play_LEVEL1, selfRemoving);
            Assert.DoesNotThrow(() =>
            {
                _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);
                _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_SHOP);
            });

            // 初始同步回调 1 次 (val=0) + 首次变更触发并注销 1 次 (val=1)，第二次变更不再触发
            Assert.That(triggerCount, Is.EqualTo(2));
        }

        [Test]
        public void 取消回调_注销监听后变更节点_不再触发已注销委托()
        {
            int callCount = 0;
            RedPointNode.RedPointChangeDelegate handler = _ => callCount++;

            _repository.Agg.SetCallback(RedPointKey.Play_LEVEL1, handler);
            _repository.Agg.DeleteCallback(RedPointKey.Play_LEVEL1, handler);
            _repository.Agg.AddNode(RedPointKey.Play_LEVEL1_HOME);

            Assert.That(callCount, Is.EqualTo(1));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void 非法空白键名_添加与删除_安全忽略且不影响根节点(string invalidKey)
        {
            Assert.That(_repository.Agg.AddNode(invalidKey), Is.Null);
            Assert.DoesNotThrow(() => _repository.Agg.DeleteNode(invalidKey));
            Assert.That(_repository.Agg.GetRedPointNum(""), Is.EqualTo(0));
        }

        [Test]
        public void 前后含空格键名_添加与查询_自动修剪后映射到同一节点()
        {
            _repository.Agg.AddNode("  " + RedPointKey.Play_LEVEL1_HOME + "  ");

            Assert.That(_repository.Agg.GetRedPointNum(RedPointKey.Play_LEVEL1_HOME), Is.EqualTo(1));
        }
    }
}

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Yuki.Tests.Framework
{
    [TestFixture]
    [Category("Framework/EventCenter")]
    public sealed class EventCenterTests : TestFixtureBase
    {
        private enum TestEvent
        {
            NoParam,
            WithParam
        }

        private EventCenter _eventCenter;

        [SetUp]
        public void SetUp()
        {
            _eventCenter = new EventCenter();
        }

        [Test]
        public void 无参事件_多监听订阅并触发_按注册顺序全部执行()
        {
            var trace = new List<string>();
            _eventCenter.AddEventListener(TestEvent.NoParam, () => trace.Add("A"));
            _eventCenter.AddEventListener(TestEvent.NoParam, () => trace.Add("B"));

            _eventCenter.EventTrigger(TestEvent.NoParam);

            CollectionAssert.AreEqual(new[] { "A", "B" }, trace);
        }

        [TestCase("Hello")]
        [TestCase("热更测试消息")]
        public void 有参事件_订阅并触发_准确传递载荷数据(string payload)
        {
            string received = null;
            _eventCenter.AddEventListener(TestEvent.WithParam, data =>
            {
                if (data is StringEventData strData) received = strData.Message;
            });

            _eventCenter.EventTrigger(new StringEventData(TestEvent.WithParam, payload));

            Assert.That(received, Is.EqualTo(payload));
        }

        [Test]
        public void 取消监听_移除指定回调_仅保留其余监听者()
        {
            int countA = 0;
            int countB = 0;
            Action listenerA = () => countA++;
            Action listenerB = () => countB++;

            _eventCenter.AddEventListener(TestEvent.NoParam, listenerA);
            _eventCenter.AddEventListener(TestEvent.NoParam, listenerB);
            _eventCenter.RemoveEventListener(TestEvent.NoParam, listenerA);

            _eventCenter.EventTrigger(TestEvent.NoParam);

            Assert.That(countA, Is.EqualTo(0));
            Assert.That(countB, Is.EqualTo(1));
        }

        [Test]
        public void 重复监听同一委托_自动去重_触发时仅执行一次()
        {
            int count = 0;
            Action handler = () => count++;

            _eventCenter.AddEventListener(TestEvent.NoParam, handler);
            _eventCenter.AddEventListener(TestEvent.NoParam, handler);
            _eventCenter.EventTrigger(TestEvent.NoParam);

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void 类型冲突_同一事件混用无参与有参监听_抛出异常()
        {
            _eventCenter.AddEventListener(TestEvent.NoParam, () => { });

            Assert.Throws<InvalidOperationException>(() =>
                _eventCenter.AddEventListener(TestEvent.NoParam, _ => { }));
        }

        [Test]
        public void 清空事件中心_移除全部监听_触发后不执行任何回调()
        {
            int count = 0;
            _eventCenter.AddEventListener(TestEvent.NoParam, () => count++);

            _eventCenter.Clear();
            _eventCenter.EventTrigger(TestEvent.NoParam);

            Assert.That(count, Is.EqualTo(0));
        }
    }
}

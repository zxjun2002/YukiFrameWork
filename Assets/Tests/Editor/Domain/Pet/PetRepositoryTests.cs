using System;
using Domain;
using NUnit.Framework;

namespace Yuki.Tests.Domain.Pet
{
    [TestFixture]
    [Category("Domain/Pet")]
    public sealed class PetRepositoryTests : TestFixtureBase
    {
        private PetRepository _repository;

        [SetUp]
        public void SetUp()
        {
            _repository = new PetRepository();
        }

        [Test]
        public void 初始化_默认执行_创建三只宠物并分配连续唯一编号()
        {
            _repository.Init();

            Assert.That(_repository.Aggs, Is.Not.Null);
            Assert.That(_repository.Aggs.Count, Is.EqualTo(3));
            Assert.That(_repository.Aggs[1].no, Is.EqualTo(11001));
            Assert.That(_repository.Aggs[2].no, Is.EqualTo(11002));
            Assert.That(_repository.Aggs[3].no, Is.EqualTo(11003));
            Assert.That(_repository.Aggs[1].PetInfo_E.Befind, Is.False);
        }

        [Test]
        public void 初始化_重复调用未清空_抛出键重复异常()
        {
            _repository.Init();

            Assert.Throws<ArgumentException>(() => _repository.Init());
        }

        [Test]
        public void 清空后重新初始化_状态重置_可再次正常创建默认宠物()
        {
            _repository.Init();
            _repository.Aggs[1].PetInfo_E.SetNickname("旧昵称");

            _repository.Clear();
            Assert.That(_repository.Aggs.Count, Is.EqualTo(0));

            _repository.Init();
            Assert.That(_repository.Aggs.Count, Is.EqualTo(3));
            Assert.That(_repository.Aggs[1].PetInfo_E.Nickname, Is.Null);
        }

        [TestCase("团子", 2, 5, true, true, 3)]
        [TestCase("Yuki", 0, 1, false, false, 1)]
        public void 宠物实体_更新基础信息与属性_读写一致(
            string nickname, int seatIndex, int catchTime, bool befind, bool praised, int starLevel)
        {
            _repository.Init();
            var pet = _repository.Aggs[1];

            pet.SetNo(99001);
            pet.PetInfo_E.SetNickname(nickname);
            pet.PetInfo_E.SetSeatIndex(seatIndex);
            pet.PetInfo_E.SetCatchTime(catchTime);
            pet.PetInfo_E.SetBefind(befind);
            pet.PetInfo_E.SetPraised(praised);
            pet.PetInfo_E.SetStarLevel(starLevel);
            pet.PetProperty_E.SetProperty(atk: 120, speed: 45, health: 800, defend: 60);

            Assert.That(pet.no, Is.EqualTo(99001));
            Assert.That(pet.PetInfo_E.Nickname, Is.EqualTo(nickname));
            Assert.That(pet.PetInfo_E.SeatIndex, Is.EqualTo(seatIndex));
            Assert.That(pet.PetInfo_E.CatchTime, Is.EqualTo(catchTime));
            Assert.That(pet.PetInfo_E.Befind, Is.EqualTo(befind));
            Assert.That(pet.PetInfo_E.Praised, Is.EqualTo(praised));
            Assert.That(pet.PetInfo_E.StarLevel, Is.EqualTo(starLevel));
            Assert.That(pet.PetProperty_E.Attack, Is.EqualTo(120));
            Assert.That(pet.PetProperty_E.Speed, Is.EqualTo(45));
            Assert.That(pet.PetProperty_E.Health, Is.EqualTo(800));
            Assert.That(pet.PetProperty_E.Defend, Is.EqualTo(60));
        }

        [Test]
        public void 通过IoC容器解析_获取PetRepository单例_可正常初始化与查询()
        {
            var container = CreateDomainIoC();
            var repo = container.GetBean<PetRepository>();

            Assert.That(repo, Is.Not.Null);
            repo.Init();
            Assert.That(repo.Aggs.Count, Is.EqualTo(3));
        }
    }
}

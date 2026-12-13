using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ProducerDataHelperTest
{
    [Test]
    public void FindUniqueByName_PrimaryNameReturnsProducerWithDetails()
    {
        Producer? producer = ProducerDataHelper.FindUniqueByName("闇雲通信");

        Assert.That(producer, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(producer!.Id, Is.EqualTo("p1"));
            Assert.That(producer.Latin, Is.EqualTo("Yamikumo-Communications"));
            Assert.That(producer.Website, Is.Not.Empty);
            Assert.That(producer.Description, Is.Not.Empty);
        });
    }

    [Test]
    public void FindUniqueByName_AliasAndNormalizationReturnSameProducer()
    {
        Producer? producer = ProducerDataHelper.FindUniqueByName(" Ｙａｍｉｔｓｕ ");

        Assert.That(producer?.Id, Is.EqualTo("p1"));
    }

    [Test]
    public void FindUniqueByName_AmbiguousNameReturnsNull()
    {
        Assert.That(ProducerDataHelper.FindUniqueByName("flat"), Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("null")]
    [TestCase("不存在的制作公司")]
    public void FindUniqueByName_InvalidOrMissingNameReturnsNull(string? name)
    {
        Assert.That(ProducerDataHelper.FindUniqueByName(name), Is.Null);
    }

    [Test]
    public void Producer_LegacyConstructorIgnoresNullLiteralNames()
    {
        Producer producer = new("p0", "Name", "null", ["Alias"]);

        Assert.Multiple(() =>
        {
            Assert.That(producer.Names, Is.EqualTo(new[] { "Name", "Alias" }));
            Assert.That(producer.Website, Is.Empty);
            Assert.That(producer.Description, Is.Empty);
        });
    }
}

using System.Collections.ObjectModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.Test.Models;

[TestFixture]
public class GalgameTest
{
    // 验证初始构造的LockableProperty实例（未经过整体替换）修改.Value也会触发GalPropertyChanged
    [Test]
    public void InitialLockableProperty_ValueEdit_RaisesGalPropertyChanged()
    {
        Galgame game = new("测试游戏");
        List<string> changed = new();
        game.GalPropertyChanged += (_, name, _) => changed.Add(name);

        game.Developer.Value = "新开发商";
        game.Engine.Value = "新引擎";

        Assert.That(changed, Is.EqualTo(new[] { nameof(Galgame.Developer), nameof(Galgame.Engine) }));
    }

    // 验证整体替换LockableProperty属性后的绑定行为：替换本身触发GalPropertyChanged，
    // 且旧实例被解绑、新实例已绑定
    [Test]
    public void ReplacedLockableProperty_OldInstanceUnbound_NewInstanceBound()
    {
        Galgame game = new("测试游戏");
        LockableProperty<string> oldDeveloper = game.Developer;
        LockableProperty<string> oldEngine = game.Engine;
        List<string> changed = [];
        game.GalPropertyChanged += (_, name, _) => changed.Add(name);

        game.Developer = "整体替换开发商";
        game.Engine = "整体替换引擎";
        oldDeveloper.Value = "修改旧开发商";
        oldEngine.Value = "修改旧引擎";
        game.Developer.Value = "修改新开发商";
        game.Engine.Value = "修改新引擎";

        Assert.That(changed, Is.EqualTo(new[]
        {
            nameof(Galgame.Developer),
            nameof(Galgame.Engine),
            nameof(Galgame.Developer),
            nameof(Galgame.Engine),
        }));
    }

    [Test]
    public void ReleaseDateReplaced_RaisesGalPropertyChanged_AndRebindsOldAndNewInstances()
    {
        Galgame game = new("测试游戏");
        LockableProperty<DateTime> oldReleaseDate = game.ReleaseDate;
        List<string> changed = [];
        game.GalPropertyChanged += (_, name, _) => changed.Add(name);

        game.ReleaseDate = new DateTime(2024, 5, 1);
        oldReleaseDate.Value = new DateTime(2019, 1, 1);
        game.ReleaseDate.Value = new DateTime(2025, 6, 1);

        Assert.That(changed, Is.EqualTo(new[] { nameof(Galgame.ReleaseDate), nameof(Galgame.ReleaseDate) }));
    }

    [Test]
    public void TagsMutatedOrReplaced_RaisesGalPropertyChanged_AndUnbindsOldContainers()
    {
        Galgame game = new("测试游戏");
        List<string> changed = [];
        game.GalPropertyChanged += (_, name, _) => changed.Add(name);

        // 原地集合变更（PVN同步 / SyncCollection 模式）
        game.Tags.Value!.Add("纯爱");
        game.Tags.Value.Clear();
        game.Tags.Value.SyncCollection(["校园", "日常"]);
        Assert.That(changed.Count(c => c == nameof(Galgame.Tags)), Is.GreaterThanOrEqualTo(3));

        changed.Clear();
        // 替换内部 ObservableCollection，旧集合解绑
        ObservableCollection<string> oldCollection = game.Tags.Value;
        game.Tags.Value = new ObservableCollection<string> { "剧情" };
        oldCollection.Add("旧集合");
        game.Tags.Value.Add("新增");
        Assert.That(changed, Is.EqualTo(new[] { nameof(Galgame.Tags), nameof(Galgame.Tags) }));

        changed.Clear();
        // 整体替换 LockableProperty，旧属性与旧集合均解绑
        LockableProperty<ObservableCollection<string>> oldLockable = game.Tags;
        ObservableCollection<string> oldInnerCollection = game.Tags.Value;
        game.Tags = new ObservableCollection<string> { "奇幻" };
        oldLockable.Value = new ObservableCollection<string> { "无效" };
        oldInnerCollection.Add("无效2");
        game.Tags.Value!.Add("有效");
        Assert.That(changed, Is.EqualTo(new[] { nameof(Galgame.Tags), nameof(Galgame.Tags) }));
    }

    [Test]
    public void ReleaseDate_RaisesPropertyChangedForWrapperAndValue_ForXamlBinding()
    {
        Galgame game = new("测试游戏");
        List<string?> gameProps = [];
        List<string?> valueProps = [];
        game.PropertyChanged += (_, e) => gameProps.Add(e.PropertyName);
        game.ReleaseDate.PropertyChanged += (_, e) => valueProps.Add(e.PropertyName);

        game.ReleaseDate.Value = new DateTime(2024, 5, 20);
        game.ReleaseDate = new DateTime(2025, 1, 1);

        Assert.Multiple(() =>
        {
            Assert.That(valueProps, Does.Contain(nameof(LockableProperty<DateTime>.Value)));
            Assert.That(gameProps, Does.Contain(nameof(Galgame.ReleaseDate)));
        });
    }

    [Test]
    public void AssigningNullLockableProperty_DoesNotThrowInRebind()
    {
        Galgame game = new("测试游戏");
        Assert.DoesNotThrow(() =>
        {
            game.Tags = null!;
            game.ReleaseDate = null!;
            game.Developer = null!;
            game.Engine = null!;
        });
    }
}

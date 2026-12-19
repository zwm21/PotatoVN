using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using LiteDB;
using Newtonsoft.Json;

namespace GalgameManager.Models;

public partial class Category : ObservableObject
{
    public event Action? OnGalgamesChanged;
    [ObservableProperty] private string _name = string.Empty;
    [BsonId] public Guid Id { get; set; } = Guid.NewGuid();
    [BsonIgnore] public List<Galgame> GalgamesX { get; }= new();
    /// <summary>运行时虚拟分类标记，不参与持久化；保证离开虚拟组后的旧引用或浅克隆仍受保护。</summary>
    [JsonIgnore][BsonIgnore] public bool IsVirtual { get; internal set; }
    [JsonIgnore][BsonIgnore] public int GamesCount => GalgamesX.Count;
    [JsonIgnore][BsonIgnore] public string DisplayCountText => $"×{GalgamesX.Count}";
    [ObservableProperty] private string _imagePath = string.Empty;
    /// <summary>外部资料站 ID（下标对应 RssType），可空以兼容历史数据。</summary>
    public string?[]? Ids { get; set; }
    [ObservableProperty] private DateTime _lastPlayed = DateTime.MinValue; // 所有游戏中最后一次玩的时间
    [ObservableProperty] private DateTime _lastClicked = DateTime.MinValue; // 上次点击该分类的时间

    # region LITEDB_MAPPING

    public List<Guid> GalgameIds
    {
        get => GalgamesX.Select(g => g.Uuid).ToList();
        set => _galgameIds = value;
    }
    public List<Guid> GetLoadedGalgameIds() => _galgameIds;
    private List<Guid> _galgameIds = new();

    # endregion

    public bool Belong(Galgame galgame) => GalgamesX.Contains(galgame);

    public Category()
    {
        
    }

    public Category(string name)
    {
        Name = name;
    }

    public string DisplayCount()
    {
        return "×" + GalgamesX.Count;
    }

    public void Add(Galgame galgame)
    {
        if (GalgamesX.Contains(galgame)) return;
        GalgamesX.Add(galgame);
        if (!galgame.Categories.Contains(this)) galgame.Categories.Add(this);
        NotifyGalgamesChanged();
    }

    public void Add(Category category)
    {
        if (category == this) return;
        category.GalgamesX.ForEach(Add);
        NotifyGalgamesChanged();
    }
    
    public void Remove(Galgame galgame)
    {
        if (!GalgamesX.Contains(galgame)) return;
        GalgamesX.Remove(galgame);
        galgame.Categories.Remove(this);
        NotifyGalgamesChanged();
    }

    public void NotifyGalgamesChanged()
    {
        OnPropertyChanged(nameof(GamesCount));
        OnPropertyChanged(nameof(DisplayCountText));
        OnGalgamesChanged?.Invoke();
    }

    public void Delete()
    {
        GalgamesX.ForEach(g => g.Categories.Remove(this));
    }

    public override string ToString()
    {
        return Name;
    }
    
    public void UpdateLastPlayed()
    {
        if (GalgamesX.Count == 0) return;
        LastPlayed = GalgamesX.Max(g => g.LastPlayTime);
    }

    public Category ShallowClone() => (Category)MemberwiseClone();
}
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using Newtonsoft.Json;

namespace GalgameManager.Models;

public partial class GalgameCharacter: ObservableObject
{
    // ReSharper disable once MemberCanBePrivate.Global
    // ReSharper disable once FieldCanBeMadeReadOnly.Global
    public string?[] Ids = new string?[Galgame.PhraserNumber];
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _relation = "";
    [ObservableProperty] private string _previewImagePath = Galgame.DefaultCharacterImagePath;
    [ObservableProperty] private string _imagePath = Galgame.DefaultCharacterImagePath;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private Gender _gender = Gender.Unknown;
    [ObservableProperty] private int? _birthYear;
    [ObservableProperty] private int? _birthMon;
    [ObservableProperty] private int? _birthDay;
    [ObservableProperty] private string? _birthDate;
    [ObservableProperty] private string? _bloodType;
    [ObservableProperty] private string? _height;
    [ObservableProperty] private string? _weight;
    [ObservableProperty] private string? _bWH;
    public List<CharacterActorRef> Actors { get; set; } = [];
    public List<CharacterAppearanceRef> Appearances { get; set; } = [];
    [JsonIgnore] public string? PreviewImageUrl;
    [JsonIgnore] public string? ImageUrl;
}

public class CharacterActorRef
{
    public string Name { get; set; } = string.Empty;
    public string? BangumiId { get; set; }
    public string? VndbId { get; set; }
    public string? ImageUrl { get; set; }
}

public class CharacterAppearanceRef
{
    public string Name { get; set; } = string.Empty;
    public string? NameCn { get; set; }
    public string? Staff { get; set; }
    public string? BangumiId { get; set; }
    public string? VndbId { get; set; }
    public string? ImageUrl { get; set; }
}

public enum Gender
{
    Unknown,
    Male,
    Female
}
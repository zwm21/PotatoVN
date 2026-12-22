using Newtonsoft.Json;

namespace GalgameManager.Helpers.API.Steam;
public class SteamResponseDto<T>
{
    [JsonProperty("response")]
    public required T response { get; set; }
}

public class SteamAccountResponseDto
{
    [JsonProperty("players")]
    public List<SteamAccountDto> players { get; set; } = new List<SteamAccountDto>();
}

public class SteamAccountDto
{
    [JsonProperty("steamid")]
    public string steamId { get; set; } = string.Empty;

    [JsonProperty("communityvisibilitystate")]
    public int communityVisibilityState { get; set; }

    [JsonProperty("profilestate")]
    public int profileState { get; set; }

    [JsonProperty("personaname")]
    public string personaName { get; set; } = string.Empty;

    [JsonProperty("commentpermission")]
    public int commentPermission { get; set; }

    [JsonProperty("profileurl")]
    public string profileUrl { get; set; } = string.Empty;

    [JsonProperty("avatar")]
    public string Avatar { get; set; } = string.Empty;

    [JsonProperty("avatarmedium")]
    public string avatarMedium { get; set; } = string.Empty;

    [JsonProperty("avatarfull")]
    public string avatarFull { get; set; } = string.Empty;

    [JsonProperty("avatarhash")]
    public string avatarHash { get; set; } = string.Empty;

    [JsonProperty("lastlogoff")]
    public int LastLogOff { get; set; }

    [JsonProperty("personastate")]
    public int PersonaState { get; set; }

    [JsonProperty("primaryclanid")]
    public string PrimaryClanId { get; set; } = string.Empty;

    [JsonProperty("timecreated")]
    public int TimeCreated { get; set; }

    [JsonProperty("personastateflags")]
    public int PersonaStateFlags { get; set; }

    [JsonProperty("loccountrycode")]
    public string? LocCountryCode { get; set; }
}
public class SteamGameListResponseDto
{
    [JsonProperty("game_count")]
    public int gameCount { get; set; }

    [JsonProperty("games")]
    public List<SteamGameDto> games { get; set; } = new List<SteamGameDto>();
}
public class SteamGameDto
{
    [JsonProperty("rtime_last_played")]
    public long rtime_last_played;

    [JsonProperty("appid")]
    public int appid { get; set; }

    [JsonProperty("name")]
    public string name { get; set; } = string.Empty;

    [JsonProperty("playtime_2weeks")]
    public int playtime_2weeks { get; set; }

    [JsonProperty("playtime_forever")]
    public int playtime_forever { get; set; }

    [JsonProperty("img_icon_url")] 
    public string img_icon_url { get; set; } = string.Empty;
}

namespace GalgameManager.Helpers.API.Bgm;

public class RelatedSubjectDto
{
    public int id { get; set; }
    public int type { get; set; }
    public string name { get; set; } = string.Empty;
    public string name_cn { get; set; } = string.Empty;
    public ImgDto? images { get; set; }
    public string relation { get; set; } = string.Empty;
}

public class CharacterSubjectDto
{
    public int id { get; set; }
    public int type { get; set; }
    public string name { get; set; } = string.Empty;
    public string name_cn { get; set; } = string.Empty;
    public string staff { get; set; } = string.Empty;
    public string? image { get; set; }
}

public class PersonCharacterDto
{
    public int id { get; set; }
    public int type { get; set; }
    public string name { get; set; } = string.Empty;
    public string staff { get; set; } = string.Empty;
    public int subject_id { get; set; }
    public int subject_type { get; set; }
    public string subject_name { get; set; } = string.Empty;
    public string subject_name_cn { get; set; } = string.Empty;
    public ImgDto? images { get; set; }
}

public class PersonSubjectDto
{
    public int id { get; set; }
    public int type { get; set; }
    public string name { get; set; } = string.Empty;
    public string name_cn { get; set; } = string.Empty;
    public string staff { get; set; } = string.Empty;
    public string? image { get; set; }
}

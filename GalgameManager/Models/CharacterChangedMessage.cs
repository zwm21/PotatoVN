using CommunityToolkit.Mvvm.Messaging.Messages;

namespace GalgameManager.Models;

/// <summary>角色信息被就地修改并保存后广播，供缓存页面（如角色页）按需刷新聚合结果。</summary>
public sealed class CharacterChangedMessage(GalgameCharacter character) : ValueChangedMessage<GalgameCharacter>(character);

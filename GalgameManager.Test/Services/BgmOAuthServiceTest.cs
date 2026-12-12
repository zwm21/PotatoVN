using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class BgmOAuthServiceTest : ServiceTestBase
{
    [Test]
    public async Task RefreshAccountAsync_WithoutRefreshToken_NotifiesUser()
    {
        await Settings.SaveSettingAsync(KeyValues.BangumiAccount, new BgmAccount
        {
            BangumiAccessToken = "legacy-access-token"
        });
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Urls:PotatoVNOfficialServer"] = "https://example.com"
        }).Build();
        BgmOAuthService service = new(Settings, InfoService.Object, config);

        bool result = await service.RefreshAccountAsync();

        Assert.That(result, Is.False);
        InfoService.Verify(x => x.Event(
            EventType.BgmOAuthEvent,
            InfoBarSeverity.Warning,
            "BgmOAuthService_RefreshTokenMissing".GetLocalized(),
            null,
            null,
            null,
            null), Times.Once);
    }
}

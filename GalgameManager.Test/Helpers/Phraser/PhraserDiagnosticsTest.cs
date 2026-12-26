using System.Net;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers.API;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using Microsoft.UI.Xaml.Controls;
using Moq;
using Newtonsoft.Json;
using Refit;

namespace GalgameManager.Test.Helpers.Phraser;

[TestFixture]
public class PhraserDiagnosticsTest
{
    [Test]
    public async Task BgmPhraser_GetGalgameInfo_ApiException_LogsStatusWithoutToken()
    {
        const string token = "secret-token";
        Mock<IBgmApi> api = new();
        api.Setup(x => x.GetGameAsync(It.IsAny<int>()))
            .ThrowsAsync(await CreateApiException(HttpStatusCode.InternalServerError));
        Mock<IInfoService> infoService = new();
        BgmPhraser phraser = new(new BgmPhraserData(token), api.Object, infoService.Object);
        Galgame input = new("测试游戏") { Ids = { [(int)RssType.Bangumi] = "123" } };

        Galgame? result = await phraser.GetGalgameInfo(input);

        Assert.That(result, Is.Null);
        infoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains("500") && message.Contains("InternalServerError") && !message.Contains(token))),
            Times.Once);
    }

    [Test]
    public async Task BgmPhraser_GetGalgameInfo_DeserializationException_LogsType()
    {
        Mock<IBgmApi> api = new();
        api.Setup(x => x.GetGameAsync(It.IsAny<int>()))
            .ThrowsAsync(new JsonException("bad json"));
        Mock<IInfoService> infoService = new();
        BgmPhraser phraser = new(new BgmPhraserData(), api.Object, infoService.Object);
        Galgame input = new("测试游戏") { Ids = { [(int)RssType.Bangumi] = "456" } };

        Galgame? result = await phraser.GetGalgameInfo(input);

        Assert.That(result, Is.Null);
        infoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains(nameof(JsonException)) && message.Contains("bad json"))), Times.Once);
    }

    [Test]
    public async Task VndbPhraser_GetGalgameInfo_NetworkException_LogsDiagnostic()
    {
        Mock<IVndbApi> api = new();
        api.Setup(x => x.GetVisualNovelAsync(It.IsAny<VndbQuery>()))
            .ThrowsAsync(new HttpRequestException("network down"));
        Mock<IInfoService> infoService = new();
        VndbPhraser phraser = new(api.Object, infoService.Object);
        Galgame input = new("测试游戏") { Ids = { [(int)RssType.Vndb] = "v1" } };

        Galgame? result = await phraser.GetGalgameInfo(input);

        Assert.That(result, Is.Null);
        infoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains(nameof(HttpRequestException)) && message.Contains("network down"))), Times.AtLeastOnce);
    }

    [Test]
    public async Task VndbPhraser_GetGalgameInfo_DeserializationException_LogsDiagnostic()
    {
        Mock<IVndbApi> api = new();
        api.Setup(x => x.GetVisualNovelAsync(It.IsAny<VndbQuery>()))
            .ThrowsAsync(new JsonException("bad vndb json"));
        Mock<IInfoService> infoService = new();
        VndbPhraser phraser = new(api.Object, infoService.Object);
        Galgame input = new("测试游戏") { Ids = { [(int)RssType.Vndb] = "v2" } };

        Galgame? result = await phraser.GetGalgameInfo(input);

        Assert.That(result, Is.Null);
        infoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains(nameof(JsonException)) && message.Contains("bad vndb json"))), Times.AtLeastOnce);
    }

    [Test]
    public void Describe_TimeoutAndApiException_IncludesDiagnosticFields()
    {
        ApiException api = CreateApiException(HttpStatusCode.BadGateway).GetAwaiter().GetResult();

        Assert.Multiple(() =>
        {
            Assert.That(PhraserDiagnostics.Describe(new TimeoutException("slow")),
                Does.Contain("Timeout").And.Contain("slow"));
            Assert.That(PhraserDiagnostics.Describe(api),
                Does.Contain("502").And.Contain(nameof(HttpStatusCode.BadGateway)));
        });
    }

    private static async Task<ApiException> CreateApiException(HttpStatusCode statusCode)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "https://example.invalid/v0/subjects/1");
        using HttpResponseMessage response = new(statusCode);
        return await ApiException.Create(request, HttpMethod.Get, response, new RefitSettings(), null);
    }
}

using System.Net;
using System.Text;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ExternalCoverCacheTest
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"pvn-cover-cache-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Test]
    public void BuildCoverUrlCandidates_AppendsOriginalWhenResizeSegmentPresent()
    {
        IReadOnlyList<string> resized = ExternalCoverCache.BuildCoverUrlCandidates(
            "https://lain.bgm.tv/r/400/pic/cover/l/16/fc/3306_Z56g5.jpg");
        IReadOnlyList<string> original = ExternalCoverCache.BuildCoverUrlCandidates(
            "https://lain.bgm.tv/pic/cover/l/16/fc/3306_Z56g5.jpg");

        Assert.Multiple(() =>
        {
            Assert.That(resized, Is.EqualTo(new[]
            {
                "https://lain.bgm.tv/r/400/pic/cover/l/16/fc/3306_Z56g5.jpg",
                "https://lain.bgm.tv/pic/cover/l/16/fc/3306_Z56g5.jpg",
            }));
            Assert.That(original, Is.EqualTo(new[]
            {
                "https://lain.bgm.tv/pic/cover/l/16/fc/3306_Z56g5.jpg",
            }));
        });
    }

    [Test]
    public void DetectImageExtension_RecognizesMagicBytesAndRejectsHtml()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ExternalCoverCache.DetectImageExtension([0xFF, 0xD8, 0xFF, 0xE0]), Is.EqualTo(".jpg"));
            Assert.That(ExternalCoverCache.DetectImageExtension([0x89, 0x50, 0x4E, 0x47, 0x0D]), Is.EqualTo(".png"));
            Assert.That(ExternalCoverCache.DetectImageExtension([0x47, 0x49, 0x46, 0x38]), Is.EqualTo(".gif"));
            Assert.That(ExternalCoverCache.DetectImageExtension("RIFF\x00\x00\x00\x00WEBP"u8), Is.EqualTo(".webp"));
            Assert.That(ExternalCoverCache.DetectImageExtension([0x42, 0x4D, 0x00]), Is.EqualTo(".bmp"));
            Assert.That(ExternalCoverCache.DetectImageExtension("<html>404</html>"u8), Is.Null);
        });
    }

    [Test]
    public async Task DownloadAndCacheAsync_FallsBackToOriginalAndReusesDiskCache()
    {
        byte[] jpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
        int callCount = 0;
        using HttpClient client = new(new StubHandler(request =>
        {
            callCount++;
            if (request.RequestUri!.AbsoluteUri.Contains("/r/400/", StringComparison.Ordinal))
                throw new HttpRequestException("Simulated TLS EOF");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(jpegBytes),
            };
        }));

        IReadOnlyList<string> candidates = ExternalCoverCache.BuildCoverUrlCandidates(
            "https://lain.bgm.tv/r/400/pic/cover/l/16/fc/3306_Z56g5.jpg");

        string? firstPath = await ExternalCoverCache.DownloadAndCacheAsync(3306, candidates, client, _tempDir);
        int countAfterFirst = callCount;
        string? secondPath = await ExternalCoverCache.DownloadAndCacheAsync(3306, candidates, client, _tempDir);

        Assert.Multiple(() =>
        {
            Assert.That(firstPath, Is.Not.Null);
            Assert.That(File.Exists(firstPath), Is.True);
            Assert.That(Path.GetFileName(firstPath), Is.EqualTo("bgm_3306.jpg"));
            Assert.That(File.ReadAllBytes(firstPath!), Is.EqualTo(jpegBytes));
            Assert.That(secondPath, Is.EqualTo(firstPath));
            Assert.That(callCount, Is.EqualTo(countAfterFirst));
            Assert.That(countAfterFirst, Is.EqualTo(3)); // 2 failed resize attempts + 1 original hit
        });
    }

    [Test]
    public async Task DownloadAndCacheAsync_RejectsHtmlAndForceOverwritePreservesExistingOnFailure()
    {
        byte[] jpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02];
        bool failNext = false;
        using HttpClient client = new(new StubHandler(request =>
        {
            if (failNext)
                throw new HttpRequestException("Network down");
            if (request.RequestUri!.AbsoluteUri.Contains("html", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html>blocked</html>", Encoding.UTF8, "text/html"),
                };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(jpegBytes),
            };
        }));

        string? htmlResult = await ExternalCoverCache.DownloadAndCacheAsync(
            999, ["https://example.com/html.jpg"], client, _tempDir);
        string? validPath = await ExternalCoverCache.DownloadAndCacheAsync(
            1000, ["https://example.com/good.jpg"], client, _tempDir);

        failNext = true;
        string? reloadResult = await ExternalCoverCache.DownloadAndCacheAsync(
            1000, ["https://example.com/good.jpg"], client, _tempDir, forceOverwrite: true);

        Assert.Multiple(() =>
        {
            Assert.That(htmlResult, Is.Null);
            Assert.That(ExternalCoverCache.TryGetCachedPath(_tempDir, 999), Is.Null);
            Assert.That(validPath, Is.Not.Null);
            Assert.That(reloadResult, Is.Null);
            Assert.That(File.Exists(validPath), Is.True);
            Assert.That(File.ReadAllBytes(validPath!), Is.EqualTo(jpegBytes));
            Assert.That(Directory.GetFiles(_tempDir, "*.tmp"), Is.Empty);
        });
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(responder(request));
    }
}

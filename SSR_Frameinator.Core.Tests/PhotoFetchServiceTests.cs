using System.Net;
using System.Text;
using SSR_Frameinator.Core.Services;
using SSR_Frameinator.Core.Tests.Fakes;

namespace SSR_Frameinator.Core.Tests;

public class PhotoFetchServiceTests
{
    private const string Id = "aaaaaaaa-0000-4000-8000-000000000001";

    [Fact]
    public async Task Uses_the_local_date_even_when_the_utc_date_would_differ()
    {
        // Immich encodes local wall-clock time as if it were UTC: 23:30 on the 14th stays the 14th.
        var immich = Answering("""{"localDateTime":"2025-07-14T23:30:00.000Z","exifInfo":{"dateTimeOriginal":"2025-07-15T03:30:00.000Z"}}""");

        var result = await immich.GetAssetInfoAsync(Id);

        Assert.Equal(new DateTime(2025, 7, 14, 23, 30, 0), result.Data?.TakenAt);
    }

    [Fact]
    public async Task Falls_back_to_the_file_date_when_there_is_no_local_date()
    {
        var immich = Answering("""{"fileCreatedAt":"2024-01-02T10:00:00.000Z","exifInfo":{"city":"Asheville"}}""");

        var result = await immich.GetAssetInfoAsync(Id);

        Assert.Equal(new DateTime(2024, 1, 2, 10, 0, 0), result.Data?.TakenAt);
        Assert.Equal("Asheville", result.Data?.City);
    }

    [Fact]
    public async Task Search_follows_the_cursor_and_leaves_out_unset_filters()
    {
        var bodies = new List<string>();
        var handler = new StubHandler(request =>
        {
            var body = request.Content!.ReadAsStringAsync().Result;
            bodies.Add(body);
            return Json(body.Contains("\"cursor\"")
                ? """{"assets":{"items":[{"id":"b"}],"nextCursor":null}}"""
                : """{"assets":{"items":[{"id":"a"}],"nextCursor":"page2"}}""");
        });
        var immich = new PhotoFetchService(Client(handler));

        var result = await immich.SearchImageIdsAsync([]);

        Assert.Equal(["a", "b"], result.Data);
        Assert.DoesNotContain("albumIds", bodies[0]);   // null would get a 400 from Immich
        Assert.Contains("\"eq\":\"IMAGE\"", bodies[0]);
        Assert.Contains("\"cursor\":\"page2\"", bodies[1]);
    }

    [Fact]
    public async Task A_rejected_key_says_so_when_loading_albums()
    {
        var immich = new PhotoFetchService(Client(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized))));

        var result = await immich.GetAlbumsAsync();

        Assert.False(result.Success);
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.Contains("API key", result.Message);
    }

    [Fact]
    public async Task An_unreachable_server_is_status_0_not_an_exception()
    {
        var immich = new PhotoFetchService(Client(new StubHandler(_ => throw new HttpRequestException("connection refused"))));

        var result = await immich.GetAssetInfoAsync(Id);

        Assert.False(result.Success);
        Assert.Equal((HttpStatusCode)0, result.StatusCode);
    }

    private static PhotoFetchService Answering(string json) => new(Client(new StubHandler(_ => Json(json))));

    private static HttpClient Client(HttpMessageHandler handler) => new(handler) { BaseAddress = new Uri("http://immich.local/") };

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

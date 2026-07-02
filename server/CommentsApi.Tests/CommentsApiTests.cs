using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CommentsApi.Tests;

public class CommentsApiTests : IDisposable
{
    private static readonly Guid Alice = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Bob = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly ApiTestFactory _factory = new();
    private readonly HttpClient _client;

    public CommentsApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<CommentDto> Post(string name, string content, Guid token, Guid? parentId = null)
    {
        var res = await PostRaw(name, content, token, parentId);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<CommentDto>())!;
    }

    private Task<HttpResponseMessage> PostRaw(string? name, string? content, Guid? token, Guid? parentId = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/comments")
        {
            Content = JsonContent.Create(new { authorName = name, content, parentId }),
        };
        if (token is not null) req.Headers.Add("X-Author-Token", token.ToString());
        return _client.SendAsync(req);
    }

    private async Task<CommentsResponse> Get(Guid? token = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/comments");
        if (token is not null) req.Headers.Add("X-Author-Token", token.ToString());
        var res = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<CommentsResponse>())!;
    }

    private Task<HttpResponseMessage> Put(Guid id, string content, Guid token)
    {
        var req = new HttpRequestMessage(HttpMethod.Put, $"/api/comments/{id}")
        {
            Content = JsonContent.Create(new { content }),
        };
        req.Headers.Add("X-Author-Token", token.ToString());
        return _client.SendAsync(req);
    }

    private Task<HttpResponseMessage> Delete(Guid id, Guid token)
    {
        var req = new HttpRequestMessage(HttpMethod.Delete, $"/api/comments/{id}");
        req.Headers.Add("X-Author-Token", token.ToString());
        return _client.SendAsync(req);
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage res)
    {
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("code").GetString();
    }

    [Fact]
    public async Task Post_ValidComment_ReturnsCreatedDtoMarkedMine()
    {
        var dto = await Post("Alice", "First!", Alice);
        Assert.Equal("Alice", dto.AuthorName);
        Assert.Equal("First!", dto.Content);
        Assert.True(dto.IsMine);
        Assert.False(dto.IsDeleted);
    }

    [Fact]
    public async Task Get_ReturnsTopLevelNewestFirst()
    {
        await Post("Alice", "older", Alice);
        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await Post("Bob", "newer", Bob);

        var list = (await Get()).Comments;
        Assert.Equal(2, list.Count);
        Assert.Equal("newer", list[0].Content);
        Assert.Equal("older", list[1].Content);
    }

    [Fact]
    public async Task Get_RepliesAppearUnderParentOldestFirst()
    {
        var root = await Post("Alice", "root", Alice);
        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await Post("Bob", "first reply", Bob, root.Id);
        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await Post("Alice", "second reply", Alice, root.Id);

        var list = (await Get()).Comments;
        Assert.Single(list);
        Assert.Equal(2, list[0].Replies!.Count);
        Assert.Equal("first reply", list[0].Replies![0].Content);
        Assert.Equal("second reply", list[0].Replies![1].Content);
    }

    [Fact]
    public async Task Post_ReplyToReply_Returns400()
    {
        var root = await Post("Alice", "root", Alice);
        var reply = await Post("Bob", "reply", Bob, root.Id);
        var res = await PostRaw("Alice", "reply to reply", Alice, reply.Id);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("validation", await ErrorCode(res));
    }

    [Fact]
    public async Task Post_ReplyToMissingParent_Returns400()
    {
        var res = await PostRaw("Alice", "orphan", Alice, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Post_EmptyContent_Returns400(string content)
    {
        var res = await PostRaw("Alice", content, Alice);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("validation", await ErrorCode(res));
    }

    [Fact]
    public async Task Post_ContentAt1000Chars_Returns400()
    {
        var res = await PostRaw("Alice", new string('x', 1000), Alice);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Post_MissingToken_Returns400()
    {
        var res = await PostRaw("Alice", "hello", token: null);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Get_NeverSerializesAuthorToken()
    {
        await Post("Alice", "secret ownership", Alice);
        var raw = await _client.GetStringAsync("/api/comments");
        Assert.DoesNotContain("authorToken", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Alice.ToString(), raw);
    }

    [Fact]
    public async Task Get_MarksOnlyViewersCommentsAsMine()
    {
        await Post("Alice", "mine", Alice);
        var asAlice = (await Get(Alice)).Comments;
        var asBob = (await Get(Bob)).Comments;
        var anonymous = (await Get()).Comments;
        Assert.True(asAlice[0].IsMine);
        Assert.False(asBob[0].IsMine);
        Assert.False(anonymous[0].IsMine);
    }

    [Fact]
    public async Task Get_SerializesTimestampsWithUtcSuffix()
    {
        await Post("Alice", "utc check", Alice);
        var raw = await _client.GetStringAsync("/api/comments");
        Assert.Contains("\"createdUtc\":\"2026-07-02T12:00:00Z\"", raw);
    }

    [Fact]
    public async Task Put_WithinWindow_UpdatesContentAndMarksEdited()
    {
        var c = await Post("Alice", "tpyo", Alice);
        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var res = await Put(c.Id, "typo fixed", Alice);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var listed = (await Get(Alice)).Comments[0];
        Assert.Equal("typo fixed", listed.Content);
        Assert.NotNull(listed.EditedUtc);
    }

    [Fact]
    public async Task Put_AtExactlyFiveMinutes_Succeeds()
    {
        var c = await Post("Alice", "boundary", Alice);
        _factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var res = await Put(c.Id, "still allowed", Alice);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Put_AfterWindow_Returns403WindowExpired()
    {
        var c = await Post("Alice", "too late", Alice);
        _factory.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var res = await Put(c.Id, "nope", Alice);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("window_expired", await ErrorCode(res));
    }

    [Fact]
    public async Task Put_WrongToken_Returns403NotOwner()
    {
        var c = await Post("Alice", "hers", Alice);
        var res = await Put(c.Id, "hijack", Bob);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("not_owner", await ErrorCode(res));
    }

    [Fact]
    public async Task Put_UnknownId_Returns404()
    {
        var res = await Put(Guid.NewGuid(), "ghost", Alice);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Put_EmptyContent_Returns400()
    {
        var c = await Post("Alice", "valid", Alice);
        var res = await Put(c.Id, "   ", Alice);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Delete_WithoutReplies_RemovesCommentEntirely()
    {
        var c = await Post("Alice", "gone soon", Alice);
        var res = await Delete(c.Id, Alice);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Empty((await Get()).Comments);
    }

    [Fact]
    public async Task Delete_WithReplies_LeavesPlaceholderAndKeepsReplies()
    {
        var root = await Post("Alice", "parent", Alice);
        await Post("Bob", "child", Bob, root.Id);
        var res = await Delete(root.Id, Alice);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);

        var listed = (await Get()).Comments;
        Assert.Single(listed);
        Assert.True(listed[0].IsDeleted);
        Assert.Equal("", listed[0].AuthorName);
        Assert.Equal("", listed[0].Content);
        Assert.Single(listed[0].Replies!);
        Assert.Equal("child", listed[0].Replies![0].Content);
    }

    [Fact]
    public async Task Delete_AfterWindow_Returns403WindowExpired()
    {
        var c = await Post("Alice", "expired", Alice);
        _factory.Clock.Advance(TimeSpan.FromMinutes(6));
        var res = await Delete(c.Id, Alice);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("window_expired", await ErrorCode(res));
    }

    [Fact]
    public async Task Delete_WrongToken_Returns403NotOwner()
    {
        var c = await Post("Alice", "hers", Alice);
        var res = await Delete(c.Id, Bob);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("not_owner", await ErrorCode(res));
    }

    [Fact]
    public async Task Post_ReplyToSoftDeletedParent_Returns400()
    {
        var root = await Post("Alice", "parent", Alice);
        await Post("Bob", "child", Bob, root.Id);
        await Delete(root.Id, Alice);
        var res = await PostRaw("Bob", "late reply", Bob, root.Id);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("validation", await ErrorCode(res));
    }

    [Fact]
    public async Task Delete_Reply_RemovesItFromThread()
    {
        var root = await Post("Alice", "parent", Alice);
        var reply = await Post("Bob", "child", Bob, root.Id);
        var res = await Delete(reply.Id, Bob);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);

        var listed = (await Get()).Comments;
        Assert.Single(listed);
        Assert.False(listed[0].IsDeleted);
        Assert.Empty(listed[0].Replies!);
    }

    [Fact]
    public async Task Stream_EmitsChangedEventWhenCommentPosted()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/comments/stream");
        var res = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType!.MediaType);

        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(cts.Token));
        await Post("Alice", "trigger the stream", Alice);

        var sawChanged = false;
        while (await reader.ReadLineAsync(cts.Token) is string line)
        {
            if (line == "event: changed") { sawChanged = true; break; }
        }
        Assert.True(sawChanged);
    }

    [Fact]
    public async Task Put_SoftDeletedComment_Returns404()
    {
        var root = await Post("Alice", "parent", Alice);
        await Post("Bob", "child", Bob, root.Id);
        await Delete(root.Id, Alice);
        var res = await Put(root.Id, "resurrect", Alice);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}

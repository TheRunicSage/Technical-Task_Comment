# Comment Section Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Embeddable blog comment section — React client, ASP.NET Core minimal API, SQLite — with a server-enforced (and client-mirrored) 5-minute edit/delete window.

**Architecture:** `server/` holds a minimal API (`CommentsApi`) with one `Comments` table via EF Core/SQLite and an xUnit test project driving all backend work test-first. `client/` is a Vite React TS app that talks to the API through a dev proxy. Spec: `docs/superpowers/specs/2026-07-02-comment-feature-design.md`.

**Tech Stack:** .NET 10 minimal API, EF Core (Sqlite), xUnit, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Extensions.TimeProvider.Testing` (FakeTimeProvider), Vite + React 19 + TypeScript, plain CSS.

## Global Constraints

- **This machine only:** the .NET SDK is user-scope. Every new PowerShell session that runs `dotnet` must first run: `$env:Path = "$env:LocalAppData\Microsoft\dotnet;$env:Path"`
- Target framework `net10.0`; add packages unpinned (latest stable).
- The 5-minute window constant lives ONLY in `CommentRules.EditWindow` (server) and `EDIT_WINDOW_MS` in `client/src/time.ts` (client mirror). Window check: `now <= createdUtc + 5min` (boundary inclusive).
- Content: trimmed, non-empty, ≤1000 chars. Name: trimmed, non-empty, ≤100 chars.
- Errors: problem+json with extension `code` ∈ `validation | not_found | not_owner | window_expired`. JSON is camelCase (framework default — never configure it).
- Ownership: `X-Author-Token` header (GUID). Never serialized in any response; GET uses it only to compute `isMine`.
- No comments in code unless the WHY is non-obvious. No dependencies beyond those listed above.
- Commits: `git commit -m "<type>: <subject>" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"` — run from repo root `C:\Users\ZnD\Desktop\Task`.

---

### Task 1: Backend scaffold

**Files:**
- Create: `server/Comments.sln`, `server/CommentsApi/` (template), `server/CommentsApi.Tests/` (template)
- Modify: `server/CommentsApi/Properties/launchSettings.json`

**Interfaces:**
- Consumes: nothing
- Produces: solution that builds; API project referenced by test project; app URL fixed at `http://localhost:5080`

- [ ] **Step 1: Scaffold projects** (from repo root)

```powershell
$env:Path = "$env:LocalAppData\Microsoft\dotnet;$env:Path"
mkdir server; cd server
dotnet new sln -n Comments
dotnet new web -o CommentsApi
dotnet new xunit -o CommentsApi.Tests
dotnet sln add CommentsApi CommentsApi.Tests
dotnet add CommentsApi package Microsoft.EntityFrameworkCore.Sqlite
dotnet add CommentsApi.Tests package Microsoft.AspNetCore.Mvc.Testing
dotnet add CommentsApi.Tests package Microsoft.Extensions.TimeProvider.Testing
dotnet add CommentsApi.Tests reference CommentsApi
```

- [ ] **Step 2: Fix the port** — overwrite `server/CommentsApi/Properties/launchSettings.json`:

```json
{
  "$schema": "https://json.schemastore.org/launchsettings.json",
  "profiles": {
    "http": {
      "commandName": "Project",
      "dotnetRunMessages": true,
      "launchBrowser": false,
      "applicationUrl": "http://localhost:5080",
      "environmentVariables": { "ASPNETCORE_ENVIRONMENT": "Development" }
    }
  }
}
```

- [ ] **Step 3: Verify build**

Run (in `server/`): `dotnet build`
Expected: `Build succeeded` with 0 errors.

- [ ] **Step 4: Commit**

```bash
git add server
git commit -m "chore: scaffold API and test projects" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 2: Domain rules (TDD)

**Files:**
- Create: `server/CommentsApi/CommentRules.cs`
- Create: `server/CommentsApi.Tests/CommentRulesTests.cs`
- Delete: `server/CommentsApi.Tests/UnitTest1.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `CommentRules.EditWindow` (TimeSpan), `MaxContentLength=1000`, `MaxNameLength=100`, `bool CanModify(DateTime createdUtc, DateTime nowUtc)`, `string? NormalizeContent(string? raw, out string content)`, `string? NormalizeName(string? raw, out string name)` — normalize methods return an error message or null; the `out` param is the trimmed value.

- [ ] **Step 1: Write the failing tests** — `server/CommentsApi.Tests/CommentRulesTests.cs` (delete `UnitTest1.cs`):

```csharp
using CommentsApi;

namespace CommentsApi.Tests;

public class CommentRulesTests
{
    private static readonly DateTime Created = new(2026, 7, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CanModify_JustInsideWindow_IsTrue()
        => Assert.True(CommentRules.CanModify(Created, Created.AddMinutes(5).AddSeconds(-1)));

    [Fact]
    public void CanModify_ExactlyAtBoundary_IsTrue()
        => Assert.True(CommentRules.CanModify(Created, Created.AddMinutes(5)));

    [Fact]
    public void CanModify_JustPastWindow_IsFalse()
        => Assert.False(CommentRules.CanModify(Created, Created.AddMinutes(5).AddMilliseconds(1)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeContent_Empty_ReturnsError(string? raw)
        => Assert.NotNull(CommentRules.NormalizeContent(raw, out _));

    [Fact]
    public void NormalizeContent_Exactly1000Chars_IsValid()
    {
        Assert.Null(CommentRules.NormalizeContent(new string('a', 1000), out var content));
        Assert.Equal(1000, content.Length);
    }

    [Fact]
    public void NormalizeContent_1001Chars_ReturnsError()
        => Assert.NotNull(CommentRules.NormalizeContent(new string('a', 1001), out _));

    [Fact]
    public void NormalizeContent_TrimsWhitespace()
    {
        Assert.Null(CommentRules.NormalizeContent("  hello  ", out var content));
        Assert.Equal("hello", content);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeName_Empty_ReturnsError(string? raw)
        => Assert.NotNull(CommentRules.NormalizeName(raw, out _));

    [Fact]
    public void NormalizeName_Exactly100Chars_IsValid()
        => Assert.Null(CommentRules.NormalizeName(new string('n', 100), out _));

    [Fact]
    public void NormalizeName_101Chars_ReturnsError()
        => Assert.NotNull(CommentRules.NormalizeName(new string('n', 101), out _));

    [Fact]
    public void NormalizeName_TrimsWhitespace()
    {
        Assert.Null(CommentRules.NormalizeName(" Ada ", out var name));
        Assert.Equal("Ada", name);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run (in `server/`): `dotnet test`
Expected: compile error `CS0103`/`CS0246` — `CommentRules` does not exist. That is the red state.

- [ ] **Step 3: Implement** — `server/CommentsApi/CommentRules.cs`:

```csharp
namespace CommentsApi;

public static class CommentRules
{
    public static readonly TimeSpan EditWindow = TimeSpan.FromMinutes(5);
    public const int MaxContentLength = 1000;
    public const int MaxNameLength = 100;

    public static bool CanModify(DateTime createdUtc, DateTime nowUtc)
        => nowUtc <= createdUtc + EditWindow;

    public static string? NormalizeContent(string? raw, out string content)
    {
        content = (raw ?? "").Trim();
        if (content.Length == 0) return "Comment must not be empty.";
        if (content.Length > MaxContentLength) return $"Comment must be at most {MaxContentLength} characters.";
        return null;
    }

    public static string? NormalizeName(string? raw, out string name)
    {
        name = (raw ?? "").Trim();
        if (name.Length == 0) return "Name must not be empty.";
        if (name.Length > MaxNameLength) return $"Name must be at most {MaxNameLength} characters.";
        return null;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run (in `server/`): `dotnet test`
Expected: PASS — 15 tests, 0 failures.

- [ ] **Step 5: Commit**

```bash
git add server
git commit -m "feat: comment domain rules with edit window and validation" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 3: Data layer + GET/POST endpoints (integration-tested)

**Files:**
- Create: `server/CommentsApi/Comment.cs`, `server/CommentsApi/CommentsDb.cs`, `server/CommentsApi/Dtos.cs`, `server/CommentsApi/CommentEndpoints.cs`
- Modify: `server/CommentsApi/Program.cs` (replace template content)
- Create: `server/CommentsApi.Tests/ApiTestFactory.cs`, `server/CommentsApi.Tests/CommentsApiTests.cs`

**Interfaces:**
- Consumes: `CommentRules` (Task 2)
- Produces: entity `Comment { Guid Id, Guid? ParentId, string AuthorName, string Content, Guid AuthorToken, DateTime CreatedUtc, DateTime? EditedUtc, bool IsDeleted }`; `CommentsDb.Comments`; DTOs `CommentDto(Guid Id, string AuthorName, string Content, DateTime CreatedUtc, DateTime? EditedUtc, bool IsDeleted, bool IsMine, List<CommentDto>? Replies)`, `CommentsResponse(DateTime ServerNowUtc, List<CommentDto> Comments)`, `CreateCommentRequest(string? AuthorName, string? Content, Guid? ParentId)`, `UpdateCommentRequest(string? Content)`; endpoints `GET/POST /api/comments`; test infra `ApiTestFactory` exposing `FakeTimeProvider Clock` (start 2026-07-02T12:00:00Z) and test helpers `Post/PostRaw/Get/Put/Delete/ErrorCode` used by Task 4.

- [ ] **Step 1: Entity** — `server/CommentsApi/Comment.cs`:

```csharp
namespace CommentsApi;

public class Comment
{
    public Guid Id { get; set; }
    public Guid? ParentId { get; set; }
    public string AuthorName { get; set; } = "";
    public string Content { get; set; } = "";
    public Guid AuthorToken { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? EditedUtc { get; set; }
    public bool IsDeleted { get; set; }
}
```

- [ ] **Step 2: DbContext** — `server/CommentsApi/CommentsDb.cs`. The value converters are load-bearing: SQLite round-trips `DateTime` with `Kind=Unspecified`, which would serialize without the `Z` suffix and make browsers parse timestamps as local time.

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CommentsApi;

public class CommentsDb(DbContextOptions<CommentsDb> options) : DbContext(options)
{
    public DbSet<Comment> Comments => Set<Comment>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var utc = new ValueConverter<DateTime, DateTime>(
            v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var utcNullable = new ValueConverter<DateTime?, DateTime?>(
            v => v, v => v == null ? v : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc));

        b.Entity<Comment>(e =>
        {
            e.Property(c => c.AuthorName).HasMaxLength(CommentRules.MaxNameLength);
            e.Property(c => c.Content).HasMaxLength(CommentRules.MaxContentLength);
            e.Property(c => c.CreatedUtc).HasConversion(utc);
            e.Property(c => c.EditedUtc).HasConversion(utcNullable);
            e.HasIndex(c => new { c.ParentId, c.CreatedUtc });
        });
    }
}
```

- [ ] **Step 3: DTOs** — `server/CommentsApi/Dtos.cs`:

```csharp
namespace CommentsApi;

public record CreateCommentRequest(string? AuthorName, string? Content, Guid? ParentId);
public record UpdateCommentRequest(string? Content);

public record CommentDto(
    Guid Id,
    string AuthorName,
    string Content,
    DateTime CreatedUtc,
    DateTime? EditedUtc,
    bool IsDeleted,
    bool IsMine,
    List<CommentDto>? Replies);

public record CommentsResponse(DateTime ServerNowUtc, List<CommentDto> Comments);
```

- [ ] **Step 4: Endpoints (GET + POST only in this task)** — `server/CommentsApi/CommentEndpoints.cs`:

```csharp
using Microsoft.EntityFrameworkCore;

namespace CommentsApi;

public static class CommentEndpoints
{
    public static void MapCommentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/comments");
        group.MapGet("/", GetComments);
        group.MapPost("/", AddComment);
    }

    private static async Task<IResult> GetComments(HttpRequest http, CommentsDb db, TimeProvider clock)
    {
        Guid? viewer = TryGetToken(http, out var t) ? t : null;
        var all = await db.Comments.AsNoTracking().ToListAsync();
        var repliesByParent = all
            .Where(c => c.ParentId is not null)
            .GroupBy(c => c.ParentId!.Value)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(c => c.CreatedUtc).Select(c => ToDto(c, viewer, null)).ToList());
        var topLevel = all
            .Where(c => c.ParentId is null)
            .OrderByDescending(c => c.CreatedUtc)
            .Select(c => ToDto(c, viewer, repliesByParent.GetValueOrDefault(c.Id) ?? new List<CommentDto>()))
            .ToList();
        return Results.Ok(new CommentsResponse(clock.GetUtcNow().UtcDateTime, topLevel));
    }

    private static async Task<IResult> AddComment(
        CreateCommentRequest req, HttpRequest http, CommentsDb db, TimeProvider clock)
    {
        if (!TryGetToken(http, out var token))
            return Problem(400, "validation", "Missing or invalid X-Author-Token header.");
        if (CommentRules.NormalizeName(req.AuthorName, out var name) is string nameError)
            return Problem(400, "validation", nameError);
        if (CommentRules.NormalizeContent(req.Content, out var content) is string contentError)
            return Problem(400, "validation", contentError);

        if (req.ParentId is Guid parentId)
        {
            var parent = await db.Comments.FirstOrDefaultAsync(c => c.Id == parentId);
            if (parent is null || parent.IsDeleted)
                return Problem(400, "validation", "Parent comment does not exist.");
            if (parent.ParentId is not null)
                return Problem(400, "validation", "Replies can only target top-level comments.");
        }

        var comment = new Comment
        {
            Id = Guid.NewGuid(),
            ParentId = req.ParentId,
            AuthorName = name,
            Content = content,
            AuthorToken = token,
            CreatedUtc = clock.GetUtcNow().UtcDateTime,
        };
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        var replies = comment.ParentId is null ? new List<CommentDto>() : null;
        return Results.Created($"/api/comments/{comment.Id}", ToDto(comment, token, replies));
    }

    internal static CommentDto ToDto(Comment c, Guid? viewer, List<CommentDto>? replies) =>
        c.IsDeleted
            ? new CommentDto(c.Id, "", "", c.CreatedUtc, null, true, false, replies)
            : new CommentDto(c.Id, c.AuthorName, c.Content, c.CreatedUtc, c.EditedUtc, false,
                viewer == c.AuthorToken, replies);

    internal static bool TryGetToken(HttpRequest http, out Guid token)
        => Guid.TryParse(http.Headers["X-Author-Token"], out token);

    internal static IResult Problem(int status, string code, string detail) =>
        Results.Problem(statusCode: status, detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
```

- [ ] **Step 5: Program** — replace `server/CommentsApi/Program.cs` entirely:

```csharp
using CommentsApi;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<CommentsDb>(o => o.UseSqlite("Data Source=comments.db"));
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<CommentsDb>().Database.EnsureCreated();
}

app.MapCommentEndpoints();

app.Run();

public partial class Program { }
```

- [ ] **Step 6: Test factory** — `server/CommentsApi.Tests/ApiTestFactory.cs`:

```csharp
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace CommentsApi.Tests;

public class ApiTestFactory : WebApplicationFactory<Program>
{
    public FakeTimeProvider Clock { get; } =
        new(new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero));

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        _connection.Open();
        builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(DbContextOptions<CommentsDb>));
            services.RemoveAll(typeof(DbContextOptions));
            services.AddDbContext<CommentsDb>(o => o.UseSqlite(_connection));
            services.RemoveAll(typeof(TimeProvider));
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection.Dispose();
    }
}
```

- [ ] **Step 7: Write the integration tests** — `server/CommentsApi.Tests/CommentsApiTests.cs`. PUT/DELETE helpers are defined now (they compile; those endpoints 404 until Task 4):

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CommentsApi;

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
    public async Task Post_ContentOver1000Chars_Returns400()
    {
        var res = await PostRaw("Alice", new string('x', 1001), Alice);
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
}
```

- [ ] **Step 8: Run the suite**

Run (in `server/`): `dotnet test`
Expected: PASS — 15 rules tests + 12 API tests, 0 failures. (If run before Steps 1–5 are done, compile errors are the red state.)

- [ ] **Step 9: Smoke-run the real app**

Run (in `server/CommentsApi/`): `dotnet run`, then from another shell `Invoke-WebRequest http://localhost:5080/api/comments`.
Expected: 200 with `{"serverNowUtc":"...","comments":[]}`; a gitignored `comments.db` appears. Stop the app.

- [ ] **Step 10: Commit**

```bash
git add server
git commit -m "feat: comments data layer with GET and POST endpoints" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 4: PUT/DELETE with 5-minute window enforcement (TDD)

**Files:**
- Modify: `server/CommentsApi/CommentEndpoints.cs` (add PUT/DELETE routes + handlers)
- Modify: `server/CommentsApi.Tests/CommentsApiTests.cs` (append tests)

**Interfaces:**
- Consumes: everything from Task 3 (helpers `Post/Put/Delete/Get/ErrorCode`, `_factory.Clock`), `CommentRules.CanModify`
- Produces: `PUT /api/comments/{id}` and `DELETE /api/comments/{id}` per spec §7

- [ ] **Step 1: Append failing tests** to `CommentsApiTests.cs` (inside the class, after the existing tests):

```csharp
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
    public async Task Put_SoftDeletedComment_Returns404()
    {
        var root = await Post("Alice", "parent", Alice);
        await Post("Bob", "child", Bob, root.Id);
        await Delete(root.Id, Alice);
        var res = await Put(root.Id, "resurrect", Alice);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
```

- [ ] **Step 2: Run tests to verify the new ones fail**

Run (in `server/`): `dotnet test`
Expected: the 11 new tests FAIL with 404 (routes not mapped); the 27 existing tests still pass.

- [ ] **Step 3: Implement** — in `CommentEndpoints.cs`, add to `MapCommentEndpoints` after the `MapPost` line:

```csharp
        group.MapPut("/{id:guid}", EditComment);
        group.MapDelete("/{id:guid}", DeleteComment);
```

and add the handlers (before `ToDto`):

```csharp
    private static async Task<IResult> EditComment(
        Guid id, UpdateCommentRequest req, HttpRequest http, CommentsDb db, TimeProvider clock)
    {
        if (!TryGetToken(http, out var token))
            return Problem(400, "validation", "Missing or invalid X-Author-Token header.");
        if (CommentRules.NormalizeContent(req.Content, out var content) is string contentError)
            return Problem(400, "validation", contentError);

        var comment = await db.Comments.FirstOrDefaultAsync(c => c.Id == id);
        if (comment is null || comment.IsDeleted)
            return Problem(404, "not_found", "Comment not found.");
        if (comment.AuthorToken != token)
            return Problem(403, "not_owner", "You can only edit your own comments.");
        var now = clock.GetUtcNow().UtcDateTime;
        if (!CommentRules.CanModify(comment.CreatedUtc, now))
            return Problem(403, "window_expired", "The 5-minute edit window has passed.");

        comment.Content = content;
        comment.EditedUtc = now;
        await db.SaveChangesAsync();
        return Results.Ok(ToDto(comment, token, null));
    }

    private static async Task<IResult> DeleteComment(
        Guid id, HttpRequest http, CommentsDb db, TimeProvider clock)
    {
        if (!TryGetToken(http, out var token))
            return Problem(400, "validation", "Missing or invalid X-Author-Token header.");

        var comment = await db.Comments.FirstOrDefaultAsync(c => c.Id == id);
        if (comment is null || comment.IsDeleted)
            return Problem(404, "not_found", "Comment not found.");
        if (comment.AuthorToken != token)
            return Problem(403, "not_owner", "You can only delete your own comments.");
        if (!CommentRules.CanModify(comment.CreatedUtc, clock.GetUtcNow().UtcDateTime))
            return Problem(403, "window_expired", "The 5-minute delete window has passed.");

        var hasReplies = await db.Comments.AnyAsync(c => c.ParentId == id);
        if (hasReplies) comment.IsDeleted = true;
        else db.Comments.Remove(comment);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }
```

- [ ] **Step 4: Run tests to verify they pass**

Run (in `server/`): `dotnet test`
Expected: PASS — 38 tests, 0 failures.

- [ ] **Step 5: Commit**

```bash
git add server
git commit -m "feat: edit and delete endpoints with 5-minute window enforcement" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 5: Frontend scaffold

**Files:**
- Create: `client/` (Vite react-ts template)
- Modify: `client/vite.config.ts`, `client/index.html`, `client/src/App.tsx`
- Delete: `client/src/App.css`, `client/src/assets/react.svg`, `client/public/vite.svg`

**Interfaces:**
- Consumes: nothing
- Produces: running dev server on 5173 proxying `/api` → 5080; empty `App` shell for Task 7+

- [ ] **Step 1: Scaffold** (from repo root)

```powershell
npm create vite@latest client -- --template react-ts
cd client
npm install
```

- [ ] **Step 2: Proxy** — replace `client/vite.config.ts`:

```ts
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  server: { proxy: { '/api': 'http://localhost:5080' } },
})
```

- [ ] **Step 3: Strip template** — delete `client/src/App.css`, `client/src/assets/react.svg`, `client/public/vite.svg`. In `client/index.html` set `<title>Comments Demo</title>` and remove the `<link rel="icon" ...>` line. Replace `client/src/App.tsx`:

```tsx
export default function App() {
  return <main className="page">Comment section coming in the next tasks.</main>
}
```

Leave `src/main.tsx` and `src/index.css` as-is for now (Task 7 replaces the stylesheet).

- [ ] **Step 4: Verify**

Run (in `client/`): `npm run dev` — open http://localhost:5173, expect the placeholder text, no console errors. Stop the server.
Run: `npx tsc -b` — expect no output (clean typecheck).

- [ ] **Step 5: Commit**

```bash
git add client
git commit -m "chore: scaffold Vite React client with API proxy" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 6: Client foundations — user identity, API client, time utilities

**Files:**
- Create: `client/src/user.ts`, `client/src/api.ts`, `client/src/time.ts`

**Interfaces:**
- Consumes: API contract from Tasks 3–4
- Produces (used by Tasks 7–8):
  - `user.ts`: `interface CurrentUser { name: string; token: string }`, `getCurrentUser(): CurrentUser | null`, `setCurrentUser(name: string): CurrentUser` (keeps existing token on rename), `localStorage` key `comments.currentUser`
  - `api.ts`: `interface CommentDto { id, authorName, content, createdUtc, editedUtc, isDeleted, isMine, replies }`, `interface CommentsResponse { serverNowUtc, comments }`, `class ApiError extends Error { status, code }`, `fetchComments(token?)`, `addComment(token, authorName, content, parentId?)`, `updateComment(token, id, content)`, `deleteComment(token, id)`
  - `time.ts`: `EDIT_WINDOW_MS`, `useNow(intervalMs): number`, `relativeTime(isoUtc, nowMs): string`, `formatCountdown(msLeft): string`

- [ ] **Step 1: `client/src/user.ts`**

```ts
export interface CurrentUser {
  name: string
  token: string
}

const KEY = 'comments.currentUser'

export function getCurrentUser(): CurrentUser | null {
  const raw = localStorage.getItem(KEY)
  if (!raw) return null
  try {
    return JSON.parse(raw) as CurrentUser
  } catch {
    return null
  }
}

export function setCurrentUser(name: string): CurrentUser {
  const user: CurrentUser = { name, token: getCurrentUser()?.token ?? crypto.randomUUID() }
  localStorage.setItem(KEY, JSON.stringify(user))
  return user
}
```

- [ ] **Step 2: `client/src/api.ts`**

```ts
export interface CommentDto {
  id: string
  authorName: string
  content: string
  createdUtc: string
  editedUtc: string | null
  isDeleted: boolean
  isMine: boolean
  replies: CommentDto[] | null
}

export interface CommentsResponse {
  serverNowUtc: string
  comments: CommentDto[]
}

export class ApiError extends Error {
  constructor(
    public status: number,
    public code: string,
    message: string,
  ) {
    super(message)
  }
}

async function ensureOk(res: Response): Promise<void> {
  if (res.ok) return
  let code = 'unknown'
  let detail = `Request failed (${res.status}).`
  try {
    const body = await res.json()
    if (typeof body.code === 'string') code = body.code
    if (typeof body.detail === 'string') detail = body.detail
  } catch {
    // non-JSON error body; keep defaults
  }
  throw new ApiError(res.status, code, detail)
}

export async function fetchComments(token?: string): Promise<CommentsResponse> {
  const res = await fetch('/api/comments', {
    headers: token ? { 'X-Author-Token': token } : undefined,
  })
  await ensureOk(res)
  return res.json()
}

export async function addComment(
  token: string,
  authorName: string,
  content: string,
  parentId?: string,
): Promise<void> {
  const res = await fetch('/api/comments', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Author-Token': token },
    body: JSON.stringify({ authorName, content, parentId: parentId ?? null }),
  })
  await ensureOk(res)
}

export async function updateComment(token: string, id: string, content: string): Promise<void> {
  const res = await fetch(`/api/comments/${id}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', 'X-Author-Token': token },
    body: JSON.stringify({ content }),
  })
  await ensureOk(res)
}

export async function deleteComment(token: string, id: string): Promise<void> {
  const res = await fetch(`/api/comments/${id}`, {
    method: 'DELETE',
    headers: { 'X-Author-Token': token },
  })
  await ensureOk(res)
}
```

- [ ] **Step 3: `client/src/time.ts`**

```ts
import { useEffect, useState } from 'react'

export const EDIT_WINDOW_MS = 5 * 60 * 1000

export function useNow(intervalMs: number): number {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const id = setInterval(() => setNow(Date.now()), intervalMs)
    return () => clearInterval(id)
  }, [intervalMs])
  return now
}

const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })

const UNITS: [Intl.RelativeTimeFormatUnit, number][] = [
  ['year', 31536000],
  ['month', 2592000],
  ['week', 604800],
  ['day', 86400],
  ['hour', 3600],
  ['minute', 60],
]

export function relativeTime(isoUtc: string, nowMs: number): string {
  const seconds = Math.round((Date.parse(isoUtc) - nowMs) / 1000)
  for (const [unit, size] of UNITS) {
    if (Math.abs(seconds) >= size) return rtf.format(Math.round(seconds / size), unit)
  }
  return Math.abs(seconds) < 10 ? 'just now' : rtf.format(seconds, 'second')
}

export function formatCountdown(msLeft: number): string {
  const totalSeconds = Math.max(0, Math.floor(msLeft / 1000))
  return `${Math.floor(totalSeconds / 60)}:${String(totalSeconds % 60).padStart(2, '0')}`
}
```

- [ ] **Step 4: Verify**

Run (in `client/`): `npx tsc -b`
Expected: clean (no output). These modules are exercised through the UI in Tasks 7–8 (per D4, no automated frontend tests).

- [ ] **Step 5: Commit**

```bash
git add client
git commit -m "feat: client identity, API client, and time utilities" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 7: Comment UI core — UserBar, CommentForm, CommentSection, stylesheet

**Files:**
- Create: `client/src/components/UserBar.tsx`, `client/src/components/CommentForm.tsx`, `client/src/components/CommentSection.tsx`
- Modify: `client/src/index.css` (replace entirely), `client/src/App.tsx`

**Interfaces:**
- Consumes: `user.ts`, `api.ts`, `time.ts` (Task 6)
- Produces: `<CommentSection />` (no props); `CommentForm` props `{ submitLabel: string; placeholder?: string; initialContent?: string; autoFocus?: boolean; onSubmit(content: string): Promise<void>; onCancel?(): void }` (reused by Task 8); `UserBar` props `{ user: CurrentUser | null; onChange(name: string): void }`

- [ ] **Step 1: `client/src/components/UserBar.tsx`**

```tsx
import { useState } from 'react'
import type { CurrentUser } from '../user'

interface Props {
  user: CurrentUser | null
  onChange(name: string): void
}

export default function UserBar({ user, onChange }: Props) {
  const [editing, setEditing] = useState(false)
  const [name, setName] = useState(user?.name ?? '')
  const trimmed = name.trim()

  if (user && !editing) {
    return (
      <p className="user-bar">
        Commenting as <strong>{user.name}</strong>{' '}
        <button
          className="btn-link"
          onClick={() => {
            setName(user.name)
            setEditing(true)
          }}
        >
          Change
        </button>
      </p>
    )
  }

  return (
    <form
      className="user-bar user-bar-form"
      onSubmit={(e) => {
        e.preventDefault()
        if (!trimmed) return
        onChange(trimmed)
        setEditing(false)
      }}
    >
      <label htmlFor="commenter-name">
        {user ? 'Change name' : 'Enter your name to join the discussion'}
      </label>
      <span>
        <input
          id="commenter-name"
          value={name}
          maxLength={100}
          placeholder="Your name"
          onChange={(e) => setName(e.target.value)}
        />
        <button type="submit" disabled={!trimmed}>
          {user ? 'Save' : 'Start commenting'}
        </button>
        {user && (
          <button type="button" className="btn-ghost" onClick={() => setEditing(false)}>
            Cancel
          </button>
        )}
      </span>
    </form>
  )
}
```

- [ ] **Step 2: `client/src/components/CommentForm.tsx`**

```tsx
import { useState } from 'react'
import { ApiError } from '../api'

const MAX = 1000

interface Props {
  submitLabel: string
  placeholder?: string
  initialContent?: string
  autoFocus?: boolean
  onSubmit(content: string): Promise<void>
  onCancel?(): void
}

export default function CommentForm({
  submitLabel,
  placeholder,
  initialContent = '',
  autoFocus,
  onSubmit,
  onCancel,
}: Props) {
  const [content, setContent] = useState(initialContent)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const trimmed = content.trim()

  async function submit() {
    setBusy(true)
    setError(null)
    try {
      await onSubmit(trimmed)
      setContent('')
    } catch (e) {
      setError(e instanceof ApiError ? e.message : 'Something went wrong. Please try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form
      className="comment-form"
      onSubmit={(e) => {
        e.preventDefault()
        if (trimmed && !busy) submit()
      }}
    >
      <textarea
        value={content}
        rows={3}
        maxLength={MAX}
        placeholder={placeholder}
        autoFocus={autoFocus}
        onChange={(e) => setContent(e.target.value)}
      />
      <div className="comment-form-footer">
        <span className={`char-counter${content.length >= MAX * 0.9 ? ' char-counter-warn' : ''}`}>
          {content.length}/{MAX}
        </span>
        {error && <span className="form-error">{error}</span>}
        <span className="form-actions">
          {onCancel && (
            <button type="button" className="btn-ghost" onClick={onCancel} disabled={busy}>
              Cancel
            </button>
          )}
          <button type="submit" disabled={!trimmed || busy}>
            {busy ? '…' : submitLabel}
          </button>
        </span>
      </div>
    </form>
  )
}
```

- [ ] **Step 3: `client/src/components/CommentSection.tsx`** — renders a plain list of top-level comments for now; Task 8 swaps in `CommentItem`:

```tsx
import { useCallback, useEffect, useState } from 'react'
import { addComment, fetchComments, type CommentDto } from '../api'
import { getCurrentUser, setCurrentUser, type CurrentUser } from '../user'
import CommentForm from './CommentForm'
import UserBar from './UserBar'

export default function CommentSection() {
  const [user, setUser] = useState<CurrentUser | null>(() => getCurrentUser())
  const [comments, setComments] = useState<CommentDto[]>([])
  const [serverOffset, setServerOffset] = useState(0)
  const [status, setStatus] = useState<'loading' | 'ready' | 'error'>('loading')

  const load = useCallback(async () => {
    try {
      const res = await fetchComments(getCurrentUser()?.token)
      setComments(res.comments)
      setServerOffset(Date.parse(res.serverNowUtc) - Date.now())
      setStatus('ready')
    } catch {
      setStatus('error')
    }
  }, [])

  useEffect(() => {
    load()
  }, [load, user])

  const count = comments.reduce(
    (n, c) =>
      n + (c.isDeleted ? 0 : 1) + (c.replies?.filter((r) => !r.isDeleted).length ?? 0),
    0,
  )

  return (
    <section className="comments">
      <h2>Comments{status === 'ready' ? ` (${count})` : ''}</h2>
      <UserBar user={user} onChange={(name) => setUser(setCurrentUser(name))} />
      {user && (
        <CommentForm
          submitLabel="Post comment"
          placeholder="Join the discussion…"
          onSubmit={async (content) => {
            await addComment(user.token, user.name, content)
            await load()
          }}
        />
      )}
      {status === 'loading' && <p className="comments-status">Loading comments…</p>}
      {status === 'error' && (
        <p className="comments-status comments-error">
          Could not load comments. Is the API running on port 5080?
        </p>
      )}
      {status === 'ready' && comments.length === 0 && (
        <p className="comments-status">No comments yet — start the conversation.</p>
      )}
      {comments.map((c) => (
        <p key={c.id}>
          {c.authorName}: {c.content} {String(serverOffset) && ''}
        </p>
      ))}
    </section>
  )
}
```

- [ ] **Step 4: Stylesheet** — replace `client/src/index.css` entirely:

```css
:root {
  --bg: #f6f7f9;
  --card: #ffffff;
  --border: #e3e6ea;
  --text: #1f2530;
  --muted: #6b7280;
  --accent: #4f46e5;
  --accent-dark: #4338ca;
  --danger: #dc2626;
  --warn: #b45309;
}

* {
  box-sizing: border-box;
}

body {
  margin: 0;
  background: var(--bg);
  color: var(--text);
  font-family: 'Segoe UI', system-ui, -apple-system, sans-serif;
  line-height: 1.55;
}

.page {
  max-width: 720px;
  margin: 0 auto;
  padding: 32px 16px 80px;
}

.post {
  background: var(--card);
  border: 1px solid var(--border);
  border-radius: 12px;
  padding: 28px 32px;
}

.post h1 {
  margin-top: 0;
}

.post-meta {
  color: var(--muted);
  font-size: 0.9rem;
}

.comments {
  margin-top: 32px;
}

.comments h2 {
  font-size: 1.25rem;
}

.comments-status {
  color: var(--muted);
}

.comments-error {
  color: var(--danger);
}

.user-bar {
  margin: 12px 0 20px;
  color: var(--muted);
}

.user-bar-form label {
  display: block;
  margin-bottom: 6px;
  font-weight: 600;
  color: var(--text);
}

.user-bar-form span {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.user-bar-form input {
  width: 240px;
  max-width: 100%;
}

input,
textarea {
  font: inherit;
  color: inherit;
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 8px 10px;
  background: var(--card);
}

input:focus,
textarea:focus {
  outline: 2px solid var(--accent);
  outline-offset: 0;
  border-color: transparent;
}

textarea {
  width: 100%;
  resize: vertical;
}

button {
  font: inherit;
  border: none;
  border-radius: 8px;
  padding: 8px 14px;
  background: var(--accent);
  color: #fff;
  cursor: pointer;
}

button:hover:not(:disabled) {
  background: var(--accent-dark);
}

button:disabled {
  opacity: 0.5;
  cursor: default;
}

.btn-ghost {
  background: transparent;
  color: var(--muted);
}

.btn-ghost:hover:not(:disabled) {
  background: var(--border);
}

.btn-link {
  background: none;
  color: var(--accent);
  padding: 0;
  border-radius: 0;
  font-size: 0.85rem;
  font-weight: 600;
}

.btn-link:hover:not(:disabled) {
  background: none;
  text-decoration: underline;
}

.btn-danger {
  color: var(--danger);
}

.comment-form {
  margin-bottom: 20px;
}

.comment-form-footer {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-top: 6px;
}

.char-counter {
  color: var(--muted);
  font-size: 0.8rem;
}

.char-counter-warn {
  color: var(--warn);
  font-weight: 600;
}

.form-error {
  color: var(--danger);
  font-size: 0.85rem;
}

.form-actions {
  margin-left: auto;
  display: flex;
  gap: 8px;
}

.comment {
  background: var(--card);
  border: 1px solid var(--border);
  border-radius: 12px;
  padding: 14px 16px;
  margin-bottom: 12px;
}

.comment-main {
  display: flex;
  gap: 12px;
}

.avatar {
  flex: none;
  width: 36px;
  height: 36px;
  border-radius: 50%;
  background: var(--muted);
  color: #fff;
  font-size: 0.8rem;
  font-weight: 700;
  display: flex;
  align-items: center;
  justify-content: center;
}

.comment-body {
  flex: 1;
  min-width: 0;
}

.comment-meta {
  margin: 0 0 4px;
  display: flex;
  align-items: baseline;
  gap: 8px;
  flex-wrap: wrap;
}

.comment-meta span,
.edited-badge {
  color: var(--muted);
  font-size: 0.8rem;
}

.comment-content {
  margin: 0;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.comment-actions {
  margin: 8px 0 0;
  display: flex;
  gap: 14px;
  align-items: center;
}

.countdown {
  color: var(--warn);
  font-size: 0.8rem;
  font-variant-numeric: tabular-nums;
}

.replies {
  margin-top: 12px;
  padding-left: 24px;
  border-left: 2px solid var(--border);
}

.comment-reply {
  border: none;
  background: transparent;
  padding: 4px 0;
  margin-bottom: 4px;
}

.comment-deleted .comment-content {
  color: var(--muted);
  font-style: italic;
}

@media (max-width: 480px) {
  .post {
    padding: 20px;
  }

  .replies {
    padding-left: 12px;
  }
}
```

- [ ] **Step 5: Wire into App** — replace `client/src/App.tsx`:

```tsx
import CommentSection from './components/CommentSection'

export default function App() {
  return (
    <main className="page">
      <CommentSection />
    </main>
  )
}
```

- [ ] **Step 6: Manual verification** (API running in one terminal, `npm run dev` in another)

Open http://localhost:5173 and check:
1. Name gate shows; entering a name (whitespace-only rejected by disabled button) reveals "Commenting as X · Change" and the composer.
2. Posting a comment shows it in the plain list; counter counts up; 900+ chars turns the counter amber; empty submit is disabled.
3. Refresh keeps your identity (localStorage `comments.currentUser` has `name` + `token`).

- [ ] **Step 7: Commit**

```bash
git add client
git commit -m "feat: name gate, comment composer, and comment section shell" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 8: CommentItem — threads, edit, delete, countdown, placeholder

**Files:**
- Create: `client/src/components/CommentItem.tsx`
- Modify: `client/src/components/CommentSection.tsx` (replace the plain `<p>` list with `CommentItem`)

**Interfaces:**
- Consumes: `CommentForm` (Task 7), `api.ts`, `time.ts`, `user.ts`
- Produces: `CommentItem` props `{ comment: CommentDto; user: CurrentUser | null; serverOffset: number; onChanged(): Promise<void> | void; thread?: { rootId: string; rootDeleted: boolean } }` — `thread` present only when rendering a reply

- [ ] **Step 1: `client/src/components/CommentItem.tsx`**

```tsx
import { useState } from 'react'
import { addComment, deleteComment, updateComment, type CommentDto } from '../api'
import { EDIT_WINDOW_MS, formatCountdown, relativeTime, useNow } from '../time'
import type { CurrentUser } from '../user'
import CommentForm from './CommentForm'

interface Props {
  comment: CommentDto
  user: CurrentUser | null
  serverOffset: number
  onChanged(): Promise<void> | void
  thread?: { rootId: string; rootDeleted: boolean }
}

const AVATAR_COLORS = ['#7c5cff', '#0ea5e9', '#10b981', '#f59e0b', '#ef4444', '#d946ef']

function initials(name: string): string {
  const parts = name.split(/\s+/).filter(Boolean)
  return ((parts[0]?.[0] ?? '?') + (parts[1]?.[0] ?? '')).toUpperCase()
}

function avatarColor(name: string): string {
  let hash = 0
  for (const ch of name) hash = (hash * 31 + ch.codePointAt(0)!) >>> 0
  return AVATAR_COLORS[hash % AVATAR_COLORS.length]
}

export default function CommentItem({ comment, user, serverOffset, onChanged, thread }: Props) {
  const [mode, setMode] = useState<'view' | 'edit' | 'reply'>('view')
  const [actionError, setActionError] = useState<string | null>(null)
  const nowMs = useNow(1000)

  const serverNowMs = nowMs + serverOffset
  const remainingMs = Date.parse(comment.createdUtc) + EDIT_WINDOW_MS - serverNowMs
  const canModify = comment.isMine && !comment.isDeleted && remainingMs > 0
  const canReply = user != null && !comment.isDeleted && !thread?.rootDeleted
  const replyTargetId = thread?.rootId ?? comment.id

  async function remove() {
    if (!user || !window.confirm('Delete this comment?')) return
    setActionError(null)
    try {
      await deleteComment(user.token, comment.id)
    } catch (e) {
      setActionError(e instanceof Error ? e.message : 'Delete failed.')
    }
    await onChanged()
  }

  return (
    <div
      className={`comment${thread ? ' comment-reply' : ''}${
        comment.isDeleted ? ' comment-deleted' : ''
      }`}
    >
      <div className="comment-main">
        <span
          className="avatar"
          style={comment.isDeleted ? undefined : { background: avatarColor(comment.authorName) }}
        >
          {comment.isDeleted ? '×' : initials(comment.authorName)}
        </span>
        <div className="comment-body">
          <p className="comment-meta">
            <strong>{comment.isDeleted ? '[deleted]' : comment.authorName}</strong>
            <span title={comment.createdUtc}>{relativeTime(comment.createdUtc, serverNowMs)}</span>
            {comment.editedUtc && <em className="edited-badge">(edited)</em>}
          </p>
          {mode === 'edit' && user ? (
            <CommentForm
              submitLabel="Save"
              initialContent={comment.content}
              autoFocus
              onSubmit={async (content) => {
                await updateComment(user.token, comment.id, content)
                setMode('view')
                await onChanged()
              }}
              onCancel={() => setMode('view')}
            />
          ) : (
            <p className="comment-content">
              {comment.isDeleted ? 'This comment was deleted by its author.' : comment.content}
            </p>
          )}
          {actionError && <p className="form-error">{actionError}</p>}
          {mode !== 'edit' && !comment.isDeleted && (
            <p className="comment-actions">
              {canReply && (
                <button
                  className="btn-link"
                  onClick={() => setMode(mode === 'reply' ? 'view' : 'reply')}
                >
                  Reply
                </button>
              )}
              {canModify && (
                <>
                  <button className="btn-link" onClick={() => setMode('edit')}>
                    Edit
                  </button>
                  <button className="btn-link btn-danger" onClick={remove}>
                    Delete
                  </button>
                  <span className="countdown" title="Time left to edit or delete">
                    {formatCountdown(remainingMs)} left
                  </span>
                </>
              )}
            </p>
          )}
          {mode === 'reply' && user && (
            <CommentForm
              submitLabel="Post reply"
              placeholder={`Reply to ${comment.authorName}…`}
              autoFocus
              onSubmit={async (content) => {
                await addComment(user.token, user.name, content, replyTargetId)
                setMode('view')
                await onChanged()
              }}
              onCancel={() => setMode('view')}
            />
          )}
        </div>
      </div>
      {comment.replies && comment.replies.length > 0 && (
        <div className="replies">
          {comment.replies.map((r) => (
            <CommentItem
              key={r.id}
              comment={r}
              user={user}
              serverOffset={serverOffset}
              onChanged={onChanged}
              thread={{ rootId: comment.id, rootDeleted: comment.isDeleted }}
            />
          ))}
        </div>
      )}
    </div>
  )
}
```

- [ ] **Step 2: Use it in `CommentSection.tsx`** — add `import CommentItem from './CommentItem'` and replace the placeholder list block

```tsx
      {comments.map((c) => (
        <p key={c.id}>
          {c.authorName}: {c.content} {String(serverOffset) && ''}
        </p>
      ))}
```

with:

```tsx
      {comments.map((c) => (
        <CommentItem
          key={c.id}
          comment={c}
          user={user}
          serverOffset={serverOffset}
          onChanged={load}
        />
      ))}
```

- [ ] **Step 3: Manual verification** (both apps running)

1. Reply to a top-level comment → appears indented under it, oldest-first; Reply on that reply → composer targets the same thread (posts land under the same root).
2. Your fresh comment shows Edit / Delete / a ticking `m:ss left` countdown; someone else's (post one from a private/incognito window under another name) does not.
3. Edit a comment → content updates and `(edited)` appears; window countdown does NOT reset.
4. Delete a comment with replies → grey `[deleted]` placeholder, replies intact; delete one without replies → gone.
5. Countdown reaching 0:00 hides the buttons.

- [ ] **Step 4: Typecheck + commit**

Run (in `client/`): `npx tsc -b` — clean.

```bash
git add client
git commit -m "feat: threaded comment items with edit, delete, and window countdown" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 9: Demo blog page + end-to-end checklist

**Files:**
- Modify: `client/src/App.tsx`

**Interfaces:**
- Consumes: `CommentSection` (Task 7)
- Produces: the reviewer-facing demo page

- [ ] **Step 1: Replace `client/src/App.tsx`**

```tsx
import CommentSection from './components/CommentSection'

export default function App() {
  return (
    <main className="page">
      <article className="post">
        <h1>Why Sourdough Needs Patience</h1>
        <p className="post-meta">Demo blog post — the comment section below is the deliverable</p>
        <p>
          Good sourdough is mostly waiting. The starter needs days, the levain needs hours, and
          the shaped loaf wants a slow, cold overnight proof before it ever sees the oven.
        </p>
        <p>
          Rushing any of those steps shows up in the crumb. This post exists so the embeddable
          comment widget below has somewhere realistic to live.
        </p>
      </article>
      <CommentSection />
    </main>
  )
}
```

- [ ] **Step 2: Full manual E2E pass** (fresh DB: stop API, delete `server/CommentsApi/comments.db`, restart)

1. Two browsers (normal + incognito), two names. Post, reply, cross-reply.
2. Validation: empty and >1000-char both blocked client-side; `Invoke-WebRequest`-level bypass returns 400 (e.g. POST with 1001 chars via raw request).
3. Ownership: browser B cannot see Edit/Delete on A's comments; raw PUT with wrong token → 403.
4. Newest-first top level, oldest-first replies, after refresh in both browsers.
5. Mobile width (devtools 375px): layout intact.

- [ ] **Step 3: Commit**

```bash
git add client
git commit -m "feat: demo blog page hosting the comment section" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

### Task 10: README with decisions and AI-usage narrative

**Files:**
- Create: `README.md`

**Interfaces:**
- Consumes: decision log in `docs/superpowers/specs/2026-07-02-comment-feature-design.md`
- Produces: the assessment deliverable document

- [ ] **Step 1: Write `README.md`** with exactly these sections (content sourced from the spec's decision log; keep it honest and first-person):

1. **Title + one-liner** — "Blog Comment Section — React + .NET 10 + SQLite".
2. **Run it locally** — prereqs (.NET 10 SDK, Node 20+); terminal A: `cd server/CommentsApi && dotnet run` (SQLite file auto-created); terminal B: `cd client && npm install && npm run dev`; open http://localhost:5173. Tests: `cd server && dotnet test` (38 tests).
3. **What's implemented** — the six requirement bullets from the brief, each with one line on where it lives (list/POST/reply nesting rule/edit-delete window/newest-first sort/validation both sides).
4. **Design decisions & tradeoffs** — table lifted from spec §4 (D1–D6) plus: `EnsureCreated` over EF migrations (take-home simplicity; migrations are the first production upgrade), refetch-after-mutation over optimistic updates (correctness over latency at this scale), `isMine` computed server-side from the token header so the token never leaves the client except as a credential, server clock authority via `serverNowUtc` offset (client countdown can't drift), React's default escaping as the XSS stance (no HTML rendering of user content).
5. **Exemplar research** — table from spec §3 (Disqus / Stack Overflow / YouTube / Reddit patterns and what was borrowed from each).
6. **What I'd improve with more time** — real auth, EF migrations, optimistic UI, pagination ("load more"), live updates (SignalR), rate limiting, frontend component tests (React Testing Library), accessibility audit (focus management in inline composers), markdown support, moderation/reporting, deployment (single container serving the built client from the API).
7. **AI usage** — strategy narrative: built with Claude Code end-to-end; workflow was exemplar research → six explicit lettered decision points (each answered by me, not the model) → written spec I reviewed and edited → step-by-step plan → TDD execution with per-task commits. What AI did: research sweep, spec/plan drafting, code generation, test authoring. What I did: every decision-point call (UX exemplar, SQLite, soft-delete semantics, test depth, ownership model, doc format), spec edits before approval, manual verification passes. Where I pushed back / steered: forced the research-first workflow and forbade assumptions up front; required decision points instead of letting the model pick defaults; edited the spec's framing before sign-off. Representative prompts: the assessment brief + "research top public apps with forum-style commenting and build from exemplars; don't assume — ask me questions"; decision-point answers ("A — SQLite", "A — soft delete placeholder", …). Full trail: the spec + plan under `docs/superpowers/` are the actual artifacts the session produced, committed as-is. *(Extend the "pushed back" list with any real incidents from the build phase before committing.)*

- [ ] **Step 2: Final check + commit**

Verify both run commands in the README work from a clean clone mindset (fresh `comments.db`, `npm install` present).

```bash
git add README.md
git commit -m "docs: README with run instructions, decisions, and AI-usage narrative" -m "Co-Authored-By: Claude Fable 5 <noreply@anthropic.com>"
```

---

## Post-plan gates (user's global workflow, not tasks)

Before the final push: `security-review` (API takes user input), `simplify`, and `requesting-code-review` per the user's global CLAUDE.md — cadence to be confirmed with the user. Then create the GitHub repo and push (needs user's go-ahead and repo name).

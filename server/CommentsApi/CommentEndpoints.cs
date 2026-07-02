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

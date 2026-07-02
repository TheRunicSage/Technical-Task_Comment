using Microsoft.EntityFrameworkCore;

namespace CommentsApi;

public static class CommentEndpoints
{
    public static void MapCommentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/comments");
        group.MapGet("/", GetComments);
        group.MapPost("/", AddComment);
        group.MapPut("/{id:guid}", EditComment);
        group.MapDelete("/{id:guid}", DeleteComment);
        group.MapGet("/stream", StreamChanges);
    }

    private static async Task StreamChanges(
        HttpResponse response, CommentsChanged changes, CancellationToken ct)
    {
        response.Headers.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        var (reader, subscription) = changes.Subscribe();
        using var _ = subscription;
        try
        {
            await response.WriteAsync(": connected\n\n", ct);
            await response.Body.FlushAsync(ct);
            Task<bool>? tick = null;
            Task? heartbeat = null;
            while (true)
            {
                // reuse pending tasks across iterations — a fresh WaitToReadAsync each
                // loop would pile up abandoned channel waiters on every heartbeat
                tick ??= reader.WaitToReadAsync(ct).AsTask();
                heartbeat ??= Task.Delay(TimeSpan.FromSeconds(15), ct);
                var completed = await Task.WhenAny(tick, heartbeat);
                await completed;
                if (completed == tick) tick = null;
                else heartbeat = null;
                // TryRead is the real signal here; the ping doubles as a proxy keep-alive
                // and lets the client notice when the stream has gone dead
                await response.WriteAsync(
                    reader.TryRead(out var __)
                        ? "event: changed\ndata: 1\n\n"
                        : "event: ping\ndata: 1\n\n",
                    ct);
                await response.Body.FlushAsync(ct);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // client went away — normal end of stream, even if it surfaced
            // as an IO error from a write already in flight
        }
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
        CreateCommentRequest req, HttpRequest http, CommentsDb db, TimeProvider clock,
        CommentsChanged changes)
    {
        if (!TryGetToken(http, out var token))
            return Problem(400, "validation", "Missing or invalid X-Author-Token header.");
        if (CommentRules.NormalizeName(req.AuthorName, out var name) is string nameError)
            return Problem(400, "validation", nameError);
        if (CommentRules.NormalizeContent(req.Content, out var content) is string contentError)
            return Problem(400, "validation", contentError);

        if (req.ParentId is Guid parentId)
        {
            var parent = await db.Comments.AsNoTracking().FirstOrDefaultAsync(c => c.Id == parentId);
            if (CommentRules.ValidateParent(parent) is string parentError)
                return Problem(400, "validation", parentError);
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
        changes.Publish();
        var replies = comment.ParentId is null ? new List<CommentDto>() : null;
        return Results.Created($"/api/comments/{comment.Id}", ToDto(comment, token, replies));
    }

    private static async Task<IResult> EditComment(
        Guid id, UpdateCommentRequest req, HttpRequest http, CommentsDb db, TimeProvider clock,
        CommentsChanged changes)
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
            return Problem(403, "window_expired",
                $"The {CommentRules.EditWindow.TotalMinutes}-minute edit window has passed.");

        comment.Content = content;
        comment.EditedUtc = now;
        await db.SaveChangesAsync();
        changes.Publish();
        return Results.Ok(ToDto(comment, token, null));
    }

    private static async Task<IResult> DeleteComment(
        Guid id, HttpRequest http, CommentsDb db, TimeProvider clock, CommentsChanged changes)
    {
        if (!TryGetToken(http, out var token))
            return Problem(400, "validation", "Missing or invalid X-Author-Token header.");

        var comment = await db.Comments.FirstOrDefaultAsync(c => c.Id == id);
        if (comment is null || comment.IsDeleted)
            return Problem(404, "not_found", "Comment not found.");
        if (comment.AuthorToken != token)
            return Problem(403, "not_owner", "You can only delete your own comments.");
        if (!CommentRules.CanModify(comment.CreatedUtc, clock.GetUtcNow().UtcDateTime))
            return Problem(403, "window_expired",
                $"The {CommentRules.EditWindow.TotalMinutes}-minute delete window has passed.");

        // A comment with replies keeps its slot as a "[deleted]" placeholder so the
        // thread stays intact; childless ones (and replies) just disappear.
        var hasReplies = comment.ParentId is null && await db.Comments.AnyAsync(c => c.ParentId == id);
        if (hasReplies) comment.IsDeleted = true;
        else db.Comments.Remove(comment);
        await db.SaveChangesAsync();
        changes.Publish();
        return Results.NoContent();
    }

    private static CommentDto ToDto(Comment c, Guid? viewer, List<CommentDto>? replies) =>
        c.IsDeleted
            ? new CommentDto(c.Id, "", "", c.CreatedUtc, null, true, false, replies)
            : new CommentDto(c.Id, c.AuthorName, c.Content, c.CreatedUtc, c.EditedUtc, false,
                viewer == c.AuthorToken, replies);

    private static bool TryGetToken(HttpRequest http, out Guid token)
        => Guid.TryParse(http.Headers["X-Author-Token"], out token);

    private static IResult Problem(int status, string code, string detail) =>
        Results.Problem(statusCode: status, detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}

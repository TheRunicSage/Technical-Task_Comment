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

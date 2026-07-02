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

    public static string? ValidateParent(Comment? parent)
    {
        if (parent is null || parent.IsDeleted) return "Parent comment does not exist.";
        if (parent.ParentId is not null) return "Replies can only target top-level comments.";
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

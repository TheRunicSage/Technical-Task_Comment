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

using CommentsApi;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<CommentsDb>(o => o.UseSqlite("Data Source=comments.db"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<CommentsChanged>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<CommentsDb>().Database.EnsureCreated();
}

app.MapCommentEndpoints();

app.Run();

public partial class Program { }

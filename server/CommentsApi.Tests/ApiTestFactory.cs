using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace CommentsApi.Tests;

// Real HTTP against an in-memory SQLite db, with a clock the tests can fast-forward.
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

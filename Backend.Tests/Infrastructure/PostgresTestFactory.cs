using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Backend.Tests.Infrastructure;

// Gerçek veritabanıyla birebir aynı bir test ortamı:
// 1. Docker içinde boş bir PostgreSQL 15 açılır (Supabase da PostgreSQL 15+).
// 2. Supabase'e özgü "anon" ve "authenticated" rolleri oluşturulur (schema.sql bunlara atıf yapıyor).
// 3. database/schema.sql olduğu gibi çalıştırılır: tablolar, citext, CHECK/UNIQUE kısıtları gerçektekiyle aynı.
// 4. Uygulama, gerçekteki gibi Npgsql + snake_case ile bu veritabanına bağlanır.
// Böylece PostgreSQL'e özgü ham SQL kullanan NotificationWriter da test edilebilir.
// Ortak Supabase veritabanına hiç dokunulmaz; testler bitince konteyner silinir.
public sealed class PostgresTestFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Secret = "postgres-test-factory-secret-en-az-32-byte-uzun";

    private readonly PostgreSqlContainer? _container = DockerAvailability.IsAvailable
        ? new PostgreSqlBuilder().WithImage("postgres:15-alpine").Build()
        : null;

    // Docker yoksa testler zaten atlanır; bu adres yalnızca uygulamanın açılabilmesi içindir.
    private string _connectionString = "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test";

    public async Task InitializeAsync()
    {
        if (_container is null)
        {
            return;
        }

        await _container.StartAsync();
        await RunScriptAsync("create role anon nologin; create role authenticated nologin;");
        await RunScriptAsync(await File.ReadAllTextAsync(FindSchemaFile()));
        // Supabase'de citext "extensions" şemasında; arama yolu da gerçekteki gibi ayarlanır.
        _connectionString = _container.GetConnectionString() + ";Search Path=public,extensions";
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Jwt:Secret", Secret);
        builder.UseSetting("Jwt:Issuer", "MaviTwitter");
        builder.UseSetting("Jwt:Audience", "MaviTwitterClient");
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
    }

    private async Task RunScriptAsync(string sql)
    {
        var result = await _container!.ExecScriptAsync(sql);
        if (result.ExitCode != 0 || result.Stderr.Contains("ERROR", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"SQL betiği çalıştırılamadı:\n{result.Stderr}");
        }
    }

    // Test çıktısı klasöründen yukarı çıkarak depodaki database/schema.sql dosyasını bulur.
    private static string FindSchemaFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "database", "schema.sql");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("database/schema.sql bulunamadı.");
    }
}

// Tüm PostgreSQL testleri tek bir konteyneri paylaşır (her test için yeniden açmak yavaş olurdu).
// Testler birbirini etkilemesin diye her test kendi benzersiz kullanıcılarını oluşturur.
[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresTestFactory>
{
    public const string Name = "PostgreSQL";
}

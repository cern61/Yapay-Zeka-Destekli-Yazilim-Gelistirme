namespace Backend.Tests.Infrastructure;

// Bilgisayarda Docker çalışıyor mu? PostgreSQL testleri Docker olmadan çalışamaz;
// Docker yoksa bu testler hata vermek yerine "atlandı" olarak görünür.
public static class DockerAvailability
{
    public static bool IsAvailable { get; } = Detect();

    private static bool Detect()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOCKER_HOST")))
        {
            return true;
        }
        return OperatingSystem.IsWindows()
            ? File.Exists(@"\\.\pipe\docker_engine")
            : File.Exists("/var/run/docker.sock");
    }
}

// [Fact] yerine kullanılır: Docker yoksa test otomatik olarak atlanır.
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute()
    {
        if (!DockerAvailability.IsAvailable)
        {
            Skip = "Docker bulunamadı; PostgreSQL gerektiren test atlandı.";
        }
    }
}

using System.Threading.Tasks;
using Uno.UI.Hosting;

namespace ApexPack.BenchmarkGui;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var host = UnoPlatformHostBuilder.Create()
            .App(() => new App())
            .UseWebAssembly()
            .Build();

        await host.RunAsync();
    }
}

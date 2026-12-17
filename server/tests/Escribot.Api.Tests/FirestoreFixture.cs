using System.Diagnostics;
using Escribot.Api.Data.Firestore;
using Google.Api.Gax;
using Google.Cloud.Firestore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Escribot.Api.Tests;

/// <summary>
/// The Firestore repositories (<c>Storage__Provider=google</c>), registered as in the API and
/// pointed at the Firestore emulator. Uses the emulator named by <c>FIRESTORE_EMULATOR_HOST</c>
/// when it is set; otherwise starts Google's emulator image in a container, so like the other
/// integration tests these need a running container runtime.
/// </summary>
public sealed class FirestoreFixture : IAsyncLifetime
{
    private const string EmulatorImage = "gcr.io/google.com/cloudsdktool/google-cloud-cli:emulators";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

    private string? _containerId;
    private IHost? _host;

    public async Task InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(StartTimeout);
        var emulatorHost = Environment.GetEnvironmentVariable("FIRESTORE_EMULATOR_HOST");
        if (string.IsNullOrEmpty(emulatorHost))
        {
            _containerId = (await DockerAsync(timeout.Token, "run", "-d", "-p", "127.0.0.1::8080", EmulatorImage,
                "gcloud", "emulators", "firestore", "start", "--host-port=0.0.0.0:8080")).Trim();
            var port = (await DockerAsync(timeout.Token, "port", _containerId, "8080")).Trim().Split(':')[^1];
            emulatorHost = $"127.0.0.1:{port}";
            await WaitForEmulatorAsync(emulatorHost, timeout.Token);
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(_ => new FirestoreDbBuilder
        {
            // Each run gets its own project, so runs against a shared emulator never meet.
            ProjectId = $"escribot-test-{Guid.NewGuid():N}"[..30],
            EmulatorDetection = EmulatorDetection.None,
            Endpoint = emulatorHost,
            ChannelCredentials = Grpc.Core.ChannelCredentials.Insecure,
        }.Build());
        builder.Services.AddFirestoreRepositories();
        _host = builder.Build();
    }

    public async Task DisposeAsync()
    {
        _host?.Dispose();
        if (_containerId is not null)
        {
            await DockerAsync(CancellationToken.None, "rm", "-f", _containerId);
        }
    }

    public T Get<T>()
        where T : notnull => _host!.Services.GetRequiredService<T>();

    private static async Task WaitForEmulatorAsync(string host, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        while (true)
        {
            try
            {
                if ((await http.GetAsync($"http://{host}/", cancellationToken)).IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }
    }

    private static async Task<string> DockerAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode == 0
            ? output
            : throw new InvalidOperationException($"docker {arguments[0]} failed: {error}");
    }
}

[CollectionDefinition(Name)]
public sealed class FirestoreCollection : ICollectionFixture<FirestoreFixture>
{
    public const string Name = "Firestore";
}

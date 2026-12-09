using BaristaNotes.Core.Hosting;
using BaristaNotes.Core.Services;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;

namespace BaristaNotes.SwiftUI;

internal static class Program
{
    public static void Main()
    {
        var directory = NSFileManager.DefaultManager.GetUrls(
            NSSearchPathDirectory.LibraryDirectory, NSSearchPathDomain.User)[0].Path
            ?? throw new IOException("iOS did not provide the app Library directory.");
        Directory.CreateDirectory(directory);
        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.AddDebug();
#if DEBUG
            // AddDebug writes only when a debugger is attached. Test-fixture lines also go to the console,
            // so a simctl --console-pty run log shows when a fixture is active.
            builder.AddSimpleConsole(options => options.SingleLine = true);
            builder.AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>(null, LogLevel.None);
            builder.AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>("BaristaNotes.SwiftUI.Testing", LogLevel.Information);
#endif
        });
        services.AddSingleton<IPreferencesStore, PreferencesStore>();
        services.AddScoped<IImageProcessingService>(provider => new ImageProcessingService(
            directory, provider.GetRequiredService<ILogger<ImageProcessingService>>()));
        services.AddHttpClient("origin-geocoder")
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton(provider => new BaristaNotes.Core.Services.Origins.NominatimOriginGeocoder(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient("origin-geocoder"),
            provider.GetRequiredService<IPreferencesStore>(),
            provider.GetRequiredService<ILogger<BaristaNotes.Core.Services.Origins.NominatimOriginGeocoder>>()));
        // Same database name rule as released Hosting/DataAccessExtensions.cs: demo mode never touches real data.
        // The released demo seeder and demo preferences are not ported.
        var dbName = BaristaNotes.Services.Agent.AgentApiAddress.IsDemo ? "barista_notes_demo.db" : "barista_notes.db";
        services.AddBaristaNotesCore(Path.Combine(directory, dbName));
        // The logger factory stays alive for the app lifetime: the Apple Intelligence client keeps it.
        var adviceLogging = LoggerFactory.Create(builder => builder.AddDebug());
        BaristaNotes.Native.iOS.NativeAdviceConfiguration.AddAdvice(services, directory, adviceLogging);
        // Same agent client as Hosting/AgentServiceExtensions.cs: no address means IsConnected is false.
        var agentApi = BaristaNotes.Services.Agent.AgentApiAddress.Resolve();
#if DEBUG
        // BN_AGENT_FIXTURE: in-process agent API with fixed records (no network). The released copy links the same file.
        var agentFixture = BaristaNotes.Services.Agent.Testing.AgentFixtureHandler.FromEnvironment();
        if (agentFixture is not null)
            agentApi = BaristaNotes.Services.Agent.Testing.AgentFixtureHandler.BaseAddress;
#endif
        var agentClient = services.AddHttpClient<BaristaNotes.Services.Agent.AgentApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("X-Requested-By", "BaristaNotes");
            if (agentApi is not null)
                client.BaseAddress = agentApi.AbsoluteUri.EndsWith('/') ? agentApi : new Uri(agentApi.AbsoluteUri + "/");
        });
#if DEBUG
        if (agentFixture is not null)
            agentClient.ConfigurePrimaryHttpMessageHandler(() => agentFixture);
#endif
        services.AddSingleton<BaristaNotes.Services.Agent.AgentSnapshotBuilder>();
        // D1-5: the released voice and photo services (VoiceServiceExtensions.cs:11-17, ImageServiceExtensions.cs:11),
        // with the native speech and camera services that the UIKit head uses (NativeServices.cs).
        services.AddSingleton<NextVoiceOverlay>();
        services.AddSingleton<IOverlayService>(p => p.GetRequiredService<NextVoiceOverlay>());
        services.AddSingleton<BaristaNotes.Native.iOS.NativeCameraCapture>();
        services.AddSingleton<BaristaNotes.Native.iOS.INativePhotoCapture>(p => p.GetRequiredService<BaristaNotes.Native.iOS.NativeCameraCapture>());
        services.AddSingleton<NextVoicePlatformActions>();
        services.AddSingleton<IVoicePlatformActions>(p => p.GetRequiredService<NextVoicePlatformActions>());
        // Released VoiceServiceExtensions.cs:12 registers one speech engine for the app lifetime.
        services.AddSingleton<ISpeechRecognitionService, BaristaNotes.Native.iOS.NativeSpeechRecognitionService>();
#if DEBUG
        var transcriptFixture = Environment.GetEnvironmentVariable(BaristaNotes.SwiftUI.Testing.FixtureSpeechRecognitionService.EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(transcriptFixture))
            services.AddSingleton<ISpeechRecognitionService>(p => new BaristaNotes.SwiftUI.Testing.FixtureSpeechRecognitionService(
                transcriptFixture, p.GetRequiredService<ILogger<BaristaNotes.SwiftUI.Testing.FixtureSpeechRecognitionService>>()));
#endif
        services.AddBaristaNotesVoice();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var root = new AppRoot(provider);
        root.Start();
        NextApplication.Run(root.Root);
        GC.KeepAlive(root);
    }
}

internal sealed class PreferencesStore : IPreferencesStore
{
    private static NSUserDefaults Store => NSUserDefaults.StandardUserDefaults;
    public string? Get(string key, string? defaultValue) => Store.StringForKey(key) ?? defaultValue;
    public int Get(string key, int defaultValue) => Store[key] == null ? defaultValue : (int)Store.IntForKey(key);
    public double Get(string key, double defaultValue) => Store[key] == null ? defaultValue : Store.DoubleForKey(key);
    public void Set(string key, string value) => Store.SetString(value, key);
    public void Set(string key, int value) => Store.SetInt(value, key);
    public void Set(string key, double value) => Store.SetDouble(value, key);
    public void Remove(string key) => Store.RemoveObject(key);
}

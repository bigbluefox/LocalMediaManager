using MediaManager.Core.Configuration;
using MediaManager.Infrastructure.Data;
using MediaManager.Infrastructure.Services;
using MediaManager.Metadata;

namespace MediaManager.App;

public sealed class AppState
{
    public AppState()
    {
        Options = ConfigurationLoader.Load();
        DatabaseInitializer.Initialize(Options);

        Logger = new FileLogger(Options);
        Logger.Info("应用启动，数据库已初始化");

        var holder = new AppOptionsHolder(Options);
        var extractor = new MetadataExtractor(Options);
        Scanner = new FileScanner(Options, Logger);
        MetadataScanner = new MetadataScanService(Options, extractor, Logger);
        FileManager = new FileManager(holder, Logger);
    }

    public AppOptions Options { get; }
    public FileLogger Logger { get; }
    public FileScanner Scanner { get; }
    public MetadataScanService MetadataScanner { get; }
    public FileManager FileManager { get; }
}

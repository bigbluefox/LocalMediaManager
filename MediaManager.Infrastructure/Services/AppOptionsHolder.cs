using MediaManager.Core.Configuration;

namespace MediaManager.Infrastructure.Services;

public sealed class AppOptionsHolder
{
    public AppOptionsHolder(AppOptions options)
    {
        Options = options;
    }

    public AppOptions Options { get; }
}

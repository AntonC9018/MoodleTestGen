using Microsoft.Extensions.Configuration;

namespace MoodleTestGen.Cli;

public static class ConfigurationBinding
{
    public static MoodleRuntimeSettings BindRuntimeSettings(this IConfiguration configuration)
    {
        var settings = new MoodleRuntimeSettings();
        configuration.Bind(settings);
        return settings;
    }
}

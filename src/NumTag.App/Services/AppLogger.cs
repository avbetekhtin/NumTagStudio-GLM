using System.IO;
using NLog;

namespace NumTag.App.Services;

/// <summary>Централизованный логгер приложения (NLog).</summary>
public static class AppLogger
{
    static AppLogger()
    {
        // Логи: %LOCALAPPDATA%\NumTagStudio\logs\numtag-YYYYMMDD.log
        var config = new NLog.Config.LoggingConfiguration();
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NumTagStudio", "logs");
        Directory.CreateDirectory(folder);

        var fileTarget = new NLog.Targets.FileTarget("file")
        {
            FileName = Path.Combine(folder, "numtag-${shortdate}.log"),
            Layout = "${longdate} [${level:uppercase=true}] ${logger} — ${message}${onexception:inner= ${exception:format=tostring}}",
            KeepFileOpen = true,
            ConcurrentWrites = false,
            ArchiveEvery = NLog.Targets.FileArchivePeriod.Day,
            MaxArchiveFiles = 14
        };
        config.AddTarget(fileTarget);
        config.AddRuleForAllLevels(fileTarget);

        NLog.LogManager.Setup().LoadConfiguration(config);
        Logger = NLog.LogManager.GetCurrentClassLogger();
    }

    public static Logger Logger { get; }

    public static void Info(string message) => Logger.Info(message);
    public static void Warn(string message) => Logger.Warn(message);

       public static void Error(string message, Exception? ex = null)
    {
        if (ex == null) Logger.Error(message);
        else Logger.Error(ex, message);
    }

    public static void Debug(string message) => Logger.Debug(message);
}

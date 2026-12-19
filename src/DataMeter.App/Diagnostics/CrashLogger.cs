using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace DataMeter.App.Diagnostics;

public sealed class CrashLogger
{
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DataMeter",
        "logs");

    public void Attach(Application application)
    {
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        application.DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    public void Log(string source, Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(LogDirectory);
            var timestamp = DateTimeOffset.UtcNow;
            var fileName = $"crash-{timestamp:yyyyMMdd-HHmmss}.log";
            var path = Path.Combine(LogDirectory, fileName);

            var builder = new StringBuilder();
            builder.AppendLine($"Timestamp (UTC): {timestamp:O}");
            builder.AppendLine($"Source:          {source}");
            builder.AppendLine($"OS:              {Environment.OSVersion}");
            builder.AppendLine($"Runtime:         {Environment.Version}");
            builder.AppendLine();
            AppendException(builder, exception, 0);

            File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
        }
        catch
        {
            // Never throw from the crash logger and mask the original failure.
        }
    }

    private static void AppendException(StringBuilder builder, Exception exception, int depth)
    {
        var indent = new string(' ', depth * 2);
        builder.AppendLine($"{indent}Type:    {exception.GetType().FullName}");
        builder.AppendLine($"{indent}Message: {exception.Message}");
        if (!string.IsNullOrWhiteSpace(exception.StackTrace))
        {
            builder.AppendLine($"{indent}StackTrace:");
            builder.AppendLine(exception.StackTrace);
        }

        if (exception.InnerException is not null)
        {
            builder.AppendLine($"{indent}InnerException:");
            AppendException(builder, exception.InnerException, depth + 1);
        }
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log("AppDomain.UnhandledException", e.ExceptionObject as Exception);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("Application.DispatcherUnhandledException", e.Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log("TaskScheduler.UnobservedTaskException", e.Exception);
    }
}

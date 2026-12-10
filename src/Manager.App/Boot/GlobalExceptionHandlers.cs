using Avalonia.Threading;
using Microsoft.Extensions.Logging;

namespace Manager.App.Boot;

public static class GlobalExceptionHandlers
{
    public static void Install(ILogger logger, Action<Exception>? onUiException = null)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            logger.LogCritical(args.ExceptionObject as Exception, "Unhandled domain exception.");
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            logger.LogError(args.Exception, "Unobserved task exception.");
            args.SetObserved();
        };

        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            logger.LogError(args.Exception, "Unhandled UI thread exception.");
            args.Handled = true;
            onUiException?.Invoke(args.Exception);
        };
    }
}
using System.Diagnostics;

namespace CancellationTokensWebApp.Extensions
{
    // Enables logging in the console with magenta background and white text for better visibility.
    static class LoggerExtensions
    {
        private const string PinkBgWhite = "\u001b[45;97m";
        private const string Reset = "\u001b[0m";

        public static void LogStat(this ILogger logger, string message, params object[] args) => logger.LogInformation($"{PinkBgWhite}{message}{Reset}", args);

        public static Stopwatch StartStat(this ILogger logger, string label)
        {
            logger.LogStat("START {Label}", label);
            return Stopwatch.StartNew();
        }

        public static void EndStat(this ILogger logger, string label, Stopwatch sw) => logger.LogStat("END {Label} in {Elapsed} ms", label, sw.ElapsedMilliseconds);

        public static void CancelStat(this ILogger logger, string label, Stopwatch sw) => logger.LogStat("CANCEL {Label} after {Elapsed} ms", label, sw.ElapsedMilliseconds);

        public static void FailStat(this ILogger logger, string label, Stopwatch sw, Exception ex) => logger.LogStat("FAIL {Label} after {Elapsed} ms: {Error}", label, sw.ElapsedMilliseconds, ex.Message);
    }
}

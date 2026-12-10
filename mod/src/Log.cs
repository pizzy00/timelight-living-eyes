using System;

namespace KlsLivingEyes
{
    internal static class Log
    {
        static string _prefix = "[kls-living-eyes] ";
        public static void Bind(string modId)
        {
            if (!string.IsNullOrWhiteSpace(modId))
                _prefix = "[" + modId + "] ";
        }

        public static void Info(string msg) => Console.WriteLine(_prefix + msg);
        public static void Error(string msg) => Console.Error.WriteLine(_prefix + "ERR: " + msg);
    }
}

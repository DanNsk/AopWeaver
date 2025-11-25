using System;
using System.Collections.Generic;

namespace Aop.TestServices
{
    public class BaseTransientLoggingService    
    {
        protected string status = "Base";
    }

    public class TransientLoggingService : BaseTransientLoggingService, ILoggingService
    {
        KeyValuePair<string, string> lvl = new System.Collections.Generic.KeyValuePair<string, string>("AAA", "BBB");
        [Aop.AutoLog("{status} TestTest FormatLogEntry(level={lvl.Value}, msg={MESSAGE})")]
        public void Log(string message)
        {
            Console.WriteLine($"TransientLoggingService executed - Lifetime: Transient - Message: {message}");
        }

        [Aop.AutoLog("{status} FormatLogEntry(level={LEVEL}, msg={MESSAGE})")]
        public static string FormatLogEntry(string level, string message)
        {
            var dlg = () => Plus(level, message);

            return dlg();// $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}";
        }

        [Aop.AutoLog("AAAA {status} ProcessDataAsync({DATA}) at {DateTime.Now.ToString(\"HH:mm:ss\")}")]
        public static async System.Threading.Tasks.Task<string> ProcessDataAsync(string data)
        {
            await System.Threading.Tasks.Task.Delay(100);
            return $"Processed: {data}";
        }

        [Aop.AutoLog("{status} ThrowingVoidMethod - exception: {exception?.Message ?? \"none\"}", SuppressFault = true)]
        public static void ThrowingVoidMethod()
        {
            throw new InvalidOperationException("This exception should be suppressed");
        }

        [Aop.AutoLog("{status} ThrowingStringMethod - exception: {exception?.Message ?? \"none\"}", SuppressFault = true)]
        public static string ThrowingStringMethod()
        {
            throw new InvalidOperationException("This exception should be suppressed and return null");
        }

        [Aop.AutoLog("{status} ThrowingTaskMethod - exception: {exception?.Message ?? \"none\"}", SuppressFault = true)]
        public static async System.Threading.Tasks.Task ThrowingTaskMethod()
        {
            await System.Threading.Tasks.Task.Delay(10);
            throw new InvalidOperationException("This Task exception should be suppressed");
        }

        [Aop.AutoLog("{status} ThrowingTaskIntMethod({a},{b}) result={result} - exception: {exception?.Message ?? \"none\"}", SuppressFault = true)]
        public static async System.Threading.Tasks.Task<int> ThrowingTaskIntMethod(int a, int b)
        {
            await System.Threading.Tasks.Task.Delay(10);
            throw new InvalidOperationException("This Task<int> exception should be suppressed and return 0");
        }


        public static string Plus(string a, string b)
        {
            return a + b;
        }
    }
}

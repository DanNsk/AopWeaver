using Aop.TestServices;

namespace Aop.ConsoleApp
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("Starting AutoLog Demo...");
            Console.WriteLine();

            Console.WriteLine("=== Testing Services (Direct Instantiation) ===");
            Console.WriteLine();

            var messageService = new SingletonMessageService();
            messageService.PrintMessage();
            Console.WriteLine();

            var dataService = new ScopedDataService();
            dataService.ProcessData();
            Console.WriteLine();

            var loggingService = new TransientLoggingService();
            loggingService.Log("Test log message");
            Console.WriteLine();

            Console.WriteLine("=== Testing Static Method with AutoLog ===");
            Console.WriteLine();

            var formattedLog = TransientLoggingService.FormatLogEntry("INFO", "This is a test message");
            Console.WriteLine(formattedLog);
            Console.WriteLine();

            Console.WriteLine("=== Testing Async Method with AutoLog ===");
            Console.WriteLine();

            var asyncResult = TransientLoggingService.ProcessDataAsync("Sample async data").GetAwaiter().GetResult();
            Console.WriteLine(asyncResult);
            Console.WriteLine();

            Console.WriteLine("=== Testing Cache Services ===");
            Console.WriteLine();

            var memoryCacheService = new MemoryCacheService();
            memoryCacheService.CacheData("Sample data for memory cache");
            Console.WriteLine();

            var redisCacheService = new RedisCacheService();
            redisCacheService.CacheData("Sample data for redis cache");
            Console.WriteLine();

            Console.WriteLine("=== Testing Validator ===");
            Console.WriteLine();

            var validator = new ExternalValidator();
            validator.Validate("Test input");
            Console.WriteLine();

            Console.WriteLine("=== Testing Constructor Injection ===");
            Console.WriteLine();

            var autoWiredService = new AutoWiredTestService(messageService, memoryCacheService);
            autoWiredService.TestAutoWire();
            Console.WriteLine();

            Console.WriteLine("=== Testing SuppressFault Feature ===");
            Console.WriteLine();

            Console.WriteLine("-- Testing void method with exception (should be suppressed) --");
            TransientLoggingService.ThrowingVoidMethod();
            Console.WriteLine("Void method completed without throwing");
            Console.WriteLine();

            Console.WriteLine("-- Testing string method with exception (should return null) --");
            var result = TransientLoggingService.ThrowingStringMethod();
            Console.WriteLine($"String method returned: {(result == null ? "null" : result)}");
            Console.WriteLine();

            Console.WriteLine("-- Testing Task method with exception (should be suppressed) --");
            TransientLoggingService.ThrowingTaskMethod().GetAwaiter().GetResult();
            Console.WriteLine("Task method completed without throwing");
            Console.WriteLine();

            Console.WriteLine("-- Testing Task<int> method with exception (should return 0) --");
            var intResult = TransientLoggingService.ThrowingTaskIntMethod(1, 2).GetAwaiter().GetResult();
            Console.WriteLine($"Task<int> method returned: {intResult}");
            Console.WriteLine();

            Console.WriteLine("=== Demo Complete ===");
        }
    }
}

using System;

namespace Aop.TestServices
{
    public interface IAutoWiredTestService
    {
        void TestAutoWire();
    }

    public class AutoWiredTestService : IAutoWiredTestService
    {
        private readonly IMessageService messageService;
        private readonly ICacheService cacheService;

        public AutoWiredTestService(IMessageService messageService, ICacheService cacheService)
        {
            this.messageService = messageService;
            this.cacheService = cacheService;
        }

        public void TestAutoWire()
        {
            Console.WriteLine("=== Constructor Injection Test ===");
            Console.WriteLine($"MessageService injected: {messageService != null}");
            Console.WriteLine($"CacheService injected: {cacheService != null}");

            if (messageService != null)
            {
                Console.Write("Calling injected MessageService: ");
                messageService.PrintMessage();
            }

            if (cacheService != null)
            {
                Console.Write("Calling injected CacheService: ");
                cacheService.CacheData("Constructor injection test data");
            }
        }
    }
}
